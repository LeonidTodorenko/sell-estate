using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RealEstateInvestment.Models;
using Xunit;

namespace RealEstateInvestment.Tests;

public sealed class InvestmentAnalyticsTests
{
    [Fact]
    public async Task PortfolioAndMarketUseSeparateAccountScopesAndRecordedRows()
    {
        using var host = new AssistantTestHost();
        var first = host.PropertyId;
        var second = Guid.NewGuid();
        var demoOther = Guid.NewGuid();
        var now = DateTime.UtcNow;
        host.WithDb(db =>
        {
            db.Properties.Single(p => p.Id == first).Title = "Marina Rental Residence";
            db.Properties.Add(new Property { Id = second, Title = "Downtown Residence", Location = "Fixture", Price = 2000, TotalShares = 100 });
            db.DemoUsers.Add(new DemoUser { Id = demoOther, DemoCode = demoOther.ToString(), Email = demoOther + "@example.invalid",
                ClientNumber = demoOther.ToString(), PasswordHash = "fixture", IsActive = true });
            db.Investments.Add(new Investment { UserId = host.Actor, PropertyId = second, Shares = 4, InvestedAmount = 80 });
            db.ShareOffers.AddRange(
                new ShareOffer { SellerId = host.Actor, PropertyId = first, SharesForSale = 2, StartPricePerShare = 10, ExpirationDate = now.AddDays(2) },
                new ShareOffer { SellerId = host.Other, PropertyId = first, SharesForSale = 6, StartPricePerShare = 20, ExpirationDate = now.AddDays(1) },
                new ShareOffer { SellerId = host.Actor, PropertyId = second, SharesForSale = 1, StartPricePerShare = 30, ExpirationDate = now.AddDays(-1) },
                new ShareOffer { SellerId = host.Actor, PropertyId = second, SharesForSale = 99, StartPricePerShare = 50, IsActive = false, ExpirationDate = now.AddDays(1) });
            db.ShareTransactions.AddRange(
                new ShareTransaction { BuyerId = host.Actor, SellerId = host.Other, PropertyId = first, Shares = 2, PricePerShare = 15, Timestamp = now.AddDays(-2) },
                new ShareTransaction { BuyerId = host.Other, SellerId = host.Actor, PropertyId = first, Shares = 3, PricePerShare = 20, Timestamp = now.AddDays(-2) },
                new ShareTransaction { BuyerId = host.Actor, SellerId = host.Other, PropertyId = first, Shares = 4, PricePerShare = 25, Timestamp = now.AddDays(-45) },
                new ShareTransaction { BuyerId = host.Actor, SellerId = host.Other, PropertyId = first, Shares = 9, PricePerShare = 99, Timestamp = now.AddDays(-100) });
            db.DemoShareOffers.Add(new DemoShareOffer { DemoSellerId = demoOther, PropertyId = first, SharesForSale = 1, StartPricePerShare = 42, ExpirationDate = now.AddDays(1) });
            db.DemoShareTransactions.Add(new DemoShareTransaction { DemoBuyerId = host.Demo, DemoSellerId = demoOther, PropertyId = first, Shares = 1, PricePerShare = 43, Timestamp = now.AddDays(-1) });
            db.SaveChanges();
        });
        host.Login(host.Actor);
        var portfolio = await Read("portfolio");
        Assert.Equal(2, portfolio.GetProperty("propertyCount").GetInt32());
        Assert.Equal(220m, portfolio.GetProperty("total").GetDecimal());
        Assert.Equal(40m, portfolio.GetProperty("listedValue").GetDecimal());
        Assert.Equal(first, portfolio.GetProperty("largest").GetProperty("propertyId").GetGuid());
        Assert.Equal(120m / 220m * 100, portfolio.GetProperty("largestPercent").GetDecimal());
        var market = await Read("marketplace");
        var row = Item(market, first);
        Assert.Equal(2, row.GetProperty("activeListings").GetInt32());
        Assert.Equal(8, row.GetProperty("listedShares").GetInt64());
        Assert.Equal(10m, row.GetProperty("minOfferPrice").GetDecimal());
        Assert.Equal(20m, row.GetProperty("maxOfferPrice").GetDecimal());
        Assert.Equal(17.5m, row.GetProperty("averageOfferPrice").GetDecimal());
        Assert.Equal(2, row.GetProperty("last30").GetProperty("trades").GetInt32());
        Assert.Equal(5, row.GetProperty("last30").GetProperty("shares").GetInt64());
        Assert.Equal(90m, row.GetProperty("last30").GetProperty("volume").GetDecimal());
        Assert.Equal(3, row.GetProperty("last90").GetProperty("trades").GetInt32());
        Assert.Equal(190m, row.GetProperty("last90").GetProperty("volume").GetDecimal());
        Assert.Equal(18m, row.GetProperty("history")[1].GetProperty("price").GetDecimal());
        var empty = Item(market, second);
        Assert.Equal(0, empty.GetProperty("activeListings").GetInt32());
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("averageOfferPrice").ValueKind);
        Assert.Equal(0m, empty.GetProperty("last90").GetProperty("volume").GetDecimal());
        Assert.Equal(0, empty.GetProperty("history").GetArrayLength());

