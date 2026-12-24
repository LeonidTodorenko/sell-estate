using Microsoft.EntityFrameworkCore;
using RealEstateInvestment.Data;
using RealEstateInvestment.Enums;
using System.Data;
using System.Text.Json;

namespace RealEstateInvestment.Helpers;

internal static class InvestmentReserveTotals
{
    internal sealed record Result(decimal Amount, bool Complete);
    internal sealed record Assets(decimal Wallet, decimal Investments, decimal Listed, Result Reserve)
    {
        public decimal Total => Math.Round(Wallet + Investments + Listed + Reserve.Amount, 2, MidpointRounding.ToEven);
    }

    public static async Task<Assets?> ReadAssetsAsync(AppDbContext db, Guid owner, bool demo, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction != null) return await ReadCoreAsync(db, owner, demo, ct);
        await using var snapshot = await db.Database.BeginTransactionAsync(
            db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite" ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead, ct);
        var result = await ReadCoreAsync(db, owner, demo, ct);
        await snapshot.CommitAsync(ct);
        return result;
    }

    public static async Task<decimal> RequireAsync(AppDbContext db, Guid owner, bool demo = false)
    {
        var assets = await ReadAssetsAsync(db, owner, demo);
        if (assets is null || !assets.Reserve.Complete)
            throw new IncompleteAssetsException();
        return assets.Total;
    }

    private static async Task<Assets?> ReadCoreAsync(AppDbContext db, Guid owner, bool demo, CancellationToken ct)
    {
        var wallet = demo
            ? await db.DemoUsers.Where(x => x.Id == owner).Select(x => (decimal?)x.WalletBalance).SingleOrDefaultAsync(ct)
            : await db.Users.Where(x => x.Id == owner).Select(x => (decimal?)x.WalletBalance).SingleOrDefaultAsync(ct);
        if (wallet is null) return null;
        var (investments, offers) = await ReadPropertyAssetsAsync(db, owner, demo, ct);
        var reserve = await ReadAsync(db, owner, demo, ct);
        if (investments.Any(x => x.TotalShares <= 0 || x.Price < 0) || offers.Any(x => x.TotalShares <= 0 || x.Price < 0 || x.Shares < 0))
            reserve = reserve with { Complete = false };
        return new(wallet.Value, investments.Sum(x => x.Value),
            offers.Sum(x => x.Value), reserve);
    }

    internal sealed record PropertyAssetRow(Guid PropertyId, string Title, int Shares, decimal Price, int TotalShares)
    {
        public decimal Value => TotalShares > 0 ? Price / TotalShares * Shares : 0;
    }

    internal static async Task<(List<PropertyAssetRow> Investments, List<PropertyAssetRow> Offers)> ReadPropertyAssetsAsync(
        AppDbContext db, Guid owner, bool demo, CancellationToken ct)
    {
        var investments = demo
            ? await db.DemoInvestments.Where(x => x.DemoUserId == owner && x.Shares > 0)
                .Select(x => new PropertyAssetRow(x.PropertyId, x.Property.Title, x.Shares, x.Property.Price, x.Property.TotalShares)).ToListAsync(ct)
            : await db.Investments.Where(x => x.UserId == owner && x.Shares > 0)
                .Select(x => new PropertyAssetRow(x.PropertyId, x.Property.Title, x.Shares, x.Property.Price, x.Property.TotalShares)).ToListAsync(ct);
        var offers = demo
            ? await db.DemoShareOffers.Where(x => x.DemoSellerId == owner && x.IsActive)
                .Select(x => new PropertyAssetRow(x.PropertyId, x.Property.Title, x.SharesForSale, x.Property.Price, x.Property.TotalShares)).ToListAsync(ct)
            : await db.ShareOffers.Where(x => x.SellerId == owner && x.IsActive)
                .Select(x => new PropertyAssetRow(x.PropertyId, x.Property.Title, x.SharesForSale, x.Property.Price, x.Property.TotalShares)).ToListAsync(ct);
        return (investments, offers);
    }

    public static async Task<Result> ReadAsync(AppDbContext db, Guid owner, bool demo, CancellationToken ct = default)
    {
        if (demo)
        {
            // Demo has its own simulated wallet and application journal.
            var rows = await db.DemoInvestmentApplications.AsNoTracking()
                .Where(a => a.DemoUserId == owner && (a.Status == "pending" || a.Status == "carried"))
                .ToListAsync(ct);
            var transactions = await db.DemoUserTransactions.AsNoTracking().Where(t => t.DemoUserId == owner &&
                t.Type == TransactionType.Investment).ToListAsync(ct);
            var logs = await db.DemoActionLogs.AsNoTracking().Where(l => l.DemoUserId == owner &&
                l.Action == "ApplicateForInvestment").Select(l => l.Details).ToListAsync(ct);
            var proofs = new Dictionary<Guid, HashSet<Guid?>>();
            foreach (var log in logs)
            {
                try
                {
                    using var json = JsonDocument.Parse(log);
                    var j = json.RootElement;
                    if (j.GetProperty("affectedUser").GetGuid() != owner) continue;
                    var id = j.GetProperty("transactionId").GetGuid();
                    Guid? source = j.TryGetProperty("sourceId", out var sourceId) && sourceId.ValueKind == JsonValueKind.String
                        ? sourceId.GetGuid() : null;
                    if (!proofs.TryGetValue(id, out var sources)) proofs[id] = sources = new();
                    sources.Add(source);
                }
                catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { }
            }
            var allApplications = await db.DemoInvestmentApplications.AsNoTracking().Where(a => a.DemoUserId == owner).ToListAsync(ct);
            decimal sum = 0;
            bool demoComplete = true;
            foreach (var row in rows)
            {
                var matches = transactions.Where(t => proofs.TryGetValue(t.Id, out var sources) && sources.Count == 1 &&
                    (sources.Contains(row.Id) || (sources.Contains(null) &&
                     allApplications.Count(a => a.PropertyId == row.PropertyId && a.RequestedAmount == row.RequestedAmount &&
                         a.RequestedShares == row.RequestedShares) == 1)) &&
                    t.PropertyId == row.PropertyId && t.Amount == row.RequestedAmount && t.Shares == row.RequestedShares).ToArray();
                if (row.RequestedAmount > 0 && row.RequestedShares > 0 && row.ApprovedAmount == null &&
                    row.ApprovedShares == null && matches.Length == 1) sum += row.RequestedAmount;
                else demoComplete = false;
            }
            return new(sum, demoComplete);
        }
        var applications = await db.InvestmentApplications.AsNoTracking()
            .Where(a => a.UserId == owner && (a.Status == "pending" || a.Status == "carried")).ToListAsync(ct);
        decimal amount = 0;
        bool complete = true;
        foreach (var application in applications)
        {
            ct.ThrowIfCancellationRequested();
            if (await InvestmentReservationProof.Proven(db, application)) amount += application.RequestedAmount;
            else complete = false;
        }
        return new(amount, complete);
    }
}

internal sealed class IncompleteAssetsException() : InvalidOperationException("Total assets require reconciliation of unverified investment reserves.");
