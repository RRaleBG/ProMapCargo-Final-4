using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

[ApiController]
[Microsoft.AspNetCore.Authorization.Authorize]
[Route("api/alerts")]
public sealed class AlertsController(IAlertService alerts, AlertQueries queries) : ControllerBase
{
    // Alert center (/alerts): alerts with the vehicle, driver and trip they concern.
    [RequirePermission("alerts.manage", "dispatch.manage", "compliance.manage", "finance.manage")]
    [HttpGet("feed")]
    public async Task<IActionResult> Feed(CancellationToken ct)
    {
        var data = await queries.FeedAsync(ct);
        return data is null ? Unauthorized() : Ok(data);
    }

    [RequirePermission("alerts.manage", "dispatch.manage", "compliance.manage")]
    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> SetStatus(Guid id, [FromBody] AlertStatusRequest request, CancellationToken ct) =>
        Ok(await alerts.SetStatusAsync(id, request, ct));

    [RequirePermission("alerts.manage", "dispatch.manage", "compliance.manage")]
    [HttpPost("{id:guid}/resolve")]
    public async Task<IActionResult> Resolve(Guid id, CancellationToken ct) =>
        Ok(await alerts.ResolveAsync(id, ct));

    [RequirePermission("alerts.manage", "dispatch.manage", "compliance.manage", "finance.manage")]
    [HttpGet("count")]
    [HttpHead("count")]
    public async Task<ActionResult<object>> Count(CancellationToken ct) =>
        Ok(await alerts.CountAsync(ct));

    [RequirePermission("alerts.manage", "dispatch.manage", "compliance.manage", "finance.manage")]
    [HttpGet]
    public async Task<ActionResult<object>> List([FromQuery] bool summary = false, CancellationToken ct = default) =>
        Ok(await alerts.ListAsync(summary, ct));

}
