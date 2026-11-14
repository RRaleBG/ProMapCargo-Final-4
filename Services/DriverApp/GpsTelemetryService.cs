using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Routing;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Services.DriverApp;

/// <summary>GPS fixes from the phones and from the vehicle tracking: stored, shown live to dispatch, counted for EES.</summary>
public interface IGpsTelemetryService
{
    Task RecordAsync(GpsPositionRequest request, CancellationToken ct);

    /// <summary>A fix from the company's vehicle tracking (no signed-in user): only the vehicle, no driver and no EES day.</summary>
    Task RecordTelematicsAsync(Guid companyId, GpsPositionRequest request, CancellationToken ct);
}

public sealed class GpsTelemetryService(ProMapCargoDbContext db, ICurrentUserContext current, IHubContext<NavigationHub> hub, IEesService ees) : IGpsTelemetryService
{
    public async Task RecordAsync(GpsPositionRequest r, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var vehicle = await db.Vehicles.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == r.VehicleId, ct)
                      ?? throw new NotFoundException("NotFound", "Vozilo nije pronađeno.");

        // The phone's own driver profile, else whoever is on the vehicle: the EES day count needs a person.
        var driverId = await db.Drivers.Where(x => x.CompanyId == c && x.UserId == current.UserId).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct)
                       ?? vehicle.CurrentDriverId;
        await StoreAsync(c, vehicle, driverId, r, PositionSource.Gps, ct);
    }

    public async Task RecordTelematicsAsync(Guid companyId, GpsPositionRequest r, CancellationToken ct)
    {
        var vehicle = await db.Vehicles.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == r.VehicleId, ct)
                      ?? throw new NotFoundException("NotFound", "Vozilo nije pronađeno.");
        await StoreAsync(companyId, vehicle, null, r, PositionSource.Telematics, ct);
    }

    private async Task StoreAsync(Guid c, Vehicle vehicle, Guid? driverId, GpsPositionRequest r, PositionSource source, CancellationToken ct)
    {
        var position = new VehiclePositionEvent
        {
            Id = Guid.NewGuid(),
            CompanyId = c,
            VehicleId = vehicle.Id,
            TripId = r.TripId,
            Latitude = r.Latitude,
            Longitude = r.Longitude,
            AccuracyMeters = r.AccuracyMeters,
            SpeedKmh = r.SpeedKmh,
            Bearing = r.Bearing,
            Timestamp = r.Timestamp ?? DateTimeOffset.UtcNow,
            Source = source,
            Quality = r.AccuracyMeters is null ? PositionQuality.Good
                : r.AccuracyMeters <= 15 ? PositionQuality.Excellent
                : r.AccuracyMeters <= 50 ? PositionQuality.Good
                : PositionQuality.Degraded,
            DriverId = driverId,
        };
        db.VehiclePositionEvents.Add(position);

        if (r.TripId.HasValue && await db.Trips.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == r.TripId, ct) is { } trip)
        {
            trip.CurrentLatitude = r.Latitude;
            trip.CurrentLongitude = r.Longitude;
            trip.CurrentSpeedKmh = r.SpeedKmh;
            trip.CurrentBearing = r.Bearing;
            trip.LastGpsAt = position.Timestamp;
            if (trip.Status == TripStatus.Active) trip.ExecutionState = TripExecutionState.InTransit;
        }

        // The driver's own "last GPS" (Vozači page, driver details): was never written.
        if (driverId is Guid fixDriverId &&
            await db.Drivers.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == fixDriverId, ct) is { } fixDriver &&
            (fixDriver.LastGpsAt is null || position.Timestamp > fixDriver.LastGpsAt))
        {
            fixDriver.LastGpsAt = position.Timestamp;
        }

        await db.SaveChangesAsync(ct);
        if (position.DriverId is Guid positionDriverId)
        {
            await ees.RecordPositionAsync(positionDriverId, position.Latitude, position.Longitude, position.Timestamp, ct);
        }

        await hub.Clients.Group(NavigationHub.FleetGroup(c)).SendAsync("vehiclePositionUpdated", r, ct);
        if (r.TripId.HasValue)
        {
            await hub.Clients.Group($"trip:{r.TripId}").SendAsync("gpsUpdated", r, ct);
        }
    }
}

public sealed record GpsPositionRequest(Guid VehicleId, Guid? TripId, double Latitude, double Longitude, double? AccuracyMeters, double? SpeedKmh, double? Bearing, DateTimeOffset? Timestamp);
