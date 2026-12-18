using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RealEstateInvestment.Data;
using RealEstateInvestment.Enums;
using RealEstateInvestment.Helpers;
using RealEstateInvestment.Models;
using RealEstateInvestment.Services.Demo;
using Xunit;

namespace RealEstateInvestment.Tests;

public sealed class Fix3PostgresFactAttribute : FactAttribute
{
    public Fix3PostgresFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("QA_FIX3_DB") == null) Skip = "Requires isolated W4-Fix3 PostgreSQL";
    }
}

[Collection("Ledger292Postgres")]
public sealed class DemoTemplateFix3Tests
{
    [Fix3PostgresFact]
    public async Task Seed_clone_reset_trade_and_legacy_plan()
    {
        using var h = new FinancialTestHost(isolatedPostgres: Environment.GetEnvironmentVariable("QA_FIX3_DB")!);
        h.WithDb(db => {
            db.Properties.Find(h.PropertyId)!.MonthlyRentalIncome = 1000;
            db.SaveChanges();
        });
        async Task<T> Run<T>(Func<AppDbContext, Task<T>> f)
        {
            using var scope = h.Services.CreateScope();
            return await f(scope.ServiceProvider.GetRequiredService<AppDbContext>());
        }
        static DemoAccountFactory Factory(AppDbContext db) =>
            new(db, new DemoTemplateSeeder(db, NullLogger<DemoTemplateSeeder>.Instance));
        var template = await Run(db => new DemoTemplateSeeder(db, NullLogger<DemoTemplateSeeder>.Instance).EnsureTemplateExistsAsync());
        Assert.NotNull(template);
        var seller = await Run(db => Factory(db).CreateFromTemplateAsync(new("Seller", "seller@example.invalid", "test-password")));
        var buyer = await Run(db => Factory(db).CreateFromTemplateAsync(new("Buyer", "buyer@example.invalid", "test-password")));
        await Run(db => Factory(db).ResetFromTemplateAsync(seller.Id));

        Guid offer = default;
        foreach (var id in new[] { template!.Id, seller.Id, buyer.Id })
        {
            h.WithDb(db => {
                var user = db.DemoUsers.AsNoTracking().Single(x => x.Id == id);
                Assert.Equal(45270m, user.WalletBalance);
                var entries = db.DemoUserTransactions.AsNoTracking().Where(x => x.DemoUserId == id).ToList();
                Assert.All(entries, x => Assert.True(WalletTransactionDirection.Delta(x.Type, x.Amount).HasValue));
                Assert.Equal(45270m, entries.Sum(x => WalletTransactionDirection.Delta(x.Type, x.Amount)!.Value));
                Assert.Equal(45150m, entries.Single(x => x.Type == TransactionType.Deposit).Amount);
                var inv = db.DemoInvestments.AsNoTracking().Single(x => x.DemoUserId == id);
                var listing = db.DemoShareOffers.AsNoTracking().Single(x => x.DemoSellerId == id);
                Assert.Equal(8, inv.Shares); Assert.Equal(80m, inv.InvestedAmount);
                Assert.Equal(2, listing.SharesForSale); Assert.Equal(20m, listing.LockedInvestedAmount);
                Assert.Equal(inv.Id, listing.DemoInvestmentId);
                var app = db.DemoInvestmentApplications.AsNoTracking().Single(x => x.DemoUserId == id);
                var log = db.DemoActionLogs.AsNoTracking().Single(x => x.DemoUserId == id && x.Action == "ApplicateForInvestment");
                using var json = JsonDocument.Parse(log.Details);
                Assert.Equal(app.Id, json.RootElement.GetProperty("sourceId").GetGuid());
                Assert.Equal(id, json.RootElement.GetProperty("affectedUser").GetGuid());
                var debit = entries.Single(x => x.Id == json.RootElement.GetProperty("transactionId").GetGuid());
                Assert.Equal(50m, debit.Amount); Assert.Equal(app.CreatedAt, debit.Timestamp);
                Assert.True(entries.All(x => x.Timestamp <= DateTime.UtcNow));
                Assert.Equal(4, db.DemoMonthlyReports.Count(x => x.DemoUserId == id));
                if (id == seller.Id) offer = listing.Id;
            });
            if (id == template.Id) continue;
            h.Login(id, demo: true);
            var assets = await h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{id}/total-assets");
            Assert.True(assets.GetProperty("reserveComplete").GetBoolean());
            Assert.Equal(50m, assets.GetProperty("pendingApplicationsValue").GetDecimal());
            Assert.Equal(45420m, assets.GetProperty("totalAssets").GetDecimal());
        }
        h.WithDb(db => {
            db.DemoShareOfferBids.Add(new DemoShareOfferBid { DemoOfferId = offer, DemoBidderId = buyer.Id,
                BidPricePerShare = 11, Shares = 2 }); db.SaveChanges();
        });
        h.Login(buyer.Id, demo: true);
        var purchase = await h.Client.PostAsJsonAsync($"/api/share-offers/{offer}/buy",
            new { sharesToBuy = 2, pinOrPassword = "test-password" });
        Assert.Equal(HttpStatusCode.OK, purchase.StatusCode);
        h.WithDb(db => {
            Assert.Equal(45247.60m, db.DemoUsers.Find(buyer.Id)!.WalletBalance);
            Assert.Equal(45292.18m, db.DemoUsers.Find(seller.Id)!.WalletBalance);
            var sale = db.DemoUserTransactions.Where(x => x.DemoUserId == seller.Id).ToList();
            Assert.Equal(22.40m, sale.Single(x => x.Type == TransactionType.ShareMarketSell).Amount);
            Assert.Equal(.22m, sale.Single(x => x.Type == TransactionType.ShareMarketFee).Amount);
            Assert.Equal(45292.18m, sale.Sum(x => WalletTransactionDirection.Delta(x.Type, x.Amount)!.Value));
            Assert.Equal(1000m, db.Users.Find(h.Actor)!.WalletBalance);
            Assert.Empty(db.UserTransactions.Where(x => x.UserId == h.Actor));
        });
        h.Login(seller.Id, demo: true);
        var flow = await h.Client.GetFromJsonAsync<JsonElement>("/api/personal-cash-flow");
        Assert.True(flow.GetProperty("complete").GetBoolean());
        var summary = await h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{seller.Id}/assets-summary");
        Assert.True(summary.GetProperty("historyComplete").GetBoolean());

        await Run(db => Factory(db).ResetFromTemplateAsync(seller.Id));
        h.WithDb(db => {
            Assert.Equal(45270m, db.DemoUsers.Find(seller.Id)!.WalletBalance);
            Assert.Equal(45247.60m, db.DemoUsers.Find(buyer.Id)!.WalletBalance);
            Assert.Single(db.DemoShareTransactions.Where(x => x.DemoSellerId == seller.Id && x.DemoBuyerId == buyer.Id));
            Assert.Single(db.DemoShareOfferBids.Where(x => x.DemoOfferId == offer && x.DemoBidderId == buyer.Id));
            Assert.False(db.DemoShareOffers.Find(offer)!.IsActive);
        });
        // Simulate the three legacy cases in this isolated database only.
        var legacyId = Guid.NewGuid();
        var appIds = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        var owners = new[] { h.Demo, h.DemoOther, legacyId };
        h.WithDb(db => {
            var archived = db.DemoUsers.Find(template.Id)!;
            archived.IsTemplate = false; archived.DemoCode = "ARCHIVED-TEST-V2";
            archived.Email = "archived-v2@example.invalid"; archived.ClientNumber = "ARCHIVED-TEST-V2";
            db.DemoUsers.Find(h.DemoOther)!.IsActive = false;
            db.DemoUsers.Add(new DemoUser { Id = legacyId, DemoCode = "LEGACY-TEST", Email = "legacy@example.invalid",
                ClientNumber = "LEGACY-TEST", PasswordHash = "unused", SecretWord = "test", IsTemplate = true,
                IsActive = false, WalletBalance = 1000 });
            for (var i = 0; i < 3; i++) db.DemoInvestmentApplications.Add(new DemoInvestmentApplication {
                Id = appIds[i], DemoUserId = owners[i], PropertyId = h.PropertyId, RequestedAmount = 50,
                RequestedShares = 5, Status = "pending" });
            db.SaveChanges();
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Run(db => Factory(db).CreateFromTemplateAsync(new("Blocked", "blocked@example.invalid", "test-password"))));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Run(db => Factory(db).ResetFromTemplateAsync(seller.Id)));
        var investmentIds = new Guid[3];
        var offerIds = new Guid[3];
        h.WithDb(db => {
            for (var n = 0; n < 3; n++)
            {
                var investment = new DemoInvestment { DemoUserId = owners[n], PropertyId = h.PropertyId,
                    Shares = 10, InvestedAmount = 10000 };
                investmentIds[n] = investment.Id;
                var offer = new DemoShareOffer { DemoSellerId = owners[n], PropertyId = h.PropertyId,
                    DemoInvestmentId = investment.Id, SharesForSale = 2, LockedInvestedAmount = 2000,
                    StartPricePerShare = 1100, ExpirationDate = DateTime.UtcNow.AddDays(5) };
                offerIds[n] = offer.Id;
                db.DemoInvestments.Add(investment);
                db.DemoShareOffers.Add(offer);
                db.DemoUserTransactions.Add(new DemoUserTransaction { DemoUserId = owners[n],
                    PropertyId = h.PropertyId, Type = TransactionType.Investment, Amount = -10000, Shares = 10 });
                for (var month = 0; month < (n == 1 ? 4 : n == 0 ? 5 : 4); month++)
                    db.DemoMonthlyReports.Add(new DemoMonthlyReport { DemoUserId = owners[n],
                        ReportMonth = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(month),
                        WalletBalance = 1000, InvestmentValue = 10000, TotalCapital = 11000 });
            }
            db.SaveChanges();
        });
        var sqlPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../docs/sql/w4-fix3-demo-plan.sql"));
        var sql = await File.ReadAllTextAsync(sqlPath);
        void ReplaceInsert(string marker, IEnumerable<string> rows)
        {
            var start = sql.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(start >= 0);
            var end = sql.IndexOf(';', start);
            Assert.True(end > start);
            sql = sql[..start] + marker + " " + string.Join(",", rows) + sql[end..];
        }
        ReplaceInsert("INSERT INTO fix3_plan VALUES", Enumerable.Range(0, 3).Select(n =>
            $"('{appIds[n]}','{owners[n]}','{h.PropertyId}',50,5,1000,'{new[] { "active", "inactive", "template" }[n]}',true)"));
        ReplaceInsert("INSERT INTO fix4_listings VALUES", Enumerable.Range(0, 3).Select(n =>
            $"('{owners[n]}','{investmentIds[n]}','{offerIds[n]}','{h.PropertyId}',10,10000,2,2000,{(n == 0 ? 5 : 4)})"));
        async Task Execute(string command)
        {
            await Run(async db => {
                await db.Database.OpenConnectionAsync();
                await using var cmd = db.Database.GetDbConnection().CreateCommand();
                cmd.CommandText = command;
                await cmd.ExecuteNonQueryAsync();
                return true;
            });
        }
        await Execute(sql); // default rollback
        h.WithDb(db => {
            Assert.All(db.DemoInvestmentApplications.Where(x => appIds.Contains(x.Id)), a => Assert.Equal("pending", a.Status));
            Assert.All(db.DemoInvestments.Where(x => investmentIds.Contains(x.Id)), i => Assert.Equal(10, i.Shares));
            Assert.All(db.DemoShareOffers.Where(x => offerIds.Contains(x.Id)), o => Assert.True(o.IsActive));
        });
        var commit = sql.Replace("ROLLBACK;", "COMMIT;", StringComparison.Ordinal);
        await Execute(commit);
        await Execute(commit); // idempotent
        h.WithDb(db => {
            Assert.All(db.DemoInvestmentApplications.Where(x => appIds.Contains(x.Id)), a => Assert.Equal("rejected", a.Status));
            Assert.All(db.DemoUsers.Where(x => owners.Contains(x.Id)), u => Assert.Equal(1000m, u.WalletBalance));
            Assert.False(db.DemoUsers.Find(legacyId)!.IsTemplate);
            Assert.Equal(3, db.DemoActionLogs.Count(x => owners.Contains(x.DemoUserId) && x.Action == "W4Fix4LegacyReservationCancelled"));
            Assert.Equal(1, db.DemoActionLogs.Count(x => x.DemoUserId == legacyId && x.Action == "W4Fix4LegacyTemplateRetired"));
            for (var n = 0; n < 3; n++)
            {
                var investment = db.DemoInvestments.Find(investmentIds[n])!;
                Assert.Equal(n == 2 ? 10 : 8, investment.Shares);
                Assert.Equal(n == 2 ? 10000m : 8000m, investment.InvestedAmount);
                Assert.Equal(n != 2, db.DemoShareOffers.Find(offerIds[n])!.IsActive);
            }
            Assert.Equal(13, db.DemoMonthlyReports.Count(x => owners.Contains(x.DemoUserId)));
            var ledger = db.DemoUserTransactions.Where(x => owners.Contains(x.DemoUserId)).ToList();
            Assert.Equal(3, ledger.Count);
            Assert.All(ledger, t => { Assert.Equal(-10000m, t.Amount); Assert.Equal(10, t.Shares); });
            Assert.Equal(2, db.DemoActionLogs.Count(x => owners.Contains(x.DemoUserId) && x.Action == "W4Fix4LegacyListingCorrected"));
            Assert.Equal(1000m, db.Users.Find(h.Actor)!.WalletBalance);
        });
        var replacement = await Run(db => new DemoTemplateSeeder(db, NullLogger<DemoTemplateSeeder>.Instance).EnsureTemplateExistsAsync());
        Assert.NotNull(replacement);
        var afterPlan = await Run(db => Factory(db).CreateFromTemplateAsync(new("New", "after-plan@example.invalid", "test-password")));
        h.Login(afterPlan.Id, demo: true);
        var corrected = await h.Client.GetFromJsonAsync<JsonElement>($"/api/users/{afterPlan.Id}/total-assets");
        Assert.True(corrected.GetProperty("reserveComplete").GetBoolean());
        Assert.Equal(50m, corrected.GetProperty("pendingApplicationsValue").GetDecimal());
        h.WithDb(db => {
            Assert.Equal(4, db.DemoMonthlyReports.Count(x => x.DemoUserId == template.Id));
            Assert.Equal(45270m, db.DemoUsers.Find(seller.Id)!.WalletBalance);
        });
    }
}
