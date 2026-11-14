using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Controllers;

/// <summary>Driver profiles: list, details, new and changed driver, accounts without a profile.</summary>
[ApiController]
[Route("api/business")]
public sealed class DriversController(IDriverService drivers) : BusinessControllerBase
{
    [HttpGet("drivers")]
    public async Task<ActionResult<List<Driver>>> Drivers(CancellationToken ct)
    {
        try
        {
            return Ok(await drivers.DriversAsync(ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Ok(new List<Driver>()); // Return empty list instead of no content
        }
    }

    [HttpGet("drivers/{driverId:guid}/details")]
    public async Task<ActionResult<DriverDetails>> DriverDetails(Guid driverId, CancellationToken ct)
    {
        try
        {
            return await drivers.DriverDetailsAsync(driverId, ct) is { } details ? Ok(details) : NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpPost("drivers")]
    public Task<ActionResult> CreateDriver([FromBody] DriverInput input, CancellationToken ct)
        => Run(async () => Ok(await drivers.CreateDriverAsync(input, ct)));

    [HttpPut("drivers/{driverId:guid}")]
    public Task<ActionResult> UpdateDriver(Guid driverId, [FromBody] DriverInput input, CancellationToken ct)
        => Run(async () => Ok(await drivers.UpdateDriverAsync(driverId, input, ct)));

    // Driver-role accounts without a driver profile ("Novi vozač" builds the profile from one).
    [HttpGet("drivers/accounts")]
    public Task<ActionResult> DriverAccounts(CancellationToken ct)
        => Run(async () => Ok(await drivers.DriverAccountsWithoutProfileAsync(ct)));
}
