using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Transport;

/// <summary>Trips: list, details (a driver sees only his own), active route, dispatch to the driver.</summary>
public interface ITripService
{
    Task<List<Trip>> TripsAsync(CancellationToken ct);

    Task<TripDetails?> TripDetailsAsync(Guid tripId, CancellationToken ct);

    Task<TripRoute?> ActiveRouteAsync(Guid tripId, CancellationToken ct);

    Task<RouteDispatch?> DispatchAsync(Guid tripId, Guid routeId, CancellationToken ct);
}
