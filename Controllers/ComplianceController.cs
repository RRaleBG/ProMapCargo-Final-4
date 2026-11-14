using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

/// <summary>
/// /compliance: vehicle and trailer documents with their validity, service, repairs,
/// faults, notes and trailer changes. A vehicle is blocked when a mandatory document is
/// missing or expired, expiring when one runs out within 30 days.
/// </summary>
[ApiController]
[Authorize(Policy = "AppOrMobile")]
[RequirePermission("compliance.manage", "vehicles.manage", "dispatch.manage")]
[Route("api/compliance")]
public sealed class ComplianceController(IComplianceService compliance, ComplianceQueries queries) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<object>> Overview(CancellationToken ct)
    {
        var data = await queries.OverviewAsync(ct);
        return data is null ? Unauthorized() : Ok(data);
    }

    [HttpPost("vehicles/{vehicleId:guid}/documents")]
    [RequestSizeLimit(FileStorageService.MaxBytes + 1024 * 1024)]
    public async Task<ActionResult<object>> AddDocument(Guid vehicleId, [FromForm] DocumentForm form, CancellationToken ct) =>
        Ok(new { Id = await compliance.AddDocumentAsync(vehicleId, form, ct) });

    [HttpPut("vehicles/{vehicleId:guid}/documents/{documentId:guid}")]
    [RequestSizeLimit(FileStorageService.MaxBytes + 1024 * 1024)]
    public async Task<ActionResult<object>> UpdateDocument(Guid vehicleId, Guid documentId, [FromForm] DocumentForm form, CancellationToken ct) =>
        Ok(new { Id = await compliance.UpdateDocumentAsync(vehicleId, documentId, form, ct) });

    [HttpPost("vehicles/{vehicleId:guid}/log")]
    public async Task<ActionResult<object>> AddLog(Guid vehicleId, [FromBody] LogEntryRequest request, CancellationToken ct) =>
        Ok(new { Id = await compliance.AddLogAsync(vehicleId, request, User.FindFirst("display_name")?.Value ?? User.Identity?.Name, ct) });

    [HttpPut("vehicles/{vehicleId:guid}/log/{entryId:guid}")]
    public async Task<ActionResult<object>> UpdateLog(Guid vehicleId, Guid entryId, [FromBody] LogEntryRequest request, CancellationToken ct) =>
        Ok(new { Id = await compliance.UpdateLogAsync(vehicleId, entryId, request, ct) });

    [HttpPost("log/{entryId:guid}/resolve")]
    public async Task<IActionResult> Resolve(Guid entryId, CancellationToken ct) =>
        Ok(new { Id = await compliance.ResolveAsync(entryId, ct) });

    [HttpPost("vehicles/{vehicleId:guid}/trailer")]
    public async Task<IActionResult> ChangeTrailer(Guid vehicleId, [FromBody] TrailerRequest request, CancellationToken ct)
    {
        await compliance.ChangeTrailerAsync(vehicleId, request, ct);
        return Ok();
    }
}
