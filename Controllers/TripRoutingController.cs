using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ProMapCargo.Api.Infrastructure;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

[ApiController]
[Authorize(Policy = "AppOrMobile")]
[Route("api/trips/{tripId}/route")]
[EnableRateLimiting(RateLimits.Routing)]
public sealed class TripRoutingController(ITripRouteService tripRoutes) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<RouteResponse>> Calculate(Guid tripId, [FromBody] RouteRequest request, CancellationToken ct) =>
        Ok(await tripRoutes.CalculateAsync(tripId, request, ct));
}
