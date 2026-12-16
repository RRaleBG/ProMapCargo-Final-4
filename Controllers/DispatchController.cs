using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;
using static System.Net.WebRequestMethods;

namespace ProMapCargo.Api.Controllers;

/// <summary>/dispatch (Command Center): fleet on the map, active trips, events, fleet status, borders.</summary>
[ApiController]
[Authorize(Policy = "AppOrMobile")]
[RequirePermission("dispatch.manage", "trips.manage")]
[Route("api/dispatch")]
public sealed class DispatchController(DispatchQueries queries) : ControllerBase
{
    // The whole dispatch board (counters, vehicles with tracking values, trips, alerts).
    [HttpGet("overview")]
    public async Task<ActionResult<object>> Overview(CancellationToken ct)
    {
        var data = await queries.BoardAsync(ct);
        return data is null ? Unauthorized() : Ok(data);
    }

    /// <summary>The fleet list with the latest tracking state (polled by the page every 15 s).</summary>
    [HttpGet("vehicles")]
    public async Task<ActionResult<object>> Vehicles(CancellationToken ct)
    {
        var data = await queries.VehiclesAsync(ct);
        return data is null ? Unauthorized() : Ok(data);
    }

    /// <summary>The vehicle's path of the last hours (default 12) for the map.</summary>
    [HttpGet("vehicles/{vehicleId:guid}/track")]
    public async Task<ActionResult<object>> Track(Guid vehicleId, [FromQuery] int hours = 12, CancellationToken ct = default)
    {
        var data = await queries.TrackAsync(vehicleId, hours, ct);
        return data is null ? Unauthorized() : Ok(data);
    }
}
