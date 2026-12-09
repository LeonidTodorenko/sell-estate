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
    public async Task ExtendedInvestmentForecastRecognizesMarinaRentalResidenceAndReturnsServerChart()
    {
        using var host = new AssistantTestHost();
        Seed(host, "Marina Rental Residence");
        var property = host.PropertyId;
        var approval = new ForecastRateApproval(new(-10, 2, 6), "Test committee assumptions", DateOnly.FromDateTime(DateTime.UtcNow));
        host.Login(host.Admin, role: "admin");
        Assert.Equal(HttpStatusCode.NoContent, (await host.Client.PutAsJsonAsync($"/api/admin/forecast-rates?propertyId={property}", approval)).StatusCode);
        host.Login(host.Actor);

        var answer = await Ask(host, "Show an extended investment projection for Marina Rental Residence");

        Assert.Equal("investment-scenario", answer.Topic);
        Assert.True(answer.Forecast is not null, $"{answer.Status}: {answer.Answer}");
        Assert.Equal(property, answer.Forecast.Data.PropertyId);
        Assert.Equal(2m, answer.Forecast.Data.Scenarios.Single(s => s.Id == "base").AnnualGrowthPercent);
        Assert.False(answer.Forecast.Rental);
        Assert.Null(answer.Forecast.Data.RentAssumptions);
        Assert.Contains(answer.Forecast.Data.CashFlow, point => point.Year == 5);
        Assert.Contains(answer.Forecast.Data.RentalProjection.MissingInputs, key => key == "rentStartDate");

        var asOf = DateOnly.FromDateTime(DateTime.UtcNow);
        var request = new ForecastRequest(1, approval.Rates, asOf, [1, 3, 5, 10], null);
        var plannerResponse = await host.Client.PostAsJsonAsync($"/api/properties/{property}/investment-forecast", request);
        plannerResponse.EnsureSuccessStatusCode();
        var plannerData = await plannerResponse.Content.ReadFromJsonAsync<ForecastResponse>();
        var propertyInsight = await host.Client.GetFromJsonAsync<AssistantAnswer>($"/api/assistant/property-insights/{property}");
        Assert.Equal(JsonSerializer.Serialize(plannerData), JsonSerializer.Serialize(propertyInsight!.Forecast!.Data));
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
