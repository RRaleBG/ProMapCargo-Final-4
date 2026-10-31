using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Pages.Drivers;

/// <summary>First load of /drivers, embedded in the page.</summary>
public sealed class IndexModel(IDriverService drivers, IVehicleService vehicles, ITripService trips) : InitialDataPageModel
{
    public async Task OnGetAsync(CancellationToken ct)
    {
        Seed("/api/business/drivers", await OrNull(() => drivers.DriversAsync(ct)));
        Seed("/api/business/vehicles", await OrNull(() => vehicles.VehiclesAsync(ct)));
        Seed("/api/business/trips", await OrNull(() => trips.TripsAsync(ct)));
    }
}
