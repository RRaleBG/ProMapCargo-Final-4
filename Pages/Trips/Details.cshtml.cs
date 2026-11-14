using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Trips;

/// <summary>/trips/details/{id}: the trip rendered by the server (_TripDetails, same as the modal on /trips).</summary>
public sealed class DetailsModel(ITripService trips) : PageModel
{
    [BindProperty(SupportsGet = true, Name = "tripId")]
    public Guid TripId { get; set; }

    public TripDetails? Details { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (TripId == Guid.Empty) return RedirectToPage("/Trips/Index");
        Details = await trips.TripDetailsAsync(TripId, ct);
        return Details is null ? NotFound() : Page();
    }
}