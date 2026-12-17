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
        var history = User.IsDemo() ? await DemoWalletHistory.ReadAsync(db, owner, ct) : null;
        var entries = history != null
            ? history.Entries.Where(t => t.Timestamp >= from && t.Timestamp <= now).Select(t => new { t.Type, t.Amount }).ToList()
            : await db.UserTransactions.AsNoTracking().Where(t => t.UserId == owner && t.Timestamp >= from && t.Timestamp <= now)
                .Select(t => new { t.Type, t.Amount }).ToListAsync(ct);
        var complete = (history?.Complete ?? true) && entries.All(t => WalletTransactionDirection.Delta(t.Type, t.Amount).HasValue);
        var groups = entries.Where(t => WalletTransactionDirection.Delta(t.Type, t.Amount).HasValue).GroupBy(t => t.Type)
            .ToDictionary(g => g.Key, g => g.Sum(t => t.Amount));
        return Ok(new { demo = User.IsDemo(), currency = "USD", from, through = now, complete,
            inflows = groups.Where(g => WalletTransactionDirection.Sign(g.Key) == 1).Select(g => new { type = g.Key.ToString(), amount = g.Value }),
            outflows = groups.Where(g => WalletTransactionDirection.Sign(g.Key) == -1).Select(g => new { type = g.Key.ToString(), amount = g.Value }) });
    }
}
