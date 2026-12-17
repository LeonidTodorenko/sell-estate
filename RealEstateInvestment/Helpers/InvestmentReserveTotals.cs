using Microsoft.EntityFrameworkCore;
using RealEstateInvestment.Data;

namespace RealEstateInvestment.Helpers;

internal static class InvestmentReserveTotals
{
    internal sealed record Result(decimal Amount, bool Complete);
    internal sealed record Assets(decimal Wallet, decimal Investments, decimal Listed, Result Reserve)
    {
        public decimal Total => Wallet + Investments + Listed + Reserve.Amount;
    }

    public static async Task<Assets?> ReadAssetsAsync(AppDbContext db, Guid owner, bool demo, CancellationToken ct = default)
    {
        var wallet = demo
            ? await db.DemoUsers.Where(x => x.Id == owner).Select(x => (decimal?)x.WalletBalance).SingleOrDefaultAsync(ct)
            : await db.Users.Where(x => x.Id == owner).Select(x => (decimal?)x.WalletBalance).SingleOrDefaultAsync(ct);
        if (wallet is null) return null;
        var investments = demo
            ? await db.DemoInvestments.Where(x => x.DemoUserId == owner && x.Shares > 0)
                .Select(x => new { x.Shares, x.Property.Price, x.Property.TotalShares }).ToListAsync(ct)
            : await db.Investments.Where(x => x.UserId == owner && x.Shares > 0)
                .Select(x => new { x.Shares, x.Property.Price, x.Property.TotalShares }).ToListAsync(ct);
        var offers = demo
            ? await db.DemoShareOffers.Where(x => x.DemoSellerId == owner && x.IsActive)
                .Select(x => new { x.SharesForSale, x.Property.Price, x.Property.TotalShares }).ToListAsync(ct)
            : await db.ShareOffers.Where(x => x.SellerId == owner && x.IsActive)
                .Select(x => new { x.SharesForSale, x.Property.Price, x.Property.TotalShares }).ToListAsync(ct);
        var reserve = await ReadAsync(db, owner, demo, ct);
        return new(wallet.Value, investments.Sum(x => x.TotalShares > 0 ? x.Price / x.TotalShares * x.Shares : 0),
            offers.Sum(x => x.TotalShares > 0 ? x.Price / x.TotalShares * x.SharesForSale : 0), reserve);
    }

    public static async Task<Result> ReadAsync(AppDbContext db, Guid owner, bool demo, CancellationToken ct = default)
    {
        if (demo)
        {
            // Demo has its own simulated wallet and application journal.
            var rows = await db.DemoInvestmentApplications.AsNoTracking()
                .Where(a => a.DemoUserId == owner && (a.Status == "pending" || a.Status == "carried"))
                .Select(a => new { a.RequestedAmount, a.RequestedShares, a.ApprovedAmount, a.ApprovedShares }).ToListAsync(ct);
            var valid = rows.Where(a => a.RequestedAmount > 0 && a.RequestedShares > 0 &&
                a.ApprovedAmount == null && a.ApprovedShares == null).ToArray();
            return new(valid.Sum(a => a.RequestedAmount), valid.Length == rows.Count);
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
