using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using RealEstateInvestment.Data;
using RealEstateInvestment.Enums;
using RealEstateInvestment.Models;

namespace RealEstateInvestment.Helpers;

internal static class DemoWalletHistory
{
    internal sealed record Entry(TransactionType Type, decimal Amount, DateTime Timestamp);
    internal sealed record History(List<Entry> Entries, bool Complete);

    // Read-only projection. Legacy sale notes contain a fee, but no reliable offer identifier.
    public static async Task<History> ReadAsync(AppDbContext db, Guid owner, CancellationToken ct = default)
    {
        var rows = await db.DemoUserTransactions.AsNoTracking().Where(t => t.DemoUserId == owner)
            .OrderBy(t => t.Timestamp).ThenBy(t => t.Id).ToListAsync(ct);
        var entries = rows.Select(t => new Entry(t.Type, t.Amount, t.Timestamp)).ToList();
        bool complete = rows.All(t => WalletTransactionDirection.Delta(t.Type, t.Amount).HasValue);
        foreach (var sale in rows.Where(t => t.Type == TransactionType.ShareMarketSell &&
                     (t.Notes?.Contains("fee=", StringComparison.OrdinalIgnoreCase) ?? false)))
        {
            var match = Regex.Match(sale.Notes!, @"(?:^|[; ])fee=(\d+(?:[.,]\d{2})?)(?=$|[; ])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success || !decimal.TryParse(match.Groups[1].Value.Replace(',', '.'),
                    NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var fee) || fee > sale.Amount)
            { complete = false; continue; }
            if (fee == 0) continue;
            var offer = Regex.Match(sale.Notes!, @"(?:^|[; ])offer=([0-9a-fA-F-]{36})(?=$|[; ])", RegexOptions.IgnoreCase);
            var feeRows = rows.Where(t => t.Type == TransactionType.ShareMarketFee && t.PropertyId == sale.PropertyId).ToArray();
            if (offer.Success)
            {
                if (feeRows.Count(t => t.Amount == fee && (t.Notes?.Contains("offer=" + offer.Groups[1].Value, StringComparison.OrdinalIgnoreCase) ?? false)) == 1)
                    continue;
                complete = false; continue;
            }
            // A legacy fee on the same property could already represent this deduction.
            if (feeRows.Length > 0) { complete = false; continue; }
            entries.Add(new(TransactionType.ShareMarketFee, fee, sale.Timestamp));
        }
        // Cancellation logs identify the offer and fee. Recover only a unique, unambiguous charge.
        var cancellations = await db.DemoActionLogs.AsNoTracking().Where(l => l.DemoUserId == owner && l.Action == "CancelOffer")
            .Select(l => new { l.Details, l.Timestamp }).ToListAsync(ct);
        var parsed = new List<(Guid Offer, decimal Fee, DateTime Timestamp)>();
        foreach (var log in cancellations)
        {
            var feeMatch = Regex.Match(log.Details ?? "", @"(?:^|[; ])Fee=(\d+(?:[.,]\d{2})?)(?=$|[; ])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var offer = Regex.Match(log.Details ?? "", @"(?:^|[; ])Offer=([0-9a-fA-F-]{36})(?=$|[; ])", RegexOptions.IgnoreCase);
            if (!feeMatch.Success || !offer.Success || !Guid.TryParse(offer.Groups[1].Value, out var id) ||
                !decimal.TryParse(feeMatch.Groups[1].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out var fee)) { complete = false; continue; }
            parsed.Add((id, fee, log.Timestamp));
        }
        foreach (var log in parsed)
        {
            if (log.Fee == 0) continue;
            if (parsed.Count(x => x.Offer == log.Offer) != 1) { complete = false; continue; }
            var fees = rows.Where(t => t.Type == TransactionType.CancelListingFee).ToArray();
            var linked = fees.Where(t => t.Notes?.Contains("offer=" + log.Offer, StringComparison.OrdinalIgnoreCase) == true).ToArray();
            if (linked.Length == 1 && linked[0].Amount == log.Fee) continue;
            if (linked.Length > 0 || fees.Any(t => !(t.Notes?.Contains("offer=", StringComparison.OrdinalIgnoreCase) ?? false)))
            { complete = false; continue; }
            entries.Add(new(TransactionType.CancelListingFee, log.Fee, log.Timestamp));
        }
        return new(entries.OrderBy(t => t.Timestamp).ToList(), complete);
    }
}
