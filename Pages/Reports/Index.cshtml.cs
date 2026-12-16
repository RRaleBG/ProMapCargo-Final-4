using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Administration;

namespace ProMapCargo.Api.Pages.Reports;

/// <summary>
/// /reports rendered by .NET: key figures, the report chosen in the GET form (type and period),
/// CSV through handler Csv with the same form. Changing the type or a date re-renders the report
/// at once (js/core/live-search.js, handler Report); "Preuzmi PDF" prints the page.
/// </summary>
public sealed class IndexModel(ReportQueries reports) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string Type { get; set; } = "fleet";

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    public ReportKpi? Kpi { get; private set; }

    public ReportResult? Report { get; private set; }

    public string? Problem { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Kpi = await reports.KpiAsync(ct);
        if (Kpi is null) return Unauthorized();
        await GenerateAsync(ct);
        return Page();
    }

    /// <summary>Live: only the report block.</summary>
    public async Task<IActionResult> OnGetReportAsync(CancellationToken ct)
    {
        await GenerateAsync(ct);
        return Partial("_ReportResult", this);
    }

    public async Task<IActionResult> OnGetCsvAsync(CancellationToken ct)
    {
        Normalize();
        var report = await reports.GenerateAsync(Type, From, To, ct);
        return File(ReportQueries.Csv(report), "text/csv", $"izvestaj-{Type}-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    public async Task<IActionResult> OnGetXlsxAsync(CancellationToken ct)
    {
        Normalize();
        var report = await reports.GenerateAsync(Type, From, To, ct);
        return File(ReportQueries.Xlsx(report), ReportQueries.XlsxContentType, $"izvestaj-{Type}-{DateTime.UtcNow:yyyyMMdd}.xlsx");
    }

    private async Task GenerateAsync(CancellationToken ct)
    {
        Normalize();
        try
        {
            Report = await reports.GenerateAsync(Type, From, To, ct);
        }
        catch (Exception ex) when (ex is ValidationException or NotFoundException)
        {
            Problem = ex.Message;
        }
    }

    // Default period: this month up to today (Belgrade calendar), as the page always showed.
    private void Normalize()
    {
        var today = DateOnly.FromDateTime(ProMapCargo.Api.Infrastructure.Web.DisplayFormat.Local(DateTimeOffset.UtcNow).DateTime);
        To ??= today;
        From ??= new DateOnly(today.Year, today.Month, 1);
        if (!ReportQueries.Types.Any(t => t.Type == Type)) Type = "fleet";
    }

    /// <summary>"12,5%" or "—".</summary>
    public static string Percent(double? value)
        => value is null ? "—" : $"{value.Value.ToString("0.#", ProMapCargo.Api.Infrastructure.Web.DisplayFormat.Culture)}%";
}
