using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Routing;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Services.Transport;

/// <summary>Route of a trip: calculated on the PostGIS graph and kept as the trip's active route.</summary>
public interface ITripRouteService
{
    Task<RouteResponse> CalculateAsync(Guid tripId, RouteRequest request, CancellationToken ct);
}

public sealed class TripRouteService(ProMapCargoDbContext db, ICurrentUserContext current, IPostGisRoutingService routing) : ITripRouteService
{
    public async Task<RouteResponse> CalculateAsync(Guid tripId, RouteRequest request, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var trip = await db.Trips.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == tripId, ct)
                   ?? throw new NotFoundException("NotFound", "Tura nije pronađena.");

        var result = await routing.CalculateAsync(request, ct);
        if (result.Code != "Ok")
        {
            return result;
        }

        var route = result.Routes[result.SelectedRouteIndex];
        await db.TripRoutes.Where(x => x.CompanyId == c && x.TripId == tripId && x.Status == TripRouteStatus.Active)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, TripRouteStatus.Superseded), ct);

        var tripRoute = new TripRoute
        {
            Id = Guid.NewGuid(),
            CompanyId = c,
            TripId = tripId,
            // The routing service reports the graph version it used.
            GraphVersion = result.Diagnostics.GraphVersion ?? 0,
            DistanceMeters = route.Distance,
            DurationSeconds = route.Duration,
            EstimatedArrival = (request.DepartureAt ?? DateTimeOffset.UtcNow).AddSeconds(route.Duration),
            GeometryJson = JsonSerializer.Serialize(route.Geometry),
            ManeuversJson = JsonSerializer.Serialize(result.Maneuvers),
            EdgeIdsJson = "[]",
            ActivatedAt = DateTimeOffset.UtcNow
        };
        db.TripRoutes.Add(tripRoute);

        trip.ActiveRouteId = tripRoute.Id;
        trip.PlannedDistanceMeters = route.Distance;
        trip.PlannedDurationSeconds = route.Duration;
        await db.SaveChangesAsync(ct);
        return result;
    }
}
