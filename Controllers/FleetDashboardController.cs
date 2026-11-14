using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Controllers;

/// <summary>Counters of the fleet home page.</summary>
[ApiController]
[Route("api/business")]
public sealed class FleetDashboardController(IFleetDashboardService dashboard) : BusinessControllerBase
{
    [HttpGet("dashboard")]
    public async Task<ActionResult<object>> Dashboard(CancellationToken ct)
    {
        try
        {
            return Ok(await dashboard.DashboardAsync(ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Ok(new { }); // Return empty object instead of no content
        }
    }
}
