using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Controllers;

/// <summary>EES / Schengen 90-180 day count: the driver's own status and the fleet overview.</summary>
[ApiController]
[Authorize(Policy = "AppOrMobile")]
[Route("api/ees")]
public sealed class EesController(IEesService ees) : ControllerBase
{
    [HttpGet("me")]
    public async Task<ActionResult<EesDriverReport>> Me(CancellationToken ct) =>
        await ees.ForCurrentDriverAsync(ct) is { } report ? report : NotFound(new { message = "Nalog nije povezan sa profilom vozača." });

    [HttpPost("me/stays")]
    public async Task<ActionResult<EesManualStay>> AddMyStay([FromBody] EesStayInput input, CancellationToken ct)
    {
        if (await ees.ForCurrentDriverAsync(ct) is not { } report)
        {
            return NotFound(new { message = "Nalog nije povezan sa profilom vozača." });
        }

        return await SaveStay(report.DriverId, input, ct);
    }

    [HttpGet("drivers")]
    public Task<IReadOnlyList<EesDriverSummary>> Drivers(CancellationToken ct) => ees.CompanyOverviewAsync(ct);

    [HttpGet("drivers/{driverId:guid}")]
    public async Task<ActionResult<EesDriverReport>> Driver(Guid driverId, CancellationToken ct)
    {
        try
        {
            return await ees.ForDriverAsync(driverId, ct) is { } report ? report : NotFound();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost("drivers/{driverId:guid}/stays")]
    public Task<ActionResult<EesManualStay>> AddStay(Guid driverId, [FromBody] EesStayInput input, CancellationToken ct) =>
        SaveStay(driverId, input, ct);

    [HttpDelete("stays/{stayId:guid}")]
    public async Task<IActionResult> DeleteStay(Guid stayId, CancellationToken ct) =>
        await ees.DeleteManualStayAsync(stayId, ct) ? NoContent() : NotFound();

    private async Task<ActionResult<EesManualStay>> SaveStay(Guid driverId, EesStayInput input, CancellationToken ct)
    {
        try
        {
            return await ees.AddManualStayAsync(driverId, input, ct);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }
}
