using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Compliance;

/// <summary>
/// Usklađenost: the server renders the counters, the vehicle cards and the chosen vehicle's panel
/// (ComplianceQueries.BoardAsync). The page script only filters the cards, asks for the panel of
/// another vehicle (handler Panel), opens the modals and sends their forms to /api/compliance.
/// </summary>
public sealed class IndexModel(ComplianceQueries compliance) : PageModel
{
    public static readonly string[] Tabs = ["documents", "trailer", "service", "repairs", "faults", "notes", "history"];

    public ComplianceBoard Board { get; private set; } = null!;

    public CompliancePanel? Panel { get; private set; }

    public async Task OnGetAsync(Guid? vehicle, string? tab, CancellationToken ct)
    {
        Board = await compliance.BoardAsync(ct);
        // Without a choice: the first blocked vehicle, as that is the one to deal with.
        var chosen = Board.Vehicles.FirstOrDefault(x => x.Id == vehicle)
            ?? Board.Vehicles.FirstOrDefault(x => x.Status == "blocked")
            ?? Board.Vehicles.FirstOrDefault();
        Panel = chosen is null ? null : new CompliancePanel(chosen, Tab(tab));
    }

    public async Task<IActionResult> OnGetPanelAsync(Guid id, string? tab, CancellationToken ct)
    {
        var board = await compliance.BoardAsync(ct);
        var chosen = board.Vehicles.FirstOrDefault(x => x.Id == id);
        return chosen is null ? NotFound() : Partial("_CompliancePanel", new CompliancePanel(chosen, Tab(tab)));
    }

    private static string Tab(string? tab) => Tabs.Contains(tab) ? tab! : Tabs[0];
}

/// <summary>The chosen vehicle and the tab that is open.</summary>
public sealed record CompliancePanel(ComplianceVehicle Vehicle, string Tab);
