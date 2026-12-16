using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Transport;

/// <summary>
/// Stops by position (W7), every minute: for each trip on the road, the newest position of its
/// vehicle (the driver's phone or iTrack) against the next stop not done. Arrival sets the stop
/// "Arrived" with the time of the position; departure completes it with the waiting time. The
/// last stop is not completed by itself (the driver closes the trip with the proof of
/// delivery): leaving it raises a "TripNotClosed" alert instead. Off with Geofence:Enabled=false.
/// </summary>
public sealed class GeofenceService(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<GeofenceService> logger) : BackgroundService
{
    private static readonly TransportStopType[] Watched = [TransportStopType.Loading, TransportStopType.Unloading, TransportStopType.LoadingAndUnloading, TransportStopType.Border];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Geofence:Enabled", true))
        {
            return;
        }

        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ConfigureAwait(false);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Geofence check failed.");
            }

            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ConfigureAwait(false);
        }
    }

    public async Task<int> CheckAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
        var now = DateTimeOffset.UtcNow;
        var changes = 0;

        var trips = await db.Trips.Where(x => x.Status == TripStatus.Active && x.VehicleId != null).ToListAsync(ct);
        foreach (var trip in trips)
        {
            var telematics = await db.VehicleTelematics.AsNoTracking().SingleOrDefaultAsync(x => x.VehicleId == trip.VehicleId, ct);
            (double Lat, double Lon, DateTimeOffset At, double? Speed)? position = null;
            if (trip is { CurrentLatitude: { } tLat, CurrentLongitude: { } tLon, LastGpsAt: { } tAt })
            {
                position = (tLat, tLon, tAt, trip.CurrentSpeedKmh);
            }

            if (telematics is { Latitude: { } iLat, Longitude: { } iLon, FixAt: { } iAt } && (position is null || iAt > position.Value.At))
            {
                position = (iLat, iLon, iAt, telematics.SpeedKmh);
            }

            if (position is not { } p)
            {
                continue;
            }

            var stops = await db.TransportStops.Where(x => x.TransportOrderId == trip.TransportOrderId).OrderBy(x => x.Sequence).ToListAsync(ct);
            var stop = stops.FirstOrDefault(x => Watched.Contains(x.Type) && x.Status is not (TransportStopStatus.Completed or TransportStopStatus.Skipped));
            if (stop is null || stop.Latitude == 0 && stop.Longitude == 0)
            {
                continue;
            }

            var meters = GeofenceRules.Meters(p.Lat, p.Lon, stop.Latitude, stop.Longitude);
            var action = GeofenceRules.Decide(stop.Type, stop.Status, meters, p.Speed, now - p.At);
            var last = stops.Where(x => x.Status is not (TransportStopStatus.Completed or TransportStopStatus.Skipped)).All(x => x.Id == stop.Id);

            switch (action)
            {
                case GeofenceAction.Arrive:
                    stop.Status = TransportStopStatus.Arrived;
                    stop.ArrivedAt = p.At;
                    trip.ExecutionState = stop.Type switch
                    {
                        TransportStopType.Loading => TripExecutionState.Loading,
                        TransportStopType.Unloading => TripExecutionState.Unloading,
                        TransportStopType.Border => TripExecutionState.BorderCrossing,
                        _ => TripExecutionState.AtStop,
                    };
                    Audit(db, trip.CompanyId, "Geofence.Arrive", stop.Id, new { stop.Name, stop.City, trip.TripNumber, Meters = Math.Round(meters) });
                    changes++;
                    break;

                case GeofenceAction.Leave when !last:
                    stop.Status = TransportStopStatus.Completed;
                    stop.CompletedAt = p.At;
                    stop.WaitingMinutes = stop.ArrivedAt is { } arrived ? Math.Max(0, (int)(p.At - arrived).TotalMinutes - stop.ServiceMinutes) : 0;
                    trip.ExecutionState = TripExecutionState.InTransit;
                    Audit(db, trip.CompanyId, "Geofence.Leave", stop.Id, new { stop.Name, stop.City, trip.TripNumber, stop.WaitingMinutes });
                    changes++;
                    break;

                case GeofenceAction.Leave when last:
                    var raised = await db.OperationalAlerts.AnyAsync(x => x.TripId == trip.Id && x.Type == "TripNotClosed" && x.Status != "Resolved", ct);
                    if (!raised)
                    {
                        var vehicle = await db.Vehicles.AsNoTracking().SingleAsync(x => x.Id == trip.VehicleId, ct);
                        db.OperationalAlerts.Add(new OperationalAlert
                        {
                            Id = Guid.NewGuid(),
                            CompanyId = trip.CompanyId,
                            Type = "TripNotClosed",
                            Severity = "Warning",
                            Status = "Open",
                            TripId = trip.Id,
                            VehicleId = trip.VehicleId,
                            DriverId = trip.DriverId,
                            Message = $"{vehicle.Registration} je napustio poslednju stanicu ({stop.City ?? stop.Name}), a tura {trip.TripNumber} nije završena. Podsetite vozača da završi stanicu i pošalje dokaz isporuke.",
                            CreatedAt = now,
                            Source = "Geofence",
                        });
                        changes++;
                    }

                    break;
            }
        }

        if (changes > 0)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Geofence: {Changes} stop changes or alerts.", changes);
        }

        return changes;
    }

    // The audit entry of the company (no signed-in user here: the system did it).
    private static void Audit(ProMapCargoDbContext db, Guid companyId, string action, Guid stopId, object value)
        => db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            CreatedAt = DateTimeOffset.UtcNow,
            Action = action,
            EntityType = nameof(TransportStop),
            EntityId = stopId.ToString(),
            NewValueJson = System.Text.Json.JsonSerializer.Serialize(value),
            Source = "Geofence",
        });
}
