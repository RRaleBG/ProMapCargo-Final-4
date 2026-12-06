using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Pages.Vehicles;

/// <summary>/vehicles/details/{id}: the vehicle card rendered by .NET (IVehicleService.VehicleDetailsAsync).</summary>
public sealed class DetailsModel(IVehicleService vehicles) : PageModel
{
    [BindProperty(SupportsGet = true, Name = "vehicleId")]
    public Guid VehicleId { get; set; }

    public VehicleDetails? Details { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (VehicleId == Guid.Empty)
        {
            return RedirectToPage("/Vehicles/Index");
        }

        Details = await vehicles.VehicleDetailsAsync(VehicleId, ct);
        return Details is null ? NotFound() : Page();
    }
}
