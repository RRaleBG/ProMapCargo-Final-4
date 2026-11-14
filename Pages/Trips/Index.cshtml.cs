using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Trips;

/// <summary>
/// Ture: the server renders the counters and the table (TripService.TripBoardAsync) and the
/// trip in the modal (_TripDetails, handler Details); trips-index.js only filters and opens it.
/// </summary>
public sealed class IndexModel(ITripService trips) : PageModel
{
    public TripBoard Board { get; private set; } = new(new Dictionary<string, int>(), []);

    public Guid? OpenTripId { get; private set; }

    public async Task OnGetAsync(Guid? trip, CancellationToken ct)
    {
        Board = await trips.TripBoardAsync(ct);
        OpenTripId = trip;
    }

    public async Task<IActionResult> OnGetDetailsAsync(Guid id, CancellationToken ct)
    {
        var details = await trips.TripDetailsAsync(id, ct);
        return details is null ? NotFound() : Partial("_TripDetails", details);
    }

    public int Count(string status) => Board.Counts.GetValueOrDefault(status);
}