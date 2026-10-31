using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

[ApiController]
[Authorize(Policy = "AppOrMobile")]
[Route("api/navigation/gps")]
public sealed class NavigationTelemetryController(IGpsTelemetryService telemetry) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Post([FromBody] GpsPositionRequest request, CancellationToken ct)
    {
        await telemetry.RecordAsync(request, ct);
        return Ok();
    }
}
