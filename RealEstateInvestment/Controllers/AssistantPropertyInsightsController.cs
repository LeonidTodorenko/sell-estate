using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using RealEstateInvestment.Data;
using RealEstateInvestment.Helpers;
using RealEstateInvestment.Services.Assistant;

namespace RealEstateInvestment.Controllers;

[ApiController]
[Route("api/assistant")]
[Authorize(AuthenticationSchemes = AssistantRegistration.JwtScheme)]
[EnableRateLimiting(AssistantRegistration.Policy)]
[RequestTimeout(AssistantRegistration.Policy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AssistantPropertyInsightsController(AppDbContext db, IConfiguration config) : ControllerBase
{
    [HttpGet("property-insights/{propertyId:guid}")]
    public async Task<IActionResult> PropertyInsights(Guid propertyId, CancellationToken ct)
    {
        if (User.FindFirst("isDemo")?.Value is not ("true" or "false")) return Forbid();
        if (User.IsInRole("admin"))
        {
            if (!await FinancialAdminAttribute.IsCurrentAdminAsync(User, db, config)) return Forbid();
        }
        else
        {
            if (!User.IsInRole("investor")) return Forbid();
            if (await FinancialActor.ValidateAsync(User, db, ct) is { } denied) return denied;
        }
        if (!await db.Properties.ExcludeTechnicalFixtures().AnyAsync(p => p.Id == propertyId && p.Status != "declined", ct)) return NotFound();
        return Ok(await ScenarioConversation.ReadAsync(db, "Show forecast",
            new AssistantLanguageSession.Conversation(), ct, config, User.GetUserId(), User.IsDemo(), propertyId));
    }
}
