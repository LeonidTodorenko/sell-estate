using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealEstateInvestment.Data;
using RealEstateInvestment.Helpers;
using RealEstateInvestment.Services.Assistant;
using RealEstateInvestment.Services.Forecast;

namespace RealEstateInvestment.Controllers;

[ApiController]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/investment-planner")]
public sealed class InvestmentPlannerController(AppDbContext db, IConfiguration config) : ControllerBase
{
    public sealed record PlannerRequest(int Shares, int Horizon, RentAssumptions? Rent,
        GrowthScenarios? Growth = null, bool AssumePeriodStart = false);
    public sealed record Position(Guid PropertyId, string Name, decimal Amount);

    [HttpGet("comparison")]
    public async Task<IActionResult> Compare(Guid first, Guid second, int shares = 1,
        bool assumePeriodStart = false, CancellationToken ct = default)
    {
        if (await FinancialActor.ValidateAsync(User, db, ct) is { } denied) return denied;
        if (first == Guid.Empty || second == Guid.Empty || first == second || shares < 1) return BadRequest();
        await using var snapshot = await db.Database.BeginTransactionAsync(
            db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite" ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead, ct);
        var properties = await db.Properties.ExcludeTechnicalFixtures().AsNoTracking().Include(p => p.PaymentPlans)
            .Where(p => (p.Id == first || p.Id == second) && p.Status != "declined")
            .ToDictionaryAsync(p => p.Id, ct);
        if (properties.Count != 2) return NotFound();
        if (properties.Values.Any(p => p.TotalShares > 0 && shares > p.TotalShares)) return BadRequest();

        var demo = User.IsDemo();
        var owner = User.GetUserId();
        var now = DateTime.UtcNow;
        var today = DateOnly.FromDateTime(now);
        var horizons = Enumerable.Range(1, 10).ToArray();
        var items = new List<object>(2);
        foreach (var id in new[] { first, second })
        {
            var property = properties[id];
            var (approval, scope) = await ForecastDefaults.ReadRatesAsync(db, id, today, ct);
            var forecast = await ForecastDefaults.CalculateAsync(db, config, property,
                new ForecastRequest(shares, approval?.Rates, today, horizons, null), today, owner, demo,
                assumePeriodStart, includeRent: true, ct);
            var available = demo ? await InvestmentStages.DemoAvailableSharesAsync(db, property) : property.AvailableShares;
            var canApply = InvestmentStages.CanApply(property, InvestmentStages.Ordered(property.PaymentPlans), available, now);
            items.Add(new
            {
                id, title = property.Title, canApply,
                purchasableShares = canApply ? available : 0,
                rateSource = approval?.Source, ratesAsOf = approval?.AsOf, rateScope = scope, forecast
            });
        }
        await snapshot.CommitAsync(ct);
        return Ok(new { demo, shares, items });
    }

    [HttpPost("{propertyId:guid}")]
    [RequestSizeLimit(1024)]
    public async Task<IActionResult> Calculate(Guid propertyId, PlannerRequest request, CancellationToken ct)
    {
        if (await FinancialActor.ValidateAsync(User, db, ct) is { } denied) return denied;
        if (request.Shares < 1 || request.Horizon is < 1 or > 10) return BadRequest();
        if (request.Growth is { } custom && (custom.Negative >= 0 ||
            custom.Negative > custom.Base || custom.Base > custom.Optimistic)) return BadRequest();
        var property = await db.Properties.ExcludeTechnicalFixtures().AsNoTracking().Include(p => p.PaymentPlans)
            .SingleOrDefaultAsync(p => p.Id == propertyId && p.Status != "declined", ct);
        if (property is null) return NotFound();
        if (property.TotalShares <= 0 || request.Shares > property.TotalShares) return BadRequest();
        var demo = User.IsDemo();
        var owner = User.GetUserId();
        var balance = demo
            ? await db.DemoUsers.Where(x => x.Id == owner).Select(x => x.WalletBalance).SingleAsync(ct)
            : await db.Users.Where(x => x.Id == owner).Select(x => x.WalletBalance).SingleAsync(ct);
        var available = demo ? await InvestmentStages.DemoAvailableSharesAsync(db, property) : property.AvailableShares;
        var canApply = InvestmentStages.CanApply(property, InvestmentStages.Ordered(property.PaymentPlans), available, DateTime.UtcNow);
        var positions = await InvestmentChoices.PositionValuesAsync(db, owner, demo, ct);
        var ids = positions.Keys.Append(propertyId).Distinct().ToArray();
        var names = await db.Properties.AsNoTracking().Where(p => ids.Contains(p.Id)).Select(p => new { p.Id, p.Title })
            .ToDictionaryAsync(p => p.Id, p => p.Title, ct);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var approval = request.Growth is null ? (await ForecastDefaults.ReadRatesAsync(db, propertyId, today, ct)).Approval : null;
        var growth = request.Growth ?? approval?.Rates;
        var forecast = growth is null ? null : await ForecastDefaults.CalculateAsync(db, config, property,
            new ForecastRequest(request.Shares, growth, today, new[] { 1, 3, 5, 10, request.Horizon }.Distinct().Order().ToArray(), request.Rent),
            today, owner, demo, request.AssumePeriodStart, true, ct);
        decimal? cost = forecast?.PrimaryPurchaseCost ?? (property.Price > 0
            ? Math.Round(property.Price / property.TotalShares * request.Shares, 2) : null);
        var current = positions.Select(p => new Position(p.Key, names.GetValueOrDefault(p.Key) ?? p.Key.ToString(), p.Value)).ToArray();
        var projected = cost.HasValue && positions.Values.All(v => v >= 0)
            ? ids.Select(id => new Position(id, names.GetValueOrDefault(id) ?? id.ToString(),
                positions.GetValueOrDefault(id) + (id == propertyId ? cost.Value : 0))).ToArray() : null;
        decimal total = positions.Values.Sum();
        decimal? concentration = total > 0 && positions.Values.All(v => v >= 0) ? positions.GetValueOrDefault(propertyId) / total * 100 : null;
        decimal? after = cost.HasValue && total + cost.Value > 0 && projected is not null
            ? (positions.GetValueOrDefault(propertyId) + cost.Value) / (total + cost.Value) * 100 : null;
        return Ok(new { demo, balance, availableShares = available, canApply,
            purchasableShares = canApply ? available : 0, hypotheticalOnly = !canApply, cost,
            additionalFunds = cost.HasValue ? Math.Max(0, cost.Value - balance) : (decimal?)null,
            remainingBalance = balance - cost, current, projected, concentration, projectedConcentration = after,
            forecast, rateSource = approval?.Source, ratesAsOf = approval?.AsOf });
    }
}
