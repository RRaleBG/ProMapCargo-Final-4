using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Pages.Drivers;

public sealed class DetailsModel(IDriverService drivers, IEesService ees) : InitialDataPageModel
{
    [BindProperty(SupportsGet = true, Name = "driverId")]
    public Guid DriverId { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (DriverId == Guid.Empty)
        {
            return RedirectToPage("/Drivers/Index");
        }

        ViewData["PageAssetKey"] = "driver-details-page";
        Seed($"/api/business/drivers/{DriverId}/details", await OrNull(() => drivers.DriverDetailsAsync(DriverId, ct)));
        Seed($"/api/ees/drivers/{DriverId}", await OrNull(() => ees.ForDriverAsync(DriverId, ct)));
        return Page();
    }
}