        host.Login(host.Demo, demo: true);
        var demo = await Read("portfolio");
        Assert.True(demo.GetProperty("demo").GetBoolean());
        Assert.Equal(100m, demo.GetProperty("total").GetDecimal());
        Assert.Equal(0m, demo.GetProperty("listedValue").GetDecimal());
        var demoMarket = Item(await Read("marketplace"), first);
        Assert.Equal(42m, demoMarket.GetProperty("averageOfferPrice").GetDecimal());
        Assert.Equal(43m, demoMarket.GetProperty("last30").GetProperty("volume").GetDecimal());
        host.Login(host.Other);
        var other = await Read("portfolio");
        Assert.Equal(60m, other.GetProperty("total").GetDecimal());
        Assert.Equal(60m, other.GetProperty("listedValue").GetDecimal());

        host.WithDb(db =>
        {
            db.Properties.Single(p => p.Id == second).TotalShares = 0;
            db.ShareOffers.Add(new ShareOffer { SellerId = host.Other, PropertyId = first, SharesForSale = 1, StartPricePerShare = 0, ExpirationDate = now.AddDays(1) });
            db.ShareTransactions.Add(new ShareTransaction { BuyerId = host.Actor, SellerId = host.Other, PropertyId = first, Shares = 1, PricePerShare = 0, Timestamp = now.AddDays(-1) });
            db.SaveChanges();
        });
        host.Login(host.Actor);
        var incomplete = await Read("portfolio");
        Assert.Equal(JsonValueKind.Null, incomplete.GetProperty("total").ValueKind);
        Assert.Equal(JsonValueKind.Null, incomplete.GetProperty("largest").ValueKind);
        var incompleteMarket = Item(await Read("marketplace"), first);
        Assert.Equal(JsonValueKind.Null, incompleteMarket.GetProperty("averageOfferPrice").ValueKind);
        Assert.Equal(JsonValueKind.Null, incompleteMarket.GetProperty("last30").GetProperty("volume").ValueKind);
        Assert.Equal(6, incompleteMarket.GetProperty("last30").GetProperty("shares").GetInt64());
        host.Login(host.Admin);
        var emptyPortfolio = await Read("portfolio");
        Assert.Equal(0, emptyPortfolio.GetProperty("propertyCount").GetInt32());
        Assert.Equal(0m, emptyPortfolio.GetProperty("total").GetDecimal());
        Assert.Equal(JsonValueKind.Null, emptyPortfolio.GetProperty("largestPercent").ValueKind);
        host.Client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/analytics/portfolio")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync("/api/analytics/marketplace")).StatusCode);

        async Task<JsonElement> Read(string path) => await host.Client.GetFromJsonAsync<JsonElement>("/api/analytics/" + path);
        static JsonElement Item(JsonElement data, Guid id) =>
            data.GetProperty("items").EnumerateArray().Single(p => p.GetProperty("propertyId").GetGuid() == id);
    }
}
