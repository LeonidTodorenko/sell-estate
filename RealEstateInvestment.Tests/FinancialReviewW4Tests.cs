using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RealEstateInvestment.Enums;
using RealEstateInvestment.Helpers;
using RealEstateInvestment.Models;
using Xunit;

namespace RealEstateInvestment.Tests;

[Collection("Ledger292Postgres")]
public sealed class FinancialReviewW4Tests
{
    [Fact]
    public Task ReservationLifecycleSqlite() => Lifecycle(false, "reject");

    [Local292Fact]
    public Task ReservationLifecyclePostgresReject() => Lifecycle(true, "reject");

    [Local292Fact]
    public Task ReservationLifecyclePostgresPartial() => Lifecycle(true, "accept");

    [Local292Fact]
    public Task ReservationLifecyclePostgresAccept() => Lifecycle(true, "accept-all");

    private static async Task Lifecycle(bool postgres, string decision)
    {
        using var h = new FinancialTestHost(isolatedPostgres: postgres ? Environment.GetEnvironmentVariable("QA292_DB")! : null);
        h.WithDb(db => { db.PaymentPlans.Single(x => x.PropertyId == h.PropertyId).Total = 10; db.SaveChanges(); });
        h.Login(h.Actor);
        var apply = await h.Client.PostAsJsonAsync("/api/investments/apply",
            new { propertyId = h.PropertyId, requestedShares = 4, pinOrPassword = "1111" });
        Assert.Equal(HttpStatusCode.OK, apply.StatusCode);
        Guid id = default;
        h.WithDb(db => { id = db.InvestmentApplications.Single(x => x.UserId == h.Actor).Id; });
        async Task<JsonElement> Assets() => await h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{h.Actor}/total-assets");
        var pending = await Assets();
        Assert.Equal(40m, pending.GetProperty("pendingApplicationsValue").GetDecimal());
        Assert.Equal(pending.GetProperty("walletBalance").GetDecimal() + pending.GetProperty("investmentValue").GetDecimal() +
            pending.GetProperty("pendingApplicationsValue").GetDecimal() + pending.GetProperty("marketValue").GetDecimal(),
            pending.GetProperty("totalAssets").GetDecimal());
        h.WithDb(db => {
            var p = db.Properties.Single(x => x.Id == h.PropertyId);
            p.Price = 2000;
            db.PaymentPlans.Add(new PaymentPlan { PropertyId = p.Id, EventDate = DateTime.UtcNow.AddDays(2),
                DueDate = DateTime.UtcNow.AddDays(3), Total = 10 });
            db.SaveChanges();
        });
        Assert.Equal(40m, (await Assets()).GetProperty("pendingApplicationsValue").GetDecimal());
        h.Login(h.Admin, role: "admin");
        async Task Decide(string action, int shares, int step)
        {
            var r = await h.Client.PostAsJsonAsync($"/api/investment-workflow/applications/{id}/decision",
                new { operationId = Guid.NewGuid(), action, approvedShares = shares, expectedStep = step, reason = "Review" });
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        }
        await Decide("carry", 0, 1);
        h.Login(h.Actor);
        Assert.Equal(40m, (await Assets()).GetProperty("pendingApplicationsValue").GetDecimal());
        h.Login(h.Admin, role: "admin");
        await Decide(decision == "reject" ? "reject" : "accept", decision == "reject" ? 0 : decision == "accept" ? 2 : 4, 2);
        h.Login(h.Actor);
        var final = await Assets();
        Assert.Equal(0m, final.GetProperty("pendingApplicationsValue").GetDecimal());
        Assert.True(final.GetProperty("reserveComplete").GetBoolean());
        Assert.Equal(decision == "reject" ? 1000m : decision == "accept" ? 980m : 960m,
            final.GetProperty("walletBalance").GetDecimal());
        Assert.Equal(final.GetProperty("walletBalance").GetDecimal() + final.GetProperty("investmentValue").GetDecimal() +
            final.GetProperty("marketValue").GetDecimal(), final.GetProperty("totalAssets").GetDecimal());
    }

    [Fact]
    public void AllTransactionTypesHaveWalletDirections()
    {
        foreach (var type in Enum.GetValues<TransactionType>()) Assert.NotNull(WalletTransactionDirection.Sign(type));
        Assert.Equal(10m, WalletTransactionDirection.Delta(TransactionType.Buyback, 10));
        Assert.Equal(10m, WalletTransactionDirection.Delta(TransactionType.InvestmentRefund, 10));
        Assert.Equal(-10m, WalletTransactionDirection.Delta(TransactionType.CancelListingFee, 10));
        Assert.Null(WalletTransactionDirection.Delta(TransactionType.Deposit, -1));
    }

    [Fact]
    public async Task CashFlowAndDemoReservesUseOnlyTheOwnersJournal()
    {
        using var h = new FinancialTestHost();
        h.WithDb(db => {
            db.UserTransactions.AddRange(
                new UserTransaction { UserId = h.Actor, Type = TransactionType.Buyback, Amount = 30, Timestamp = DateTime.UtcNow },
                new UserTransaction { UserId = h.Actor, Type = TransactionType.CancelListingFee, Amount = 4, Timestamp = DateTime.UtcNow },
                new UserTransaction { UserId = h.Other, Type = TransactionType.RentIncome, Amount = 999, Timestamp = DateTime.UtcNow });
            db.DemoInvestmentApplications.AddRange(
                new DemoInvestmentApplication { DemoUserId = h.Demo, PropertyId = h.PropertyId, RequestedShares = 2, RequestedAmount = 17, Status = "carried" },
                new DemoInvestmentApplication { DemoUserId = h.Demo, PropertyId = h.PropertyId, RequestedShares = 1, RequestedAmount = 9, Status = "rejected" },
                new DemoInvestmentApplication { DemoUserId = h.DemoOther, PropertyId = h.PropertyId, RequestedShares = 1, RequestedAmount = 500, Status = "pending" });
            db.SaveChanges();
        });
        h.Login(h.Actor);
        var flow = await h.Client.GetFromJsonAsync<JsonElement>("/api/personal-cash-flow");
        Assert.Contains(flow.GetProperty("inflows").EnumerateArray(), x => x.GetProperty("type").GetString() == "Buyback" && x.GetProperty("amount").GetDecimal() == 30);
        Assert.Contains(flow.GetProperty("outflows").EnumerateArray(), x => x.GetProperty("type").GetString() == "CancelListingFee");
        Assert.DoesNotContain(flow.GetProperty("inflows").EnumerateArray(), x => x.GetProperty("type").GetString() == "RentIncome");
        h.Login(h.Demo, demo: true);
        var demo = await h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{h.Demo}/total-assets");
        Assert.Equal(17m, demo.GetProperty("pendingApplicationsValue").GetDecimal());
        Assert.True(demo.GetProperty("reserveComplete").GetBoolean());
        var demoFlow = await h.Client.GetFromJsonAsync<JsonElement>("/api/personal-cash-flow");
        Assert.Empty(demoFlow.GetProperty("inflows").EnumerateArray());
    }

    [Fact]
    public async Task ClosedPropertyIsHypotheticalAcrossPlannerAndWorkflow()
    {
        using var h = new FinancialTestHost();
        h.WithDb(db => { db.Properties.Find(h.PropertyId)!.Status = "rented"; db.SaveChanges(); });
        h.Login(h.Actor);
        var workflow = await h.Client.GetFromJsonAsync<JsonElement>($"/api/investment-workflow/properties/{h.PropertyId}");
        var plannerResponse = await h.Client.PostAsJsonAsync($"/api/investment-planner/{h.PropertyId}", new { shares = 1, horizon = 3 });
        plannerResponse.EnsureSuccessStatusCode();
        var planner = await plannerResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(workflow.GetProperty("canApply").GetBoolean());
        Assert.False(planner.GetProperty("canApply").GetBoolean());
        Assert.True(planner.GetProperty("hypotheticalOnly").GetBoolean());
        Assert.Equal(0, planner.GetProperty("purchasableShares").GetInt32());
        Assert.Equal(workflow.GetProperty("availableShares").GetInt32(), planner.GetProperty("availableShares").GetInt32());
    }

    [Fact]
    public async Task UnprovenReservationMarksBreakdownIncomplete()
    {
        using var h = new FinancialTestHost();
        h.WithDb(db => {
            db.InvestmentApplications.Add(new InvestmentApplication { UserId = h.Actor, PropertyId = h.PropertyId,
                RequestedAmount = 50, RequestedShares = 5, Status = "pending" });
            db.SaveChanges();
        });
        h.Login(h.Actor);
        var assets = await h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{h.Actor}/total-assets");
        Assert.False(assets.GetProperty("reserveComplete").GetBoolean());
        Assert.Equal(0m, assets.GetProperty("pendingApplicationsValue").GetDecimal());
    }
}
