using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Text.Json;
using System.Net.Http.Json;
using RealEstateInvestment.Models;
using RealEstateInvestment.Services.Assistant;
using RealEstateInvestment.Services.Forecast;
using Xunit;

namespace RealEstateInvestment.Tests;

public sealed class AssistantInvestmentIntelligenceTests
{
    [Fact]
    public async Task ComparisonUsesSharedForecastsAndPreservesUnknownsAndAccountScope()
    {
        var config = new ConfigurationManager();
        using var host = new AssistantTestHost(services => services.AddSingleton<IConfiguration>(config));
        var downtown = Seed(host, "Marina Rental Residence");
        var marina = host.PropertyId;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        config[$"Forecast:ConfirmedRentalStarts:{marina:D}"] = today.AddMonths(1).ToString("yyyy-MM-dd");
        host.WithDb(db =>
        {
            var second = db.Properties.Single(p => p.Id == downtown);
            second.Title = "Downtown Residence";
            second.RealPrice = null;
            second.MonthlyRentalIncome = 2000;
            var first = db.Properties.Single(p => p.Id == marina);
            first.Status = "rented";
            first.RealPrice = 120000;
            db.SaveChanges();
        });
        host.Login(host.Admin, role: "admin");
        var approval = new ForecastRateApproval(new(-10, 2, 6), "Comparison fixture", today);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PutAsJsonAsync(
            $"/api/admin/forecast-rates?propertyId={marina}", approval)).StatusCode);
        host.Login(host.Actor);
        var answer = await Ask(host, "Compare Marina Rental Residence and Downtown Residence");
        Assert.Equal(new[] { marina, downtown }.Order(), answer.ComparisonPropertyIds!.Order());
        var russian = await Ask(host, "Сравни Marina Rental Residence и Downtown Residence");
        Assert.Equal("ru", russian.Language);
        Assert.Equal(new[] { marina, downtown }.Order(), russian.ComparisonPropertyIds!.Order());

        var one = await Read(1, false);
        Assert.False(one.GetProperty("demo").GetBoolean());
        var first = one.GetProperty("items")[0];
        var second = one.GetProperty("items")[1];
        Assert.False(first.GetProperty("canApply").GetBoolean());
        Assert.Equal(0, first.GetProperty("purchasableShares").GetInt32());
        Assert.Equal(marina, first.GetProperty("id").GetGuid());
        Assert.Equal(20, second.GetProperty("purchasableShares").GetInt32());
        var held = Forecast(first);
        var incomplete = Forecast(second);
        Assert.Equal(1000m, held.OfferPricePerShare);
        Assert.Equal(120000m, held.RecordedPropertyPrice);
        Assert.Equal("confirmed", held.RentalStartSource);
        Assert.Equal(9m, held.CurrentRentalFeePercent);
        Assert.Equal(11, held.Scenarios[0].Points.Count);
        Assert.Equal(590m, held.RentalProjection.Points.Single(p => p.Year == 5).BeforeClubFee);
        Assert.Empty(incomplete.Scenarios);
        Assert.Null(incomplete.RecordedPropertyPrice);
        Assert.Null(incomplete.RentalProjection.Points.Single(p => p.Year == 5).BeforeClubFee);

        var four = await Read(4, true);
        var fourMarina = Forecast(four.GetProperty("items")[0]);
        var fourDowntown = Forecast(four.GetProperty("items")[1]);
        Assert.Equal(4, fourMarina.Shares);
        Assert.Equal(4, fourDowntown.Shares);
        Assert.Equal("forecast-period-start", fourDowntown.RentalStartSource);
        Assert.Equal(6720m, fourDowntown.RentalProjection.Points.Single(p => p.Year == 7).BeforeClubFee);
        Assert.Equal(6115.2m, fourDowntown.RentalProjection.Points.Single(p => p.Year == 7).AfterClubFee);
        var planner = await host.Client.PostAsJsonAsync($"/api/investment-planner/{marina}", new { shares = 4, horizon = 7, assumePeriodStart = true });
        planner.EnsureSuccessStatusCode();
        var plannerData = Forecast(await planner.Content.ReadFromJsonAsync<JsonElement>());
        Assert.Equal(plannerData.Scenarios[1].Points.Single(p => p.Year == 7), fourMarina.Scenarios[1].Points.Single(p => p.Year == 7));
        Assert.Equal(plannerData.RentalProjection.Points.Single(p => p.Year == 7), fourMarina.RentalProjection.Points.Single(p => p.Year == 7));

        host.Login(host.Demo, demo: true);
        var demo = await Read(4, true);
        Assert.True(demo.GetProperty("demo").GetBoolean());
        Assert.Equal(100, demo.GetProperty("items")[1].GetProperty("purchasableShares").GetInt32());
        Assert.Equal(0m, Forecast(demo.GetProperty("items")[1]).CurrentRentalFeePercent);
        Assert.Equal(6720m, Forecast(demo.GetProperty("items")[1]).RentalProjection.Points.Single(p => p.Year == 7).AfterClubFee);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.GetAsync(
            $"/api/investment-planner/comparison?first={marina}&second={marina}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.GetAsync(
            $"/api/investment-planner/comparison?first={marina}&second={downtown}&shares=101")).StatusCode);
        host.Client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync(
            $"/api/investment-planner/comparison?first={marina}&second={downtown}")).StatusCode);
        host.WithDb(db =>
        {
            Assert.Equal(1000m, db.Users.Single(u => u.Id == host.Actor).WalletBalance);
            Assert.Equal(10, db.Investments.Single(i => i.UserId == host.Actor).Shares);
            Assert.Equal(10, db.DemoInvestments.Single(i => i.DemoUserId == host.Demo).Shares);
        });

        async Task<JsonElement> Read(int shares, bool assume) =>
            await host.Client.GetFromJsonAsync<JsonElement>(
                $"/api/investment-planner/comparison?first={marina}&second={downtown}&shares={shares}&assumePeriodStart={assume}");

        static ForecastResponse Forecast(JsonElement item) => item.GetProperty("forecast")
            .Deserialize<ForecastResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    [Fact]
    public async Task DemoAvailabilityIsUsedInEnglishAndRussianComparisonsAndFollowUps()
    {
        using var host = new AssistantTestHost();
        Seed(host, "Marina Rental Residence");
        host.Login(host.Demo, demo: true);
        var en = await Ask(host, "Compare Marina Rental Residence and Creek Residence");
        Assert.Contains("available to purchase: 90", en.Answer);
        var ru = await Ask(host, "Сравни Marina Rental Residence и Creek Residence");
        Assert.Contains("доступно к покупке: 90", ru.Answer);
        var options = await Ask(host, "What can I buy with my current balance?");
        var follow = await Ask(host, "And if I buy 95 shares in Marina Rental Residence?", options.ConversationId);
        Assert.Contains("Available shares: 90", follow.Answer);
        Assert.Contains("too few available shares", follow.Answer);
        var ruOptions = await Ask(host, "Что можно купить на текущий баланс?");
        var ruFollow = await Ask(host, "А если купить 95 долей в Marina Rental Residence?", ruOptions.ConversationId);
        Assert.Contains("Свободно долей: 90", ruFollow.Answer);
        Assert.Contains("Свободных долей недостаточно", ruFollow.Answer);
    }

    [Fact]
    public async Task PlannerUsesApprovedRatesAndSeparatesDemoBalances()
    {
        using var host = new AssistantTestHost();
        Seed(host);
        host.Login(host.Actor);
        var missing = await host.Client.PostAsJsonAsync($"/api/investment-planner/{host.PropertyId}", new { shares = 1, horizon = 3 });
        missing.EnsureSuccessStatusCode();
        Assert.Equal(JsonValueKind.Null, (await missing.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("forecast").ValueKind);
        host.Login(host.Admin, role: "admin");
        var approval = new ForecastRateApproval(new(-10, 2, 6), "Test committee", DateOnly.FromDateTime(DateTime.UtcNow));
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PutAsJsonAsync(
            $"/api/admin/forecast-rates?propertyId={host.PropertyId}", approval)).StatusCode);
        host.Login(host.Actor);
        var request = new { shares = 2, horizon = 7 };
        var normal = await host.Client.PostAsJsonAsync($"/api/investment-planner/{host.PropertyId}", request);
        normal.EnsureSuccessStatusCode();
        var result = await normal.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(result.GetProperty("demo").GetBoolean());
        Assert.Equal(2000m, result.GetProperty("cost").GetDecimal());
        Assert.Equal(1000m, result.GetProperty("additionalFunds").GetDecimal());
        Assert.Contains(result.GetProperty("forecast").GetProperty("cashFlow").EnumerateArray(),
            p => p.GetProperty("year").GetInt32() == 7);
        var web = await host.Client.PostAsJsonAsync($"/api/properties/{host.PropertyId}/investment-forecast",
            new ForecastRequest(2, approval.Rates, null, [1, 3, 5, 7, 10], null));
        web.EnsureSuccessStatusCode();
        var webForecast = (await web.Content.ReadFromJsonAsync<ForecastResponse>())!;
        var mobileForecast = result.GetProperty("forecast").Deserialize<ForecastResponse>(
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(JsonSerializer.Serialize(webForecast.Scenarios), JsonSerializer.Serialize(mobileForecast.Scenarios));
        Assert.Equal(9m, mobileForecast.CurrentRentalFeePercent);
        Assert.Null(mobileForecast.RentAssumptions!.StartDate);
        host.Login(host.Demo, demo: true);
        var demo = await host.Client.PostAsJsonAsync($"/api/investment-planner/{host.PropertyId}", request);
        demo.EnsureSuccessStatusCode();
        Assert.True((await demo.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("demo").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.PostAsJsonAsync(
            $"/api/investment-planner/{host.PropertyId}", new { shares = 0, horizon = 11 })).StatusCode);
        var flows = await host.Client.GetFromJsonAsync<JsonElement>("/api/personal-cash-flow");
        Assert.True(flows.GetProperty("demo").GetBoolean());
    }

    [Fact]
    public async Task ExtendedInvestmentForecastRecognizesMarinaRentalResidenceAndReturnsServerChart()
    {
        var config = new ConfigurationManager();
        using var host = new AssistantTestHost(services => services.AddSingleton<IConfiguration>(config));
        Seed(host, "Marina Rental Residence");
        var property = host.PropertyId;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        host.WithDb(db =>
        {
            db.Investments.Single(i => i.UserId == host.Actor).Shares = 1;
            var marina = db.Properties.Single(p => p.Id == property);
            marina.RealPrice = 120000;
            marina.Status = "rented";
            db.Referrals.Add(new Referral { InviterUserId = host.Other, RefereeUserId = host.Actor,
                RewardValidUntil = DateTime.UtcNow.AddDays(-1) });
            db.SaveChanges();
        });
        var approval = new ForecastRateApproval(new(-10, 2, 6), "Test committee assumptions", today);
        host.Login(host.Admin, role: "admin");
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PutAsJsonAsync($"/api/admin/forecast-rates?propertyId={property}", approval)).StatusCode);
        host.Login(host.Actor);

        var answer = await Ask(host, "Forecast for Marina Rental Residence, 1 share, 5 years");
        var held = answer.Forecast!.Data;
        Assert.True(answer.Forecast.Rental);
        Assert.Equal(1L, held.OwnedShares);
        Assert.Equal(1200m, held.Scenarios[1].Points[0].PositionValue);
        Assert.Equal(7m, held.CurrentRentalFeePercent);
        Assert.Equal("current", held.RentalFeeSource);
        Assert.Equal("forecast-period-start", held.RentalStartSource);
        Assert.Equal(today, held.RentAssumptions!.StartDate);
        Assert.Equal(558m, held.RentalProjection.Points.Single(p => p.Year == 5).AfterClubFee);
        Assert.Equal(JsonSerializer.Serialize(held), JsonSerializer.Serialize(await Plan(1, 5, true)));

        var follow = await Ask(host, "А если 4 доли на 7 лет?", answer.ConversationId);
        Assert.Contains("Условные ставки", follow.Answer);
        var hypothetical = follow.Forecast!.Data;
        Assert.Equal(4, hypothetical.Shares);
        Assert.Equal(1L, hypothetical.OwnedShares);
        Assert.Equal(7m, hypothetical.CurrentRentalFeePercent);
        Assert.Equal(3124.8m, hypothetical.RentalProjection.Points.Single(p => p.Year == 7).AfterClubFee);
        Assert.Equal(JsonSerializer.Serialize(hypothetical), JsonSerializer.Serialize(await Plan(4, 7, true)));
        Assert.Equal(new[] { "negative", "base", "optimistic" }, hypothetical.Scenarios.Select(s => s.Id).ToArray());

        var unknown = await Plan(1, 5, false);
        Assert.Null(unknown.RentAssumptions!.StartDate);
        Assert.Null(unknown.RentalProjection.Points.Single(p => p.Year == 5).AfterClubFee);
        var confirmed = today.AddMonths(1);
        config[$"Forecast:ConfirmedRentalStarts:{property:D}"] = confirmed.ToString("yyyy-MM-dd");
        var confirmedPlan = await Plan(1, 5, true);
        Assert.Equal("confirmed", confirmedPlan.RentalStartSource);
        Assert.Equal(confirmed, confirmedPlan.RentAssumptions!.StartDate);
        var manual = await Plan(4, 7, true, new(today.AddMonths(2), 5, null));
        Assert.Equal("manual", manual.RentalStartSource);
        Assert.Equal("manual", manual.RentalFeeSource);
        Assert.Equal(7m, manual.CurrentRentalFeePercent);
        Assert.Equal(5m, manual.RentAssumptions!.FeePercent);

        async Task<ForecastResponse> Plan(int shares, int horizon, bool assumePeriodStart, RentAssumptions? rent = null)
        {
            using var response = await host.Client.PostAsJsonAsync($"/api/investment-planner/{property}",
                new { shares, horizon, assumePeriodStart, rent });
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("forecast")
                .Deserialize<ForecastResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        }
    }

    [Fact]
    public async Task AvailableBalanceRecommendationsAndFollowUpAreReadOnlySimulations()
    {
        using var host = new AssistantTestHost();
        var creek = Seed(host, "Marina Rental Residence");
        host.Login(host.Actor);

        var options = await Ask(host, "What can I buy with my current balance?");
        Assert.Equal("investment-recommendation", options.Topic);
        Assert.Contains("shares are available", options.Answer);
        Assert.Contains("leaving 100.00 USD", options.Answer);
        Assert.Contains("Creek Residence", options.Answer);
        Assert.Contains("0.0% to 90.0%", options.Answer);

        var forecast = await Ask(host, "Show an extended investment forecast for this property, 3 years, rates -10 0 1", options.ConversationId);
        Assert.Equal(creek, forecast.Forecast!.Data.PropertyId);
        Assert.Equal(3, forecast.Forecast.Horizon);
        var longer = await Ask(host, "And for 10 years?", options.ConversationId);
        Assert.Equal(10, longer.Forecast!.Horizon);

        var comparison = await Ask(host, "Compare this with Marina Rental Residence", options.ConversationId);
        Assert.Contains("Creek Residence", comparison.Answer);
        Assert.Contains("Marina Rental Residence", comparison.Answer);

        var modeled = await Ask(host, "And if I buy five shares?", options.ConversationId);
        Assert.Contains("5 shares", modeled.Answer);
        Assert.Contains("wallet remaining would be -3500.00 USD", modeled.Answer);
        Assert.Contains("0.0% to 97.8%", modeled.Answer);
        Assert.Contains("simulation only", modeled.Answer);
        host.WithDb(db => Assert.Equal(1000m, db.Users.Single(user => user.Id == host.Actor).WalletBalance));

        var russianOptions = await Ask(host, "Что можно купить на текущий баланс?");
        Assert.Contains("Лимит с учётом баланса", russianOptions.Answer);
        var russianModel = await Ask(host, "А если купить пять долей?", russianOptions.ConversationId);
        Assert.Contains("5 долей", russianModel.Answer);
        Assert.Contains("Это только моделирование", russianModel.Answer);
        Assert.Equal(HttpStatusCode.NoContent,
            (await host.Client.DeleteAsync($"/api/assistant/conversations/{russianOptions.ConversationId}")).StatusCode);
        var afterReset = await Ask(host, "А если купить пять долей?", russianOptions.ConversationId);
        Assert.NotEqual(russianOptions.ConversationId, afterReset.ConversationId);
        Assert.Null(afterReset.Forecast);
        Assert.Equal("unknown", afterReset.Status);

        var freshOptions = await Ask(host, "What can I buy with my current balance?");
        var specificProperty = await Ask(host, "If I purchase one share in Marina Rental Residence?", freshOptions.ConversationId);
        Assert.Contains("Marina Rental Residence", specificProperty.Answer);
        Assert.Contains("1 share at 1000.00 USD cost 1000.00 USD", specificProperty.Answer);
        Assert.Contains("wallet remaining would be 0.00 USD", specificProperty.Answer);
    }

    [Fact]
    public async Task ChatKeepsScenarioAcrossTurnsAndIsolatesAccounts()
    {
        using var host = new AssistantTestHost();
        var second = Seed(host, "Marina Residence\n\n");
        host.Login(host.Actor);
        var first = await Ask(host, "Show a forecast for Marina Residence, 2 shares, 3 years, rates -10 6 10");
        Assert.NotNull(first.Forecast);
        Assert.Equal(2, first.Forecast.Data.Shares);
        Assert.Equal(3, first.Forecast.Horizon);
        Assert.Equal(2120m, first.Forecast.Data.Scenarios[1].Points[1].PositionValue);
        var follow = await Ask(host, "Make it 4 shares for 7 years with rent from 2027-01-01 and fee 10%", first.ConversationId);
        Assert.Equal(4, follow.Forecast!.Data.Shares);
        Assert.Equal(7, follow.Forecast.Horizon);
        Assert.True(follow.Forecast.Rental);
        Assert.Equal(new DateOnly(2027, 1, 1), follow.Forecast.Data.RentAssumptions?.StartDate);
        var russian = await Ask(host, "Покажи прогноз на 4 доли и 7 лет", first.ConversationId);
        Assert.Equal(7, russian.Forecast!.Horizon);
        Assert.Equal(4, russian.Forecast.Data.Shares);
        Assert.Contains(russian.Forecast.Data.CashFlow, point => point.Year == 7);
        var changed = await Ask(host, "And for Creek Residence instead", first.ConversationId);
        Assert.Equal("no_data", changed.Status);
        changed = await Ask(host, "rates -10 6 10", first.ConversationId);
        Assert.Equal(second, changed.Forecast!.Data.PropertyId);
        Assert.Equal(4, changed.Forecast.Data.Shares);
        Assert.Null(changed.Forecast.Data.RentAssumptions?.StartDate);
        host.Login(host.Other);
        var foreign = await Ask(host, "Make it 5 shares", first.ConversationId);
        Assert.NotEqual(first.ConversationId, foreign.ConversationId);
        Assert.Null(foreign.Forecast);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NormalizesNamesSeparatesGeneralQuestionsAndResetsConversation(bool demo)
    {
        using var host = new AssistantTestHost();
        Seed(host, "  Damac  lagoons\r\n");
        host.Login(demo ? host.Demo : host.Actor, demo: demo);
        var forecast = await Ask(host, "Forecast for DAMAC\n LAGOONS, 2 shares, 5 years, rates -10 -6 -2");
        Assert.NotNull(forecast.Forecast);
        Assert.Equal(demo, forecast.Forecast.Demo);
        Assert.Equal(-6m, forecast.Forecast.Data.Scenarios.Single(s => s.Id == "base").AnnualGrowthPercent);
        var general = await Ask(host, "In one sentence, explain why gross rental yield differs from net yield.", forecast.ConversationId);
        Assert.Null(general.Forecast);
        var comparison = await Ask(host, "Compare Damac  lagoons and Creek Residence");
        Assert.Contains("Creek Residence", comparison.Answer);
        Assert.Contains("Damac", comparison.Answer);
        Assert.Equal(HttpStatusCode.NoContent,
            (await host.Client.DeleteAsync($"/api/assistant/conversations/{forecast.ConversationId}")).StatusCode);
        var fresh = await Ask(host, "Make it 4 shares and 7 years", forecast.ConversationId);
        Assert.NotEqual(forecast.ConversationId, fresh.ConversationId);
        Assert.Null(fresh.Forecast);
        host.WithDb(db =>
        {
            db.Properties.Add(new Property
            {
                Id = Guid.NewGuid(), Title = "DAMAC LAGOONS", Location = "Fixture",
                TotalShares = 100, AvailableShares = 20, Status = "available", Price = 90000
            });
            db.SaveChanges();
        });
        var ambiguous = await Ask(host, "Forecast for Damac lagoons, 2 shares, 5 years, rates -10 6 10");
        Assert.Null(ambiguous.Forecast);
        Assert.Contains("Which property", ambiguous.Answer);
    }

    [Fact]
    public async Task ApprovalsAreAdminOnlyAndRecommendationsUseOwnerBalanceAndHoldings()
    {
        using var host = new AssistantTestHost();
        var second = Seed(host);
        var approval = new ForecastRateApproval(new(-10, 0, 1), "Committee assumptions", DateOnly.FromDateTime(DateTime.UtcNow));
        host.Login(host.Actor, role: "admin");
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.PutAsJsonAsync("/api/admin/forecast-rates", approval)).StatusCode);
        host.Login(host.Admin, role: "admin");
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PutAsJsonAsync("/api/admin/forecast-rates", approval)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PutAsJsonAsync($"/api/admin/forecast-rates?propertyId={second}",
            approval with { Rates = new(-12, 1, 3), Source = "Property committee" })).StatusCode);
        host.Login(host.Actor);
        var forecast = await Ask(host, "Forecast for Creek Residence");
        Assert.NotNull(forecast.Forecast);
        Assert.Equal(-12m, forecast.Forecast.Data.Scenarios[0].AnnualGrowthPercent);
        Assert.Contains("Property committee", forecast.Answer);
        var compare = await Ask(host, "Compare Marina Residence and Creek Residence");
        Assert.Contains("Marina Residence", compare.Answer);
        Assert.Contains("Creek Residence", compare.Answer);
        var list = await Ask(host, "Recommend properties with budget 2000");
        Assert.Contains("1000.00 USD", list.Answer);
        Assert.Contains("Creek Residence", list.Answer);
        Assert.True(list.Answer.IndexOf("Creek Residence", StringComparison.Ordinal) < list.Answer.IndexOf("Marina Residence", StringComparison.Ordinal));
        Assert.Contains("Already held", list.Answer);
        Assert.Contains("Conditional one-year position values", list.Answer);
        Assert.Contains("stress 704.00 USD, base 808.00 USD, optimistic 824.00 USD", list.Answer);
        var market = await Ask(host, "Dubai market");
        Assert.Equal("dubai-market", market.Topic);
        Assert.Contains("unavailable", market.Answer);
    }

    [Fact]
    public async Task InsightsReadOnlyAndScopedToCurrentActor()
    {
        using var host = new AssistantTestHost();
        var property = Seed(host);
        host.Login(host.Actor);
        var noRates = await host.Client.GetFromJsonAsync<AssistantAnswer>($"/api/assistant/property-insights/{property}");
        Assert.Equal("no_data", noRates!.Status);
        Assert.Null(noRates.Forecast);
        var actor = await host.Client.GetFromJsonAsync<JsonElement>("/api/assistant/portfolio-insights");
        Assert.Equal(1, actor.GetProperty("propertyCount").GetInt32());
        Assert.Equal(100m, actor.GetProperty("concentration").GetDecimal());
        host.Login(host.Other);
        var other = await host.Client.GetFromJsonAsync<JsonElement>("/api/assistant/portfolio-insights");
        Assert.Equal(0, other.GetProperty("propertyCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, other.GetProperty("concentration").ValueKind);
        host.Login(host.Demo, demo: true);
        var demo = await host.Client.GetFromJsonAsync<JsonElement>("/api/assistant/portfolio-insights");
        Assert.True(demo.GetProperty("demo").GetBoolean());
        Assert.Equal(1, demo.GetProperty("propertyCount").GetInt32());
    }

    [Fact]
    public async Task PropertyInsightsAllowCurrentAdminButNotImpersonationOrDemoAdmin()
    {
        using var host = new AssistantTestHost();
        var property = Seed(host, "Marina Rental Residence");
        var approval = new ForecastRateApproval(new(-10, 6, 10), "Fixture assumptions", DateOnly.FromDateTime(DateTime.UtcNow));
        host.Login(host.Admin, role: "admin");
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PutAsJsonAsync($"/api/admin/forecast-rates?propertyId={property}", approval)).StatusCode);
        var path = $"/api/assistant/property-insights/{property}";
        var admin = await host.Client.GetFromJsonAsync<AssistantAnswer>(path);
        Assert.NotNull(admin!.Forecast);
        host.Login(host.Actor);
        var investor = await host.Client.GetFromJsonAsync<AssistantAnswer>(path);
        Assert.Equal(JsonSerializer.Serialize(admin.Forecast.Data), JsonSerializer.Serialize(investor!.Forecast!.Data));
        host.Login(host.Actor, role: "admin");
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync(path)).StatusCode);
        host.Login(host.Demo, demo: true, role: "admin");
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync(path)).StatusCode);
        host.Login(host.Demo, demo: true);
        Assert.True((await host.Client.GetFromJsonAsync<AssistantAnswer>(path))!.Forecast!.Demo);
        host.WithDb(db => { db.Users.Single(u => u.Id == host.Admin).IsBlocked = true; db.SaveChanges(); });
        host.Login(host.Admin, role: "admin");
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.GetAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData(0, false, false, false)]
    [InlineData(100, false, false, false)]
    [InlineData(3500, false, false, false)]
    [InlineData(1000, true, false, false)]
    [InlineData(1000, true, true, false)]
    [InlineData(1000, true, false, true)]
    public async Task RecommendationsRespectWalletAvailabilityAndHoldings(int balance, bool held, bool diversified, bool pending)
    {
        using var host = new AssistantTestHost();
        var second = Seed(host, "Marina Rental Residence");
        host.WithDb(db =>
        {
            db.Users.Single(u => u.Id == host.Actor).WalletBalance = balance;
            if (!held) db.Investments.RemoveRange(db.Investments.Where(i => i.UserId == host.Actor));
            if (diversified) db.Investments.Add(new Investment { UserId = host.Actor, PropertyId = second, Shares = 10, InvestedAmount = 10000 });
            if (pending) db.InvestmentApplications.Add(new InvestmentApplication { UserId = host.Actor, PropertyId = host.PropertyId, RequestedShares = 2, RequestedAmount = 2000, Status = "pending" });
            db.Properties.Single(p => p.Id == second).Status = "sold";
            db.Properties.Single(p => p.Id == host.PropertyId).AvailableShares = 2;
            db.SaveChanges();
        });
        host.Login(host.Actor);
        var answer = await Ask(host, "What can I buy with my current balance?");
        if (balance < 1000) Assert.Contains("No eligible options", answer.Answer);
        else
        {
            Assert.Contains("2 shares are available", answer.Answer);
            Assert.Contains(balance == 3500 ? "At most 2 fit" : "At most 1 fit", answer.Answer);
            if (held) Assert.Contains("Already held", answer.Answer);
            if (diversified) Assert.Contains("concentration", answer.Answer);
        }
        host.WithDb(db => Assert.Equal((decimal)balance, db.Users.Single(u => u.Id == host.Actor).WalletBalance));
    }

    [Fact]
    public async Task RecommendationsUseDemoCapacityAndExcludeClosedStages()
    {
        using var host = new AssistantTestHost();
        var second = Seed(host, "Marina Rental Residence");
        host.WithDb(db =>
        {
            db.Properties.Single(p => p.Id == host.PropertyId).AvailableShares = 0;
            db.Properties.Single(p => p.Id == second).Status = "sold";
            db.DemoUsers.Single(u => u.Id == host.Demo).WalletBalance = 1000;
            db.SaveChanges();
        });
        host.Login(host.Actor);
        Assert.Contains("No eligible options", (await Ask(host, "What can I buy with my current balance?")).Answer);
        host.Login(host.Demo, demo: true);
        Assert.Contains("90 shares are available", (await Ask(host, "What can I buy with my current balance?")).Answer);
        host.WithDb(db =>
        {
            db.PaymentPlans.Single(p => p.PropertyId == host.PropertyId).EventDate = DateTime.UtcNow.AddDays(1);
            db.SaveChanges();
        });
        Assert.Contains("No eligible options", (await Ask(host, "What can I buy with my current balance?")).Answer);
    }

    [Fact]
    public async Task MarinaForecastUsesSavedValuationAndKeepsUnknownInputsNull()
    {
        using var host = new AssistantTestHost();
        Seed(host, "Marina Rental Residence");
        host.Login(host.Actor);
        var date = new DateOnly(2026, 1, 1);
        var request = new ForecastRequest(2, new(-10, 6, 10), date, [1, 3, 5, 7, 10], new(date, 10, 0));
        var planner = await host.Client.PostAsJsonAsync($"/api/properties/{host.PropertyId}/investment-forecast", request);
        planner.EnsureSuccessStatusCode();
        var data = (await planner.Content.ReadFromJsonAsync<ForecastResponse>())!;
        Assert.Equal(2000m, data.PrimaryPurchaseCost);
        Assert.Equal(2382.03m, data.Scenarios.Single(s => s.Id == "base").Points.Single(p => p.Year == 3).PositionValue);
        var year = data.RentalProjection.Points.Single(p => p.Year == 1);
        Assert.Equal(240m, year.BeforeClubFee);
        Assert.Equal(24m, year.AssumedClubFee);
        Assert.Equal(216m, year.AfterClubFee);
        var assistant = await host.Client.PostAsJsonAsync($"/api/assistant/investment-forecast/{host.PropertyId}", request);
        assistant.EnsureSuccessStatusCode();
        var answer = await assistant.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonSerializer.Serialize(data), JsonSerializer.Serialize(answer.GetProperty("chart").Deserialize<ForecastResponse>(new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        host.WithDb(db => { db.Properties.Single(p => p.Id == host.PropertyId).RealPrice = null; db.SaveChanges(); });
        var missing = await host.Client.PostAsJsonAsync($"/api/properties/{host.PropertyId}/investment-forecast", request with { Rent = null });
        missing.EnsureSuccessStatusCode();
        var partial = (await missing.Content.ReadFromJsonAsync<ForecastResponse>())!;
        Assert.Null(partial.Scenarios[1].Points[1].PositionValue);
        Assert.Null(partial.RentalProjection.Points[1].AfterClubFee);
        Assert.Contains("recordedPropertyPrice", partial.MissingInputs);
        Assert.Contains("rentStartDate", partial.MissingInputs);
    }

    private static Guid Seed(AssistantTestHost host, string firstTitle = "Marina Residence")
    {
        var id = Guid.NewGuid();
        host.WithDb(db =>
        {
            var first = db.Properties.Single();
            first.Title = firstTitle;
            first.Price = 100000;
            first.RealPrice = 100000;
            first.MonthlyRentalIncome = 1000;
            first.Status = "available";
            first.AvailableShares = 8;
            db.Properties.Add(new Property
            {
                Id = id, Title = "Creek Residence", Location = "Fixture", TotalShares = 100,
                Status = "available", Price = 90000, RealPrice = 80000, AvailableShares = 20
            });
            db.PaymentPlans.AddRange(
                new PaymentPlan { PropertyId = first.Id, Total = 100000, EventDate = DateTime.UtcNow.AddDays(-1), DueDate = DateTime.UtcNow.AddDays(1) },
                new PaymentPlan { PropertyId = id, Total = 90000, EventDate = DateTime.UtcNow.AddDays(-1), DueDate = DateTime.UtcNow.AddDays(1) });
            db.Users.Single(user => user.Id == host.Admin).Role = "admin";
            db.SaveChanges();
        });
        return id;
    }

    private static async Task<AssistantAnswer> Ask(AssistantTestHost host, string text, Guid? conversationId = null)
    {
        using var response = await host.Client.PostAsJsonAsync("/api/assistant/ask", new { text, conversationId, allowExternal = false });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AssistantAnswer>())!;
    }
}
