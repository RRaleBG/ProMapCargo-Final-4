using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Fleet;

namespace ProMapCargo.Api.Pages.Vehicles;

/// <summary>/vehicles/details/{id}: the vehicle card rendered by .NET (IVehicleService.VehicleDetailsAsync).</summary>
public sealed class DetailsModel(IVehicleService vehicles, Services.DriverApp.VehicleCheckService checks) : PageModel
{
    [BindProperty(SupportsGet = true, Name = "vehicleId")]
    public Guid VehicleId { get; set; }

    public VehicleDetails? Details { get; private set; }

    public VehicleFuelOverview? Fuel { get; private set; }

    public ServiceDue? Service { get; private set; }

    public IReadOnlyList<Services.DriverApp.VehicleCheckRow> Checks { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (VehicleId == Guid.Empty)
        {
            return RedirectToPage("/Vehicles/Index");
        }

        Details = await vehicles.VehicleDetailsAsync(VehicleId, ct);
        if (Details is null)
        {
            return NotFound();
        }

        Fuel = await vehicles.VehicleFuelAsync(VehicleId, ct);
        Service = await vehicles.VehicleServiceDueAsync(VehicleId, ct);
        Checks = await checks.ForVehicleAsync(VehicleId, 10, ct);
        return Page();
    }
}
