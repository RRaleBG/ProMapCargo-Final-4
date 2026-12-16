using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

/// <summary>/reports: key figures and the four report types, as JSON or CSV (ReportQueries).</summary>
[ApiController]
[Authorize(Policy = "AppOrMobile")]
[RequirePermission("finance.manage", "dispatch.manage", "audit.read")]
[Route("api/reports")]
public sealed class ReportsController(ReportQueries queries) : ControllerBase
{
    [HttpGet("kpi")]
    public async Task<ActionResult<ReportKpi>> Kpi(CancellationToken ct)
    {
        var data = await queries.KpiAsync(ct);
        return data is null ? Unauthorized() : Ok(data);
    }

    [HttpGet("{type}")]
    public async Task<IActionResult> Generate(string type, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, [FromQuery] string? format, CancellationToken ct)
    {
        var report = await queries.GenerateAsync(type, from, to, ct);
        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
            return File(ReportQueries.Csv(report), "text/csv", $"izvestaj-{type}-{DateTime.UtcNow:yyyyMMdd}.csv");
        }

        if (string.Equals(format, "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return File(ReportQueries.Xlsx(report), ReportQueries.XlsxContentType, $"izvestaj-{type}-{DateTime.UtcNow:yyyyMMdd}.xlsx");
        }

        return Ok(new { report.Title, report.From, report.To, report.Columns, report.Rows });
    }
}
