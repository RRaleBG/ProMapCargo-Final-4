using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Pages.Vehicles;

/// <summary>First load of /vehicles, embedded in the page.</summary>
public sealed class IndexModel(IVehicleService vehicles, IDriverService drivers, ITripService trips) : InitialDataPageModel
{
    public async Task OnGetAsync(CancellationToken ct)
    {
        Seed("/api/business/vehicles", await OrNull(() => vehicles.VehiclesAsync(ct)));
        Seed("/api/business/drivers", await OrNull(() => drivers.DriversAsync(ct)));
        Seed("/api/business/trips", await OrNull(() => trips.TripsAsync(ct)));
    }
}
