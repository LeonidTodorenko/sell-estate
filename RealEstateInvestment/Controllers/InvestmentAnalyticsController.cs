using System.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealEstateInvestment.Data;
using RealEstateInvestment.Helpers;

namespace RealEstateInvestment.Controllers;

[ApiController]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/analytics")]
public sealed class InvestmentAnalyticsController(AppDbContext db) : ControllerBase
{
    private sealed record Position(Guid PropertyId, string Title, long? Shares, long? ListedShares,
        decimal? Value, decimal? ListedValue);
    private sealed record Offer(Guid PropertyId, int Shares, decimal Price);
    private sealed record Trade(Guid PropertyId, int Shares, decimal Price, DateTime Timestamp);
    private sealed record Period(int Trades, long? Shares, decimal? Volume);

    [HttpGet("portfolio")]
    public async Task<IActionResult> Portfolio(CancellationToken ct)
    {
        if (await FinancialActor.ValidateAsync(User, db, ct) is { } denied) return denied;
        var demo = User.IsDemo();
        await using var snapshot = await SnapshotAsync(ct);
        var (investments, offers) = await InvestmentReserveTotals.ReadPropertyAssetsAsync(db, User.GetUserId(), demo, ct);
        var positions = investments.Concat(offers.Where(row => row.Shares != 0)).GroupBy(row => row.PropertyId).Select(group =>
        {
            var listed = offers.Where(row => row.PropertyId == group.Key).ToArray();
            return new Position(group.Key, group.First().Title, Shares(group), Shares(listed), Value(group), Value(listed));
        }).OrderBy(row => row.Title, StringComparer.Ordinal).ThenBy(row => row.PropertyId).ToArray();
        decimal? total = positions.All(row => row.Value.HasValue) ? positions.Sum(row => row.Value) : null;
        decimal? listedValue = positions.All(row => row.ListedValue.HasValue) ? positions.Sum(row => row.ListedValue) : null;
        var largest = total > 0 ? positions.OrderByDescending(row => row.Value).FirstOrDefault() : null;
        await snapshot.CommitAsync(ct);
        return Ok(new { demo, propertyCount = positions.Length, total, listedValue, positions, largest,
            largestPercent = largest?.Value / total * 100 });

        static long? Shares(IEnumerable<InvestmentReserveTotals.PropertyAssetRow> rows) =>
            rows.Any(row => row.Shares < 0) ? null : rows.Sum(row => (long)row.Shares);
        static decimal? Value(IEnumerable<InvestmentReserveTotals.PropertyAssetRow> rows) =>
            rows.Any(row => row.Shares < 0 || row.Shares > 0 && (row.TotalShares <= 0 || row.Price <= 0))
                ? null : rows.Sum(row => row.Value);
    }

    [HttpGet("marketplace")]
    public async Task<IActionResult> Marketplace(CancellationToken ct)
    {
        if (await FinancialActor.ValidateAsync(User, db, ct) is { } denied) return denied;
        var demo = User.IsDemo();
        var now = DateTime.UtcNow;
        var start = now.AddDays(-90);
        await using var snapshot = await SnapshotAsync(ct);
        var catalog = await db.Properties.ExcludeTechnicalFixtures().AsNoTracking()
            .Select(p => new { p.Id, p.Title, p.Status }).ToListAsync(ct);
        var offers = demo
            ? await db.DemoShareOffers.AsNoTracking().Where(o => o.IsActive && o.ExpirationDate > now)
                .Select(o => new Offer(o.PropertyId, o.SharesForSale, o.StartPricePerShare)).ToListAsync(ct)
            : await db.ShareOffers.AsNoTracking().Where(o => o.IsActive && o.ExpirationDate > now)
                .Select(o => new Offer(o.PropertyId, o.SharesForSale, o.StartPricePerShare)).ToListAsync(ct);
        var trades = demo
            ? await db.DemoShareTransactions.AsNoTracking().Where(t => t.Timestamp >= start && t.Timestamp <= now)
                .Select(t => new Trade(t.PropertyId, t.Shares, t.PricePerShare, t.Timestamp)).ToListAsync(ct)
            : await db.ShareTransactions.AsNoTracking().Where(t => t.Timestamp >= start && t.Timestamp <= now)
                .Select(t => new Trade(t.PropertyId, t.Shares, t.PricePerShare, t.Timestamp)).ToListAsync(ct);
        var offersByProperty = offers.ToLookup(o => o.PropertyId);
        var tradesByProperty = trades.ToLookup(t => t.PropertyId);
        var items = catalog.Where(p => p.Status != "declined" || offersByProperty.Contains(p.Id) || tradesByProperty.Contains(p.Id))
            .OrderBy(p => p.Title, StringComparer.Ordinal).ThenBy(p => p.Id).Select(p =>
            {
                var active = offersByProperty[p.Id].ToArray();
                var sold = tradesByProperty[p.Id].ToArray();
                bool pricesComplete = active.Length > 0 && active.All(o => o.Shares > 0 && o.Price > 0);
                var history = sold.GroupBy(t => t.Timestamp.Date).OrderBy(g => g.Key).Select(g =>
                {
                    var totals = Summarize(g);
                    return new { date = g.Key.ToString("yyyy-MM-dd"), price = totals.Shares > 0 ? totals.Volume / totals.Shares : null };
                }).ToArray();
                return new
                {
                    propertyId = p.Id, title = p.Title, activeListings = active.Length,
                    listedShares = active.All(o => o.Shares > 0) ? active.Sum(o => (long?)o.Shares) ?? 0 : (long?)null,
                    minOfferPrice = pricesComplete ? active.Min(o => o.Price) : (decimal?)null,
                    maxOfferPrice = pricesComplete ? active.Max(o => o.Price) : (decimal?)null,
                    averageOfferPrice = pricesComplete ? active.Sum(o => o.Price * o.Shares) / active.Sum(o => (long)o.Shares) : (decimal?)null,
                    last30 = Summarize(sold.Where(t => t.Timestamp >= now.AddDays(-30))),
                    last90 = Summarize(sold), history
                };
            }).ToArray();
        await snapshot.CommitAsync(ct);
        return Ok(new { demo, asOf = now, items, activeListings = items.Sum(p => p.activeListings),
            listedShares = items.All(p => p.listedShares.HasValue) ? items.Sum(p => p.listedShares) : null });

        static Period Summarize(IEnumerable<Trade> source)
        {
            var rows = source.ToArray();
            long? shares = rows.All(t => t.Shares > 0) ? rows.Sum(t => (long)t.Shares) : null;
            return new(rows.Length, shares, shares.HasValue && rows.All(t => t.Price > 0)
                ? rows.Sum(t => t.Price * t.Shares) : null);
        }
    }

    private Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> SnapshotAsync(CancellationToken ct) =>
        db.Database.BeginTransactionAsync(db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite"
            ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead, ct);
}
