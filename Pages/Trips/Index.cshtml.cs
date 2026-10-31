using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Pages.Trips;

/// <summary>First load of /trips, embedded in the page.</summary>
public sealed class IndexModel(ITripService trips, IDriverService drivers, IVehicleService vehicles, IOrderService orders) : InitialDataPageModel
{
    public async Task OnGetAsync(CancellationToken ct)
    {
        Seed("/api/business/trips", await OrNull(() => trips.TripsAsync(ct)));
        Seed("/api/business/drivers", await OrNull(() => drivers.DriversAsync(ct)));
        Seed("/api/business/vehicles", await OrNull(() => vehicles.VehiclesAsync(ct)));
        Seed("/api/business/orders", await OrNull(() => orders.OrdersAsync(ct)));
    }
}
