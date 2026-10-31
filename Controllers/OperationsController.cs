using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

[ApiController]
[RequirePermission("dispatch.manage", "trips.manage", "finance.manage")]
[Route("api/operations")]
public sealed class OperationsController(IOperationsService operations) : ControllerBase
{
    [HttpGet("waiting")]
    public Task<List<WaitingEvent>> Waiting(CancellationToken ct) => operations.WaitingAsync(ct);

    [HttpGet("borders")]
    public Task<List<BorderCrossing>> Borders(CancellationToken ct) => operations.BordersAsync(ct);

    [HttpGet("costs")]
    public Task<List<TransportCost>> Costs(CancellationToken ct) => operations.CostsAsync(ct);

    [HttpPost("waiting")]
    public async Task<ActionResult<WaitingEvent>> AddWaiting(WaitingEvent item, CancellationToken ct) => Ok(await operations.AddWaitingAsync(item, ct));

    [HttpPost("costs")]
    public async Task<ActionResult<TransportCost>> AddCost(TransportCost item, CancellationToken ct) => Ok(await operations.AddCostAsync(item, ct));
}
