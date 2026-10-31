using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

[ApiController]
[RequirePermission("alerts.manage", "dispatch.manage", "compliance.manage")]
[Route("api/alerts")]
public sealed class AlertsController(IAlertService alerts, AlertQueries queries) : ControllerBase
{
    // Alert center (/alerts): alerts with the vehicle, driver and trip they concern.
    [HttpGet("feed")]
    public async Task<IActionResult> Feed(CancellationToken ct)
    {
        var data = await queries.FeedAsync(ct);
        return data is null ? Unauthorized() : Ok(data);
    }

    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> SetStatus(Guid id, [FromBody] AlertStatusRequest request, CancellationToken ct) =>
        Ok(await alerts.SetStatusAsync(id, request, ct));

    [HttpPost("{id:guid}/resolve")]
    public async Task<IActionResult> Resolve(Guid id, CancellationToken ct) =>
        Ok(await alerts.ResolveAsync(id, ct));

    [HttpGet("count")]
    [HttpHead("count")]
    public async Task<ActionResult<object>> Count(CancellationToken ct) =>
        Ok(await alerts.CountAsync(ct));

    [HttpGet]
    public async Task<ActionResult<object>> List([FromQuery] bool summary = false, CancellationToken ct = default) =>
        Ok(await alerts.ListAsync(false, default));

}
