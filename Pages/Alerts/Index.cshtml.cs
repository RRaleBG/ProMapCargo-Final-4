using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Dispatch;

namespace ProMapCargo.Api.Pages.Alerts;

/// <summary>
/// Upozorenja: the server renders the counters, the list and the chosen alert's panel
/// (AlertQueries.BoardAsync). The page script only filters the rows, asks for the panel of
/// another alert (handler Panel); the panel's status buttons post to handler Status.
/// </summary>
public sealed class IndexModel(AlertQueries alerts, IAlertService service, ICurrentUserContext current) : PageModel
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

    /// <summary>
    /// A status button of the panel (Potvrdi, Odloži, Reši, Ponovo otvori). The same rule as the API:
    /// alerts.manage, dispatch.manage or compliance.manage. Comes back to the same alert and filters.
    /// </summary>
    public async Task<IActionResult> OnPostStatusAsync(Guid id, string newStatus, int? hours, string? status, string? severity, string? category, string? q, CancellationToken ct)
    {
        if (!(current.Can("alerts.manage") || current.Can("dispatch.manage") || current.Can("compliance.manage")))
        {
            TempData["Toast.Error"] = "Status upozorenja menja dispečer ili administrator.";
        }
        else
        {
            try
            {
                await service.SetStatusAsync(id, new AlertStatusRequest(newStatus, hours), ct);
                TempData["Toast.Success"] = newStatus switch
                {
                    "Acknowledged" => "Upozorenje je potvrđeno.",
                    "Snoozed" => "Upozorenje je odloženo.",
                    "Resolved" => "Upozorenje je rešeno.",
                    _ => "Upozorenje je ponovo otvoreno.",
                };
            }
            catch (Exception ex) when (ex is ValidationException or NotFoundException)
            {
                TempData["Toast.Error"] = ex.Message;
            }
            catch (UnauthorizedAccessException)
            {
                TempData["Toast.Error"] = "Nalog nije povezan sa firmom.";
            }
        }

        return RedirectToPage(new
        {
            alert = id,
            status = string.IsNullOrEmpty(status) ? null : status,
            severity = string.IsNullOrEmpty(severity) ? null : severity,
            category = string.IsNullOrEmpty(category) ? null : category,
            q = string.IsNullOrWhiteSpace(q) ? null : q.Trim(),
        });
    }

    /// <summary>Whether the list shows the row with the filters the page opens with (the script filters the same way afterwards).</summary>
    public bool Shows(AlertRow row) =>
        (Status == "" || row.Status == Status)
        && (Severity == "" || row.Severity == Severity)
        && (Category == "" || row.Category == Category)
        && (Query == "" || row.Search.Contains(Query.ToLower(DisplayFormat.Culture)));

}
