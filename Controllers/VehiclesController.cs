using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Controllers;

/// <summary>Vehicles: list, details, new and changed vehicle, driver and trailer assignment.</summary>
[ApiController]
[Route("api/business")]
public sealed class VehiclesController(IVehicleService vehicles) : BusinessControllerBase
{
    [HttpGet("vehicles")]
    public async Task<ActionResult<List<Vehicle>>> Vehicles(CancellationToken ct)
    {
        try
        {
            return Ok(await vehicles.VehiclesAsync(ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Ok(new List<Vehicle>()); // Return empty list instead of no content
        }
    }

    [HttpGet("vehicles/{vehicleId:guid}/details")]
    public async Task<ActionResult<VehicleDetails>> VehicleDetails(Guid vehicleId, CancellationToken ct)
    {
        try
        {
            return await vehicles.VehicleDetailsAsync(vehicleId, ct) is { } details ? Ok(details) : NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpPost("vehicles")]
    public Task<ActionResult> CreateVehicle([FromBody] VehicleInput input, CancellationToken ct)
        => Run(async () => Ok(await vehicles.CreateVehicleAsync(input, ct)));

    [HttpPut("vehicles/{vehicleId:guid}")]
    public Task<ActionResult> UpdateVehicle(Guid vehicleId, [FromBody] VehicleInput input, CancellationToken ct)
        => Run(async () => Ok(await vehicles.UpdateVehicleAsync(vehicleId, input, ct)));

    // The only place where a driver and a trailer are put on a vehicle.
    [HttpPut("vehicles/{vehicleId:guid}/assignment")]
    public Task<ActionResult> AssignVehicle(Guid vehicleId, [FromBody] VehicleAssignmentInput input, CancellationToken ct)
        => Run(async () => Ok(await vehicles.AssignVehicleAsync(vehicleId, input, ct)));
}
