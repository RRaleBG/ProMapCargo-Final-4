using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Vehicles;

/// <summary>
/// Vozila: the server renders counters, the table and the chosen vehicle's panel (status, driver,
/// trip, GPS, documents, assignment form); the page script only filters the table, asks for the
/// panel of another vehicle (handler Panel) and saves the assignment.
/// </summary>
public sealed class IndexModel(IVehicleService vehicles) : PageModel
{
    public VehicleBoard Board { get; private set; } = new(new VehicleBoardKpi(0, 0, 0, 0, 0, 0), [], [], []);

    public VehiclePanel? Panel { get; private set; }

    public async Task<IActionResult> OnGetAsync(Guid? vehicle, CancellationToken ct)
    {
        Board = await vehicles.VehicleBoardAsync(ct);
        // Without a choice: the first truck, a trailer only when there is nothing else.
        var chosen = Board.Rows.FirstOrDefault(x => x.Id == vehicle) ?? Board.Rows.FirstOrDefault(x => !x.IsTrailer) ?? Board.Rows.FirstOrDefault();
        Panel = chosen is null ? null : new VehiclePanel(chosen, Board);
        return Page();
    }

    public async Task<IActionResult> OnGetPanelAsync(Guid id, CancellationToken ct)
    {
        var board = await vehicles.VehicleBoardAsync(ct);
        var row = board.Rows.FirstOrDefault(x => x.Id == id);
        if (row is null) return NotFound();
        return Partial("_VehiclePanel", new VehiclePanel(row, board));
    }
}

/// <summary>The chosen vehicle and the board it comes from (drivers and trailers to assign).</summary>
public sealed record VehiclePanel(VehicleRow Row, VehicleBoard Board);
