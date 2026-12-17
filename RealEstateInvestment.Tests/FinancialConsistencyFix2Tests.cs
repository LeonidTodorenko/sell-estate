using System.Data;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using RealEstateInvestment.Enums;
using RealEstateInvestment.Helpers;
using RealEstateInvestment.Models;
using Xunit;

namespace RealEstateInvestment.Tests;

[Collection("Ledger292Postgres")]
public sealed class FinancialConsistencyFix2Tests
{
    private static FinancialTestHost Host(IInterceptor? gate = null) => new(interceptor: gate,
        isolatedPostgres: Environment.GetEnvironmentVariable("QA292_DB") ?? throw new InvalidOperationException("Isolated PostgreSQL required"));

    private static async Task Reserve(FinancialTestHost h)
    {
        h.WithDb(db => { db.Users.Find(h.Actor)!.WalletBalance = 10000; db.SaveChanges(); });
        h.Login(h.Actor);
        var response = await h.Client.PostAsJsonAsync("/api/investments/apply",
            new { propertyId = h.PropertyId, requestedShares = 20, pinOrPassword = "1111" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        h.WithDb(db => { db.InvestmentApplications.Single(x => x.UserId == h.Actor).Status = "carried"; db.SaveChanges(); });
    }

    [Local292Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Expert_fees_use_carried_reserve_before_payout_or_sale(bool rent)
    {
        using var h = Host();
        await Reserve(h);
        var assets = await h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{h.Actor}/total-assets");
        Assert.Equal(9800m, assets.GetProperty("walletBalance").GetDecimal());
        Assert.Equal(100m, assets.GetProperty("investmentValue").GetDecimal());
        Assert.Equal(200m, assets.GetProperty("pendingApplicationsValue").GetDecimal());
        Assert.Equal(10100m, assets.GetProperty("totalAssets").GetDecimal());
        Assert.Equal("Expert", assets.GetProperty("clubStatus").GetString());
        Assert.Equal(0.09m, assets.GetProperty("baseFeePercent").GetDecimal());
        var club = await h.Client.GetFromJsonAsync<JsonElement>($"/api/share-offers/{h.Actor}/club-info");
        Assert.Equal(0.01m, club.GetProperty("referrerRewardPercent").GetDecimal());
        Assert.Equal(1, club.GetProperty("referrerRewardYears").GetInt32());
        var saleId = Guid.NewGuid();
        if (rent)
        {
            h.WithDb(db => {
                var p = db.Properties.Find(h.PropertyId)!;
                p.Status = "rented"; p.MonthlyRentalIncome = 1000; db.PaymentPlans.Single(x => x.PropertyId == p.Id).Paid = 1000;
                db.SaveChanges();
            });
            h.Login(h.Admin, role: "admin");
            var response = await h.Client.PostAsync($"/api/rentals/payout/{h.PropertyId}", null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            h.WithDb(db => Assert.Equal(9891m, db.Users.Find(h.Actor)!.WalletBalance));
        }
        else
        {
            h.WithDb(db => {
                var inv = db.Investments.Single(x => x.UserId == h.Actor);
                inv.Shares -= 2; inv.InvestedAmount -= 20;
                db.ShareOffers.Add(new ShareOffer { Id = saleId,
                    SellerId = h.Actor, PropertyId = h.PropertyId, SharesForSale = 2, LockedInvestedAmount = 20,
                    StartPricePerShare = 60, BuyoutPricePerShare = 60, ExpirationDate = DateTime.UtcNow.AddDays(1) });
                db.SaveChanges();
            });
            h.Login(h.Other);
            var response = await h.Client.PostAsJsonAsync($"/api/share-offers/{saleId}/buy", new { sharesToBuy = 2, pinOrPassword = "2222" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            h.WithDb(db => Assert.Equal(9911m, db.Users.Find(h.Actor)!.WalletBalance));
        }
    }


    [Fact]
    public void Thresholds_and_referral_rights_have_independent_expected_values()
    {
        var cases = new (decimal Amount, string Status, decimal Fee, decimal Reward, int Years)[] {
            (9999.99m,"Explorer",.10m,0m,0),(10000m,"Expert",.09m,.01m,1),(10000.01m,"Expert",.09m,.01m,1),
            (49999.99m,"Expert",.09m,.01m,1),(50000m,"Visionary",.085m,.02m,2),(50000.01m,"Visionary",.085m,.02m,2),
            (99999.99m,"Visionary",.085m,.02m,2),(100000m,"VIP",.08m,.03m,3),(100000.01m,"VIP",.08m,.03m,3),
            (999999.99m,"VIP",.08m,.03m,3),(1000000m,"VIP",.08m,.05m,5),(1000000.01m,"VIP",.08m,.05m,5) };
        foreach (var c in cases) {
            var status = UserFeeHelper.GetStatus(c.Amount);
            Assert.Equal(c.Status, status.ToString()); Assert.Equal(c.Fee, UserFeeHelper.GetUserFeePercents(status).baseFee);
            Assert.Equal((c.Reward,c.Years), UserFeeHelper.GetReferrerRewardByTotal(c.Amount));
        }
    }

    [Local292Fact]
    public async Task Snapshot_survives_committed_reservation_between_component_reads()
    {
        var gate = new SnapshotGate();
        using var h = Host(gate);
        h.Login(h.Actor); gate.Enabled = true;
        var reading = h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{h.Actor}/total-assets");
        await gate.Reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
        try
        {
            h.WithDb(db => {
                using var tx = db.Database.BeginTransaction(IsolationLevel.Serializable);
                db.Users.Find(h.Actor)!.WalletBalance -= 200;
                var app = new InvestmentApplication { Id = Guid.NewGuid(), UserId = h.Actor, PropertyId = h.PropertyId,
                    RequestedAmount = 200, RequestedShares = 20, Status = "pending" };
                var debit = Guid.NewGuid();
                db.InvestmentApplications.Add(app);
                db.UserTransactions.Add(new UserTransaction { Id = debit, UserId = h.Actor, PropertyId = h.PropertyId,
                    Type = TransactionType.Investment, Amount = 200, Shares = 20 });
                db.ActionLogs.Add(new ActionLog { UserId = h.Actor, Action = "ApplicateForInvestment",
                    Details = JsonSerializer.Serialize(new { sourceId = app.Id, transactionId = debit }) });
                db.SaveChanges(); tx.Commit();
            });
        }
        finally { gate.Release.TrySetResult(); }
        var before = await reading;
        Assert.Equal(1000m, before.GetProperty("walletBalance").GetDecimal());
        Assert.Equal(0m, before.GetProperty("pendingApplicationsValue").GetDecimal());
        Assert.Equal(1100m, before.GetProperty("totalAssets").GetDecimal());
        var after = await h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{h.Actor}/total-assets");
        Assert.Equal(800m, after.GetProperty("walletBalance").GetDecimal());
        Assert.Equal(200m, after.GetProperty("pendingApplicationsValue").GetDecimal());
        Assert.Equal(1100m, after.GetProperty("totalAssets").GetDecimal());
        Assert.True(after.GetProperty("reserveComplete").GetBoolean());
    }

    [Local292Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Referral_discount_persists_but_reward_expires(bool expired)
    {
        using var h = Host();
        h.WithDb(db => {
            var offer = db.ShareOffers.Find(h.Offer)!;
            offer.BuyoutPricePerShare = 60; offer.LockedInvestedAmount = 20;
            db.Referrals.Add(new Referral { InviterUserId = h.Actor, RefereeUserId = h.Other,
                ReferrerRewardPercent = .05m, RewardValidUntil = DateTime.UtcNow.AddDays(expired ? -1 : 1) });
            db.SaveChanges();
        });
        h.Login(h.Other);
        var seller = await h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{h.Other}/total-assets");
        Assert.True(seller.GetProperty("hasReferrer").GetBoolean());
        Assert.Equal(.07m, seller.GetProperty("clubFeePercent").GetDecimal());
        h.Login(h.Admin, role: "admin");
        var inviter = await h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{h.Admin}/total-assets");
        Assert.False(inviter.GetProperty("hasReferrer").GetBoolean());
        h.Login(h.Actor);
        var buy = await h.Client.PostAsJsonAsync($"/api/share-offers/{h.Offer}/buy", new { sharesToBuy = 2, pinOrPassword = "1111" });
        Assert.Equal(HttpStatusCode.OK, buy.StatusCode);
        h.WithDb(db => {
            Assert.Equal(1113m, db.Users.Find(h.Other)!.WalletBalance);
            Assert.Equal(expired ? 880m : 880.35m, db.Users.Find(h.Actor)!.WalletBalance);
            Assert.Equal(expired ? 1007m : 1006.65m, db.Users.Find(h.Admin)!.WalletBalance);
        });
    }

    [Local292Fact]
    public async Task Legacy_demo_fee_is_read_once_and_ambiguity_is_reported()
    {
        using var h = Host(); h.Login(h.Demo, demo: true);
        h.WithDb(db => {
            db.DemoUserTransactions.Add(new DemoUserTransaction { DemoUserId = h.Demo, PropertyId = h.PropertyId,
                Type = TransactionType.ShareMarketSell, Amount = 1100, Notes = "Demo share market sell; fee=10,00" });
            db.SaveChanges();
        });
        async Task<JsonElement> Flow() => await h.Client.GetFromJsonAsync<JsonElement>("/api/personal-cash-flow");
        var recovered = await Flow();
        Assert.True(recovered.GetProperty("complete").GetBoolean());
        Assert.Contains(recovered.GetProperty("outflows").EnumerateArray(), x =>
            x.GetProperty("type").GetString() == "ShareMarketFee" && x.GetProperty("amount").GetDecimal() == 10);
        h.WithDb(db => {
            db.DemoUserTransactions.Add(new DemoUserTransaction { DemoUserId = h.Demo, PropertyId = h.PropertyId,
                Type = TransactionType.ShareMarketFee, Amount = 10 });
            db.SaveChanges();
        });
        var ambiguous = await Flow();
        Assert.False(ambiguous.GetProperty("complete").GetBoolean());
        Assert.Equal(10m, ambiguous.GetProperty("outflows").EnumerateArray().Single(x =>
            x.GetProperty("type").GetString() == "ShareMarketFee").GetProperty("amount").GetDecimal());
    }

    [Local292Fact]
    public async Task Legacy_demo_cancellation_is_recovered_without_double_counting()
    {
        using var h = Host(); h.Login(h.Demo, demo: true);
        var offer = Guid.NewGuid();
        h.WithDb(db => {
            db.DemoActionLogs.Add(new DemoActionLog { DemoUserId = h.Demo, Action = "CancelOffer",
                Details = $"Offer={offer}; Fee=5,00" }); db.SaveChanges();
        });
        async Task<JsonElement> Flow() => await h.Client.GetFromJsonAsync<JsonElement>("/api/personal-cash-flow");
        var recovered = await Flow();
        Assert.True(recovered.GetProperty("complete").GetBoolean());
        Assert.Equal(5m, recovered.GetProperty("outflows").EnumerateArray().Single(x =>
            x.GetProperty("type").GetString() == "CancelListingFee").GetProperty("amount").GetDecimal());
        h.WithDb(db => {
            db.DemoUserTransactions.Add(new DemoUserTransaction { DemoUserId = h.Demo, Type = TransactionType.CancelListingFee,
                Amount = 5, Notes = $"Demo cancellation fee; offer={offer}" }); db.SaveChanges();
        });
        var recorded = await Flow();
        Assert.True(recorded.GetProperty("complete").GetBoolean());
        Assert.Equal(5m, recorded.GetProperty("outflows").EnumerateArray().Single(x =>
            x.GetProperty("type").GetString() == "CancelListingFee").GetProperty("amount").GetDecimal());
    }

    [Local292Fact]
    public async Task Unproven_demo_reserve_is_not_normal_money_and_blocks_fee_settlement()
    {
        using var h = Host();
        h.WithDb(db => {
            db.DemoInvestmentApplications.Add(new DemoInvestmentApplication { DemoUserId = h.DemoOther,
                PropertyId = h.PropertyId, RequestedShares = 20, RequestedAmount = 200, Status = "carried" });
            var offer = db.DemoShareOffers.Find(h.DemoOffer)!;
            offer.BuyoutPricePerShare = 60; offer.LockedInvestedAmount = 20;
            db.UserTransactions.Add(new UserTransaction { UserId = h.Other, PropertyId = h.PropertyId,
                Type = TransactionType.Investment, Amount = 200, Shares = 20 });
            db.SaveChanges();
        });
        h.Login(h.DemoOther, demo: true);
        var assets = await h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{h.DemoOther}/total-assets");
        Assert.False(assets.GetProperty("reserveComplete").GetBoolean());
        Assert.Equal(0m, assets.GetProperty("pendingApplicationsValue").GetDecimal());
        Assert.Equal(JsonValueKind.Null, assets.GetProperty("clubStatus").ValueKind);
        h.Login(h.Demo, demo: true);
        var buy = await h.Client.PostAsJsonAsync($"/api/share-offers/{h.DemoOffer}/buy",
            new { sharesToBuy = 2, pinOrPassword = "4444" });
        Assert.Equal(HttpStatusCode.Conflict, buy.StatusCode);
        h.WithDb(db => {
            Assert.Equal(1000m, db.DemoUsers.Find(h.Demo)!.WalletBalance);
            Assert.Equal(1000m, db.DemoUsers.Find(h.DemoOther)!.WalletBalance);
            Assert.True(db.DemoShareOffers.Find(h.DemoOffer)!.IsActive);
            Assert.Empty(db.DemoUserTransactions.Where(t => t.DemoUserId == h.Demo || t.DemoUserId == h.DemoOther));
        });
    }

    [Local292Fact]
    public async Task Actual_demo_reservation_is_proven_and_available_shares_include_carried()
    {
        using var h = Host(); h.Login(h.Demo, demo: true);
        var apply = await h.Client.PostAsJsonAsync("/api/investments/apply",
            new { propertyId = h.PropertyId, requestedShares = 20, pinOrPassword = "4444" });
        Assert.Equal(HttpStatusCode.OK, apply.StatusCode);
        h.WithDb(db => {
            db.DemoInvestmentApplications.Single(x => x.DemoUserId == h.Demo).Status = "carried";
            db.SaveChanges();
        });
        var assets = await h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{h.Demo}/total-assets");
        Assert.True(assets.GetProperty("reserveComplete").GetBoolean());
        Assert.Equal(200m, assets.GetProperty("pendingApplicationsValue").GetDecimal());
        Assert.Equal(1100m, assets.GetProperty("totalAssets").GetDecimal());
        var workflow = await h.Client.GetFromJsonAsync<JsonElement>($"/api/investment-workflow/properties/{h.PropertyId}");
        Assert.Equal(68, workflow.GetProperty("availableShares").GetInt32());
    }

    private sealed class SnapshotGate : DbCommandInterceptor
    {
        public volatile bool Enabled;
        public TaskCompletionSource Reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData data, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
        {
            if (Enabled && command.CommandText.Contains("FROM \"Investments\"") && !Reached.Task.IsCompleted) {
                Reached.TrySetResult(); await Release.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);
            }
            return result;
        }
    }

    [Local292Fact]
    public async Task Demo_sale_and_cancel_record_wallet_deltas()
    {
        using var h = Host();
        h.WithDb(db => { var o = db.DemoShareOffers.Find(h.DemoOffer)!;
            db.DemoUsers.Find(h.Demo)!.WalletBalance = 2000; o.BuyoutPricePerShare = 550; o.LockedInvestedAmount = 1000;
            db.SaveChanges(); });
        h.Login(h.Demo, demo: true);
        var r = await h.Client.PostAsJsonAsync($"/api/share-offers/{h.DemoOffer}/buy", new { sharesToBuy = 2, pinOrPassword = "4444" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        h.WithDb(db => {
            Assert.Equal(900m, db.DemoUsers.Find(h.Demo)!.WalletBalance);
            Assert.Equal(2090m, db.DemoUsers.Find(h.DemoOther)!.WalletBalance);
            Assert.Equal(1100m, db.DemoUserTransactions.Single(t => t.DemoUserId == h.Demo && t.Type == TransactionType.ShareMarketBuy).Amount);
            Assert.Equal(1100m, db.DemoUserTransactions.Single(t => t.DemoUserId == h.DemoOther && t.Type == TransactionType.ShareMarketSell).Amount);
            Assert.Equal(10m, db.DemoUserTransactions.Single(t => t.DemoUserId == h.DemoOther && t.Type == TransactionType.ShareMarketFee).Amount);
        });
        h.Login(h.DemoOther, demo: true);
        var flow = await h.Client.GetFromJsonAsync<JsonElement>("/api/personal-cash-flow");
        Assert.Contains(flow.GetProperty("outflows").EnumerateArray(), x => x.GetProperty("type").GetString() == "ShareMarketFee" && x.GetProperty("amount").GetDecimal() == 10);
        var summary = await h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{h.DemoOther}/assets-summary");
        Assert.True(summary.GetProperty("historyComplete").GetBoolean());
        var last = summary.GetProperty("assetHistory").EnumerateArray().Last();
        Assert.Equal(1090m, last.GetProperty("total").GetDecimal());
        var cancelId = Guid.NewGuid();
        h.WithDb(db => {
            db.DemoShareOffers.Add(new DemoShareOffer { Id = cancelId, DemoSellerId = h.DemoOther, PropertyId = h.PropertyId,
                SharesForSale = 1, LockedInvestedAmount = 10, StartPricePerShare = 10, BuyoutPricePerShare = 10,
                ExpirationDate = DateTime.UtcNow.AddDays(1) });
            var setting = db.SystemSettings.Find("CancelListingFee");
            if (setting == null) db.SystemSettings.Add(new SystemSetting { Key = "CancelListingFee", Value = "5" });
            else setting.Value = "5";
            db.SaveChanges();
        });
        var cancel = await h.Client.PostAsJsonAsync($"/api/share-offers/{cancelId}/cancel", new { pinOrPassword = "5555" });
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        h.WithDb(db => {
            Assert.Equal(2085m, db.DemoUsers.Find(h.DemoOther)!.WalletBalance);
            Assert.Equal(5m, db.DemoUserTransactions.Single(t => t.DemoUserId == h.DemoOther && t.Type == TransactionType.CancelListingFee).Amount);
        });
    }
}
