using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Alerts;

/// <summary>
/// Upozorenja: the server renders the counters, the list and the chosen alert's panel
/// (AlertQueries.BoardAsync). The page script only filters the rows, asks for the panel of
/// another alert (handler Panel) and sends the status buttons to /api/alerts.
/// </summary>
public sealed class IndexModel(AlertQueries alerts) : PageModel
{
    public AlertBoard Board { get; private set; } = null!;

    /// <summary>The alert in the details panel; null until one is chosen.</summary>
    public AlertRow? Panel { get; private set; }

    // The filters the page opens with (the address keeps them over a reload): "" is "all".
    public string Status { get; private set; } = "";
    public string Severity { get; private set; } = "";
    public string Category { get; private set; } = "";
    public string Query { get; private set; } = "";

    public async Task OnGetAsync(Guid? alert, string? status, string? severity, string? category, string? q, CancellationToken ct)
    {
        Board = await alerts.BoardAsync(ct);
        Panel = Board.Rows.FirstOrDefault(x => x.Id == alert);
        Status = string.IsNullOrEmpty(status) || status == "all" ? "" : Board.Statuses.Any(x => x.Value == status) ? status! : "open";
        Severity = severity == "medium" || Board.Severities.Any(x => x.Value == severity) ? severity! : "";
        Category = Board.Categories.Any(x => x.Value == category) ? category! : "";
        Query = (q ?? "").Trim();
    }

    public async Task<IActionResult> OnGetPanelAsync(Guid id, CancellationToken ct)
    {
        var board = await alerts.BoardAsync(ct);
        var chosen = board.Rows.FirstOrDefault(x => x.Id == id);
        return chosen is null ? NotFound() : Partial("_AlertPanel", chosen);
    }

    /// <summary>Whether the list shows the row with the filters the page opens with (the script filters the same way afterwards).</summary>
    public bool Shows(AlertRow row) =>
        (Status == "" || row.Status == Status)
        && (Severity == "" || row.Severity == Severity)
        && (Category == "" || row.Category == Category)
        && (Query == "" || row.Search.Contains(Query.ToLower(DisplayFormat.Culture)));

}
