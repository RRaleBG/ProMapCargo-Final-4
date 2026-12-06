using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ProMapCargo.Api.Infrastructure;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

/// <summary>
/// Errors reported by the mobile app (crashes, failed actions, report button).
/// Kept in the audit log (Action "Mobile.Error"), so no new table is needed; the admin
/// page /mobile-errors lists them. Open to phones that are not signed in yet (an error
/// before sign-in matters too); those are stored without a company.
/// </summary>
[ApiController]
[AllowAnonymous]
[EnableRateLimiting(RateLimits.MobileErrors)]
[Route("api/mobile/errors")]
public sealed class MobileErrorsController(IMobileErrorService errors) : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(512 * 1024)]
    public async Task<IActionResult> Post([FromBody] List<MobileErrorReport> reports, CancellationToken ct) =>
        Ok(new { received = await errors.RecordAsync(reports, HttpContext.Connection.RemoteIpAddress?.ToString(), ct) });
}
