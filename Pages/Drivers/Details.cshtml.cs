using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Pages.Drivers;

public sealed class DetailsModel(IDriverService drivers, IEesService ees) : InitialDataPageModel
{
    [BindProperty(SupportsGet = true, Name = "driverId")]
    public Guid DriverId { get; set; }

    public IReadOnlyList<EesManualStay> ManualStays { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (DriverId == Guid.Empty)
        {
            return RedirectToPage("/Drivers/Index");
        }

        ViewData["PageAssetKey"] = "driver-details-page";
        Seed($"/api/business/drivers/{DriverId}/details", await OrNull(() => drivers.DriverDetailsAsync(DriverId, ct)));
        var eesReport = (await OrNull(() => ees.ForDriverAsync(DriverId, ct))) as EesDriverReport;
        ManualStays = eesReport?.ManualStays.OrderByDescending(stay => stay.EnteredOn).ToArray() ?? [];
        Seed($"/api/ees/drivers/{DriverId}", eesReport);
        return Page();
    }
}
