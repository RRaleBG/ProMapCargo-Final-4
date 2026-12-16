using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

/// <summary>
/// /finance: a driver's balance, the budget of the active trip, fuel card and the cost
/// ledger; "Novi trošak" saves a cost with its receipt; dispatch approves or rejects it.
/// </summary>
[ApiController]
[Authorize(Policy = "AppOrMobile")]
[Route("api/finance")]
public sealed class FinanceController(IFinanceService finance, FinanceQueries queries) : ControllerBase
{
    [HttpGet("overview")]
    public async Task<ActionResult<object>> Overview([FromQuery] Guid? driverId, [FromQuery] string mode = "driver", CancellationToken ct = default)
    {
        var data = await queries.OverviewAsync(driverId, mode, ct);
        return data is null ? Unauthorized() : Ok(data);
    }

    [HttpPost("costs")]
    [RequestSizeLimit(FileStorageService.MaxBytes + 1024 * 1024)]
    public async Task<ActionResult<object>> AddCost([FromForm] CostForm form, CancellationToken ct) =>
        Ok(await finance.AddCostAsync(form, ct));

    /// <summary>Corrects a recorded cost (driver: own pending; dispatch: any); back to review.</summary>
    [HttpPost("costs/{id:guid}")]
    [RequestSizeLimit(FileStorageService.MaxBytes + 1024 * 1024)]
    public async Task<ActionResult<object>> UpdateCost(Guid id, [FromForm] CostForm form, CancellationToken ct) =>
        Ok(await finance.UpdateCostAsync(id, form, ct));

    [HttpPost("costs/{id:guid}/status")]
    [Authorize(Roles = "Administrator,Dispatcher,Accountant")]
    public async Task<IActionResult> SetStatus(Guid id, [FromBody] CostStatusRequest request, CancellationToken ct) =>
        Ok(await finance.SetStatusAsync(id, request, ct));

}
