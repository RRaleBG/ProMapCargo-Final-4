using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Transport;

/// <summary>Trips: list, details (a driver sees only his own), active route, dispatch to the driver.</summary>
public interface ITripService
{
    Task<List<Trip>> TripsAsync(CancellationToken ct);

    /// <summary>The trips page: every visible trip (last 500) with order, driver, vehicle and route joined, and counts per status.</summary>
    Task<TripBoard> TripBoardAsync(CancellationToken ct);

    Task<TripDetails?> TripDetailsAsync(Guid tripId, CancellationToken ct);

    Task<TripRoute?> ActiveRouteAsync(Guid tripId, CancellationToken ct);

    Task<RouteDispatch?> DispatchAsync(Guid tripId, Guid routeId, CancellationToken ct);
}
