using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Drivers;

/// <summary>
/// Vozači: the server renders counters, the table and the chosen driver's panel (work status,
/// phone, vehicle, trip, documents, trips with costs); the page script only filters the table
/// and asks for the panel of another driver (handler Panel).
/// </summary>
public sealed class IndexModel(IDriverService drivers) : PageModel
{
    public DriverBoard Board { get; private set; } = new(new DriverBoardKpi(0, 0, 0, 0, 0, 0), []);

    public DriverPanel? Panel { get; private set; }

    public async Task<IActionResult> OnGetAsync(Guid? driver, CancellationToken ct)
    {
        Board = await drivers.DriverBoardAsync(ct);
        var chosen = Board.Rows.FirstOrDefault(x => x.Id == driver) ?? Board.Rows.FirstOrDefault();
        Panel = chosen is null ? null : new DriverPanel(chosen, await drivers.DriverDetailsAsync(chosen.Id, ct));
        return Page();
    }

    public async Task<IActionResult> OnGetPanelAsync(Guid id, CancellationToken ct)
    {
        var board = await drivers.DriverBoardAsync(ct);
        var row = board.Rows.FirstOrDefault(x => x.Id == id);
        if (row is null) return NotFound();
        return Partial("_DriverPanel", new DriverPanel(row, await drivers.DriverDetailsAsync(id, ct)));
    }
}

/// <summary>The chosen driver: his row and his trips with costs.</summary>
public sealed record DriverPanel(DriverRow Row, DriverDetails? Details);