using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Administration;

namespace ProMapCargo.Api.Pages.Moderation;

/// <summary>
/// /moderation rendered by .NET: counters, the request queue and the chosen request's panel
/// (handler Panel when another one is picked). A decision is a POST of the panel's form
/// (handler Decide); search, status chips, risk and domain filter live (js/core/live-search.js).
/// Deciding records who, when and why; nothing is applied to routes or roads.
/// </summary>
public sealed class IndexModel(ModerationQueries queries, IModerationService moderation, FinanceQueries finance, IFinanceService expenses, ICurrentUserContext current) : PageModel
{
    public IReadOnlyList<FinanceRow> PendingCosts { get; private set; } = [];
    public Guid? SelectedCost { get; private set; }
    public bool CanReviewCosts => FinanceAccess.CanReview(current);
    public ModerationBoard Board { get; private set; } = new(new ModerationKpi(0, 0, 0, 0, 0, 0), []);

    public ModerationRow? Selected { get; private set; }

    /// <summary>Accounts that may record a decision (the API's rule: Administrator, Moderator, Dispatcher).</summary>
    public bool CanDecide => User.IsInRole("Administrator") || User.IsInRole("Moderator") || User.IsInRole("Dispatcher");

    public async Task<IActionResult> OnGetAsync(Guid? request, CancellationToken ct, Guid? cost = null)
    {
        var board = await queries.ListAsync(ct);
        if (board is null) return Unauthorized();
        Board = board;
        if (FinanceAccess.IsStaff(current))
            PendingCosts = (await finance.BoardAsync("dispatch", ct)).Rows.Where(x => x.Status == "Pending").ToList();
        SelectedCost = cost;
        // Without a choice: the newest request waiting for a decision, else the newest one.
        Selected = board.Requests.FirstOrDefault(x => x.Id == request)
                   ?? board.Requests.FirstOrDefault(x => x.IsPending)
                   ?? board.Requests.FirstOrDefault();
        return Page();
    }

    public async Task<IActionResult> OnGetPanelAsync(Guid id, CancellationToken ct)
    {
        var board = await queries.ListAsync(ct);
        Board = board ?? Board;
        Selected = board?.Requests.FirstOrDefault(x => x.Id == id);
        return Selected is null ? NotFound() : Partial("_ModerationPanel", this);
    }

    public async Task<IActionResult> OnPostReviewCostAsync(Guid id, string decision, CancellationToken ct)
    {
        if (!CanReviewCosts || decision is not ("Approved" or "Rejected")) return Forbid();
        try
        {
            await expenses.SetStatusAsync(id, new CostStatusRequest(decision), ct);
            TempData["Toast.Success"] = decision == "Approved" ? "Trošak je odobren." : "Trošak je odbijen.";
        }
        catch (Exception ex) when (ex is ValidationException or NotFoundException or ConflictException)
        {
            TempData["Toast.Error"] = ex.Message;
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDecideAsync(Guid id, string decision, string? note, CancellationToken ct)
    {
        if (!CanDecide)
        {
            TempData["Toast.Error"] = "Odluku donosi moderator, dispečer ili administrator.";
            return RedirectToPage(new { request = id });
        }

        try
        {
            await moderation.DecideAsync(id, decision, note, User.FindFirst("display_name")?.Value ?? User.Identity?.Name, ct);
            TempData["Toast.Success"] = decision switch
            {
                "approved" => "Zahtev je odobren.",
                "rejected" => "Zahtev je odbijen.",
                _ => "Zatražene su izmene.",
            };
        }
        catch (Exception ex) when (ex is ValidationException or NotFoundException or ConflictException)
        {
            TempData["Toast.Error"] = ex.Message;
        }

        return RedirectToPage(new { request = id });
    }

    // ---- Display ----

    public static string DomainLabel(string domain) => domain switch
    {
        "routing" => "Routing",
        "safety" => "Bezbednost",
        "dispatch" => "Dispečing",
        "eta" => "ETA",
        _ => domain,
    };

    public static string RiskLabel(string risk) => risk switch
    {
        "high" => "Visok",
        "medium" => "Srednji",
        "low" => "Nizak",
        _ => risk,
    };

    public static (string Css, string Label) Decision(string status) => status switch
    {
        "approved" => ("status-approved", "Odobreno"),
        "rejected" => ("status-rejected", "Odbijeno"),
        "changes" => ("status-rejected", "Izmene"),
        _ => ("", status),
    };

    public static string Average(int minutes) => minutes < 60 ? $"{minutes} min" : $"{Math.Round(minutes / 60.0)} h";
}
