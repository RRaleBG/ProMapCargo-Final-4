using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Services.Administration;

namespace ProMapCargo.Api.Pages.Moderation;

/// <summary>
/// /moderation rendered by .NET: one queue of everything that waits for a decision, the
/// change requests (moderation) and the drivers' costs waiting for approval (finance), with the
/// counters, status chips, risk and domain filter (js/core/live-search.js) and the chosen item's
/// panel (handler Panel when another one is picked). A decision is a POST of the panel's form:
/// handler Decide for a request, ReviewCost for a cost. Nothing is applied to routes or roads.
/// </summary>
public sealed class IndexModel(ModerationQueries queries, IModerationService moderation, FinanceQueries finance, IFinanceService expenses, ICurrentUserContext current) : PageModel
{
    public const string RequestKind = "request";
    public const string CostKind = "cost";

    public IReadOnlyList<FinanceRow> PendingCosts { get; private set; } = [];
    public bool CanReviewCosts => FinanceAccess.CanReview(current);
    public ModerationBoard Board { get; private set; } = new(new ModerationKpi(0, 0, 0, 0, 0, 0), []);

    /// <summary>The queue: requests and pending costs, the ones waiting first, newest first.</summary>
    public IReadOnlyList<QueueItem> Items { get; private set; } = [];

    /// <summary>The chosen item: a request or a cost (one of the two, or neither).</summary>
    public ModerationRow? Selected { get; private set; }
    public FinanceRow? SelectedCost { get; private set; }
    public Guid? SelectedId => Selected?.Id ?? SelectedCost?.Id;

    /// <summary>Accounts that may record a decision (the API's rule: Administrator, Moderator, Dispatcher).</summary>
    public bool CanDecide => User.IsInRole("Administrator") || User.IsInRole("Moderator") || User.IsInRole("Dispatcher");

    public int CountOf(string status) => status == "all" ? Items.Count : Items.Count(x => x.Status == status);
    public int PendingCount => CountOf("pending");
    public int HighRiskCount => Items.Count(x => x.IsPending && x.Risk == "high");
    public int TodayCount => Items.Count(x => DisplayFormat.Local(x.At).Date == DisplayFormat.Local(DateTimeOffset.UtcNow).Date);

    public async Task<IActionResult> OnGetAsync(Guid? request, CancellationToken ct, Guid? cost = null)
    {
        if (!await LoadAsync(ct)) return Unauthorized();
        // Without a choice: the newest item waiting for a decision, else the newest one.
        var chosen = Items.FirstOrDefault(x => x.Kind == CostKind && x.Id == cost)
                     ?? Items.FirstOrDefault(x => x.Kind == RequestKind && x.Id == request)
                     ?? Items.FirstOrDefault(x => x.IsPending)
                     ?? Items.FirstOrDefault();
        Choose(chosen);
        return Page();
    }

    public async Task<IActionResult> OnGetPanelAsync(Guid id, string? kind, CancellationToken ct)
    {
        if (!await LoadAsync(ct)) return Unauthorized();
        var chosen = Items.FirstOrDefault(x => x.Id == id && x.Kind == (kind == CostKind ? CostKind : RequestKind));
        if (chosen is null) return NotFound();
        Choose(chosen);
        return Partial("_ModerationPanel", this);
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        var board = await queries.ListAsync(ct);
        if (board is null) return false;
        Board = board;
        if (FinanceAccess.IsStaff(current))
            PendingCosts = (await finance.BoardAsync("dispatch", ct)).Rows.Where(x => x.Status == "Pending").ToList();

        Items = board.Requests.Select(QueueItem.From)
            .Concat(PendingCosts.Select(QueueItem.From))
            .OrderByDescending(x => x.IsPending)
            .ThenByDescending(x => x.At)
            .ToList();
        return true;
    }

    private void Choose(QueueItem? item)
    {
        Selected = item?.Kind == RequestKind ? Board.Requests.First(x => x.Id == item.Id) : null;
        SelectedCost = item?.Kind == CostKind ? PendingCosts.First(x => x.Id == item.Id) : null;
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
            return RedirectToPage(new { cost = id });
        }
        // Decided: the queue opens on the next item that waits.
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

    /// <summary>The banner: what waits for a decision, e.g. "Na čekanju: 2 zahteva i 1 trošak".</summary>
    public string PendingTitle
    {
        get
        {
            var requests = Items.Count(x => x.IsPending && x.Kind == RequestKind);
            var costs = Items.Count(x => x.IsPending && x.Kind == CostKind);
            var parts = new List<string>();
            if (requests > 0) parts.Add(Count(requests, "zahtev", "zahteva", "zahteva"));
            if (costs > 0) parts.Add(Count(costs, "trošak", "troška", "troškova"));
            return parts.Count == 0 ? "Nema stavki na čekanju" : "Na čekanju: " + string.Join(" i ", parts);
        }
    }

    /// <summary>A number with the Serbian form of the noun (1 trošak, 2 troška, 5 troškova, 21 trošak).</summary>
    public static string Count(int n, string one, string few, string many)
    {
        var (last, lastTwo) = (n % 10, n % 100);
        var word = last == 1 && lastTwo != 11 ? one : last is >= 2 and <= 4 && lastTwo is < 12 or > 14 ? few : many;
        return $"{n} {word}";
    }

    public static string DomainLabel(string domain) => domain switch
    {
        "finance" => "Trošak vozača",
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
        _ => ("", "Na čekanju"),
    };

    public static string Average(int minutes) => minutes < 60 ? $"{minutes} min" : $"{Math.Round(minutes / 60.0)} h";
}

/// <summary>
/// One line of the queue: a change request or a driver's cost waiting for approval, with what the
/// chips and filters read (status pending/approved/rejected/changes, risk, domain, search text).
/// A cost without a receipt is medium risk, with one low.
/// </summary>
public sealed record QueueItem(string Kind, Guid Id, string Number, string Title, string? Description, string Domain, string Risk,
    string Status, string? Who, DateTimeOffset At, string? Vehicle, string? Trip, string Search)
{
    public bool IsPending => Status == "pending";

    public static QueueItem From(ModerationRow x) =>
        new(IndexModel.RequestKind, x.Id, x.Number, x.Title, x.Description, x.Domain, x.Risk, x.Status, x.RequestedByName, x.CreatedAt, x.Vehicle, x.Trip, x.Search);

    public static QueueItem From(FinanceRow x)
    {
        var trip = x.TripNumber is null ? null : $"Tura {x.TripNumber}";
        var title = $"{x.CategoryLabel} · {x.Title} · {x.Amount.Text}";
        var description = string.Join(" · ", new[] { x.PaymentLabel, x.ReceiptFileId is null ? "bez računa" : "račun priložen", x.Notes }.Where(v => !string.IsNullOrWhiteSpace(v)));
        return new(IndexModel.CostKind, x.Id, "Trošak", title, description, "finance", x.ReceiptFileId is null ? "medium" : "low", "pending",
            x.Driver, x.At, x.Vehicle, trip,
            string.Join(' ', new[] { "trošak", x.CategoryLabel, x.Title, x.Amount.Text, x.Driver, x.Vehicle, trip, x.Notes }.Where(v => !string.IsNullOrWhiteSpace(v))));
    }
}
