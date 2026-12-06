using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Administration;

namespace ProMapCargo.Api.Controllers;

/// <summary>/audit: the change log with filters and CSV export.</summary>
[ApiController]
[Authorize(Policy = "AppOrMobile")]
[RequirePermission("audit.read")]
[Route("api/audit")]
public sealed class AuditController(AuditQueries queries) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? user, [FromQuery] string? action, [FromQuery] string? entity,
        [FromQuery] DateOnly? from, [FromQuery] string? format, CancellationToken ct)
    {
        var rows = await queries.ListAsync(user, action, entity, from, ct);
        if (rows is null) return Unauthorized();

        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
            // For people (Excel): Serbian names and Belgrade time, the same as the /audit page.
            var csv = new StringBuilder("Vreme;Korisnik;Akcija;Odnosi se na;ID;Detalji;IP;Izvor\n");
            foreach (var r in rows)
            {
                csv.AppendLine(string.Join(';', new[] { DisplayFormat.DateTime(r.CreatedAt), r.User, AuditLabels.Action(r.Action), AuditLabels.Entity(r.EntityType), r.EntityId, AuditLabels.Details(r.NewValueJson, r.EntityType), r.IpAddress ?? "", r.Source }
                    .Select(v => "\"" + v.Replace("\"", "\"\"") + "\"")));
            }

            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray(), "text/csv", $"audit-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
        }

        return Ok(rows);
    }
}
