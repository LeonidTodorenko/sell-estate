using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RealEstateInvestment.Data;
using RealEstateInvestment.Enums;
using RealEstateInvestment.Helpers;

namespace RealEstateInvestment.Controllers;

[ApiController]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/personal-cash-flow")]
public sealed class PersonalCashFlowController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Read(CancellationToken ct)
    {
        if (await FinancialActor.ValidateAsync(User, db, ct) is { } denied) return denied;
        var owner = User.GetUserId();
        var now = DateTime.UtcNow;
        var from = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-11);
        var entries = User.IsDemo()
            ? await db.DemoUserTransactions.AsNoTracking().Where(t => t.DemoUserId == owner && t.Timestamp >= from && t.Timestamp <= now)
                .Select(t => new { t.Type, t.Amount }).ToListAsync(ct)
            : await db.UserTransactions.AsNoTracking().Where(t => t.UserId == owner && t.Timestamp >= from && t.Timestamp <= now)
                .Select(t => new { t.Type, t.Amount }).ToListAsync(ct);
        // Use the same signed transaction categories as assets-summary history.
        var inflows = new[] { TransactionType.Deposit, TransactionType.ShareMarketSell, TransactionType.RentIncome, TransactionType.WithdrawalRefund };
        var outflows = new[] { TransactionType.Investment, TransactionType.Withdrawal, TransactionType.Buyback, TransactionType.ShareMarketBuy };
        var groups = entries.Where(t => t.Amount >= 0).GroupBy(t => t.Type)
            .ToDictionary(g => g.Key, g => g.Sum(t => t.Amount));
        return Ok(new { demo = User.IsDemo(), currency = "USD", from, through = now,
            inflows = inflows.Where(groups.ContainsKey).Select(t => new { type = t.ToString(), amount = groups[t] }),
            outflows = outflows.Where(groups.ContainsKey).Select(t => new { type = t.ToString(), amount = groups[t] }) });
    }
}
