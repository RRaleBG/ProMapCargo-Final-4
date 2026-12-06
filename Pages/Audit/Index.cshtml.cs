using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Administration;

namespace ProMapCargo.Api.Pages.Audit;

/// <summary>
/// /audit: the change log rendered by the server. The filters are a GET form; while typing,
/// js/core/live-search.js asks handler Results for the matching rows (partial _AuditRows), so
/// the list follows the filters live. CSV export uses the same filters (/api/audit?format=csv).
/// </summary>
public sealed class IndexModel(AuditQueries audit) : PageModel
{
    [BindProperty(SupportsGet = true, Name = "user")]
    public string? UserFilter { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Action { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Entity { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    public IReadOnlyList<AuditRow> Rows { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var rows = await LoadAsync(ct);
        return rows is null ? Unauthorized() : Page();
    }

    /// <summary>Live search: only the result block (summary and rows).</summary>
    public async Task<IActionResult> OnGetResultsAsync(CancellationToken ct)
    {
        var rows = await LoadAsync(ct);
        return rows is null ? Unauthorized() : Partial("_AuditRows", this);
    }

    private async Task<IReadOnlyList<AuditRow>?> LoadAsync(CancellationToken ct)
    {
        var rows = await audit.ListAsync(Clean(UserFilter), Clean(Action), Clean(Entity), From, ct);
        Rows = rows ?? [];
        return rows;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>"status: Approved, amount: 120" from the stored JSON (the raw text when it is not an object).</summary>
    public static string Details(string? json) => AuditLabels.Details(json);

    /// <summary>Incidents, rejections, faults and pauses are warnings; everything else succeeded.</summary>
    public static bool IsWarning(string action)
        => new[] { "Incident", "Reject", "Fault", "Pause" }.Any(word => action.Contains(word, StringComparison.OrdinalIgnoreCase));
}
