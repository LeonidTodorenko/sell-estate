using System.Globalization;
using Microsoft.EntityFrameworkCore;
using RealEstateInvestment.Data;
using RealEstateInvestment.Helpers;
using RealEstateInvestment.Models;
using RealEstateInvestment.Services.Assistant;

namespace RealEstateInvestment.Services.Forecast;

internal static class ForecastDefaults
{
    internal static async Task<(ForecastRateApproval? Approval, string? Scope)> ReadRatesAsync(
        AppDbContext db, Guid propertyId, DateOnly today, CancellationToken ct)
    {
        var local = await ForecastRateJournal.ReadAsync(db, propertyId, ct);
        if (ForecastRateJournal.IsCurrent(local, today)) return (local, "property");
        var global = await ForecastRateJournal.ReadAsync(db, null, ct);
        return ForecastRateJournal.IsCurrent(global, today) ? (global, "global") : (null, null);
    }

    internal static async Task<ForecastResponse> CalculateAsync(AppDbContext db, IConfiguration config,
        Property property, ForecastRequest request, DateOnly asOf, Guid owner, bool demo,
        bool assumePeriodStart, bool includeRent, CancellationToken ct)
    {
        var ownedShares = demo
            ? await db.DemoInvestments.Where(i => i.DemoUserId == owner && i.PropertyId == property.Id && i.Shares > 0)
                .SumAsync(i => (long)i.Shares, ct)
              + await db.DemoShareOffers.Where(o => o.DemoSellerId == owner && o.PropertyId == property.Id && o.IsActive && o.SharesForSale > 0)
                .SumAsync(o => (long)o.SharesForSale, ct)
            : await db.Investments.Where(i => i.UserId == owner && i.PropertyId == property.Id && i.Shares > 0)
                .SumAsync(i => (long)i.Shares, ct)
              + await db.ShareOffers.Where(o => o.SellerId == owner && o.PropertyId == property.Id && o.IsActive && o.SharesForSale > 0)
                .SumAsync(o => (long)o.SharesForSale, ct);
        if (!includeRent || property.MonthlyRentalIncome <= 0 && request.Rent is null)
            return InvestmentForecast.Calculate(property, request, asOf) with { OwnedShares = ownedShares };

        var rent = request.Rent;
        var start = rent?.StartDate;
        var startSource = start.HasValue ? "manual" : null;
        if (!start.HasValue && DateOnly.TryParseExact(
                config[$"Forecast:ConfirmedRentalStarts:{property.Id:D}"], "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var confirmed))
        {
            start = confirmed;
            startSource = "confirmed";
        }
        if (!start.HasValue && assumePeriodStart)
        {
            start = asOf;
            startSource = "forecast-period-start";
        }

        decimal? currentFee = null;
        if (demo || Guid.TryParse(config["SuperUser:Id"], out var company) && company == owner)
            currentFee = 0m;
        else if (await InvestmentReserveTotals.ReadAssetsAsync(db, owner, false, ct) is { Reserve.Complete: true } assets)
        {
            var (standard, referred) = UserFeeHelper.GetUserFeePercents(UserFeeHelper.GetStatus(assets.Total));
            var hasReferral = await db.Referrals.AnyAsync(r => r.RefereeUserId == owner, ct);
            currentFee = (hasReferral ? referred : standard) * 100m;
        }

        return InvestmentForecast.Calculate(property, request with
        {
            Rent = new(start, rent?.FeePercent ?? currentFee, rent?.MonthlyPropertyExpenses)
        }, asOf) with
        {
            OwnedShares = ownedShares,
            RentalStartSource = startSource,
            CurrentRentalFeePercent = currentFee,
            RentalFeeSource = rent?.FeePercent.HasValue == true ? "manual" :
                currentFee.HasValue ? demo ? "demo" : "current" : null
        };
    }
}
