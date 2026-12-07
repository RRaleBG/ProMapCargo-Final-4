using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Api.Controllers;

/// <summary>Trip calculation before accepting an order (W6): costs, suggested price, profit.</summary>
[ApiController]
[Route("api/business")]
public sealed class TripCalculationController(TripCalculationService calculations) : BusinessControllerBase
{
    [HttpPost("trip-calculation")]
    public Task<ActionResult> Calculate([FromBody] TripCalculationRequest request, CancellationToken ct)
        => Run(async () => Ok(await calculations.CalculateAsync(request, ct)));
}
