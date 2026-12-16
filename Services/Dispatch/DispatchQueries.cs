using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Dispatch;

/// <summary>Data of the dispatch page (fleet live map, vehicles, trips, alerts) and the phone's fleet map.</summary>
public sealed class DispatchQueries(ProMapCargoDbContext db, ICurrentUserContext current, UserPresenceTracker presence, IMemoryCache cache)
{
    /// <summary>
    /// The dispatch page: counters, every company vehicle with its newest position, tracking
    /// values and sensors, all company drivers and running trips. Null without a company.
    /// </summary>
    public async Task<DispatchBoard?> BoardAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid c) return null;

        var vehicles = await db.Vehicles.AsNoTracking()
            .Where(x => x.CompanyId == c && x.Type != VehicleType.Trailer)
            .OrderBy(x => x.Registration)
            .ToListAsync(ct).ConfigureAwait(false);
        var ids = vehicles.Select(x => x.Id).ToList();
        var telematics = await db.VehicleTelematics.AsNoTracking().Where(x => x.CompanyId == c && ids.Contains(x.VehicleId))
            .ToDictionaryAsync(x => x.VehicleId, ct).ConfigureAwait(false);
        var since = DateTimeOffset.UtcNow.AddDays(-7);
        var lastPositions = await db.VehiclePositionEvents.AsNoTracking()
            .Where(x => x.CompanyId == c && ids.Contains(x.VehicleId) && x.Timestamp >= since)
            .GroupBy(x => x.VehicleId)
            .Select(g => g.OrderByDescending(x => x.Timestamp).First())
            .ToDictionaryAsync(x => x.VehicleId, ct).ConfigureAwait(false);
        var drivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == c)
            .ToDictionaryAsync(x => x.Id, ct).ConfigureAwait(false);

        var running = await db.Trips.AsNoTracking().Where(x => x.CompanyId == c &&
            (x.Status == TripStatus.Active || x.Status == TripStatus.Paused || x.Status == TripStatus.Planned))
            .ToListAsync(ct).ConfigureAwait(false);
        var orderIds = running.Select(x => x.TransportOrderId).ToList();
        var stops = await db.TransportStops.AsNoTracking().Where(x => x.CompanyId == c && orderIds.Contains(x.TransportOrderId))
            .OrderBy(x => x.Sequence).ToListAsync(ct).ConfigureAwait(false);
        var openAlerts = await db.OperationalAlerts.AsNoTracking().Where(x => x.CompanyId == c && x.Status == "Open")
            .OrderByDescending(x => x.CreatedAt).Take(50).ToListAsync(ct).ConfigureAwait(false);
        var borders = await db.BorderCrossings.AsNoTracking()
            .CountAsync(x => x.CompanyId == c && (x.Status == BorderCrossingStatus.Approaching || x.Status == BorderCrossingStatus.Queued || x.Status == BorderCrossingStatus.Inspection), ct)
            .ConfigureAwait(false);
        var dispatcherIds = await (from ur in db.UserRoles
                                   join r in db.Roles on ur.RoleId equals r.Id
                                   join u in db.Users on ur.UserId equals u.Id
                                   where u.CompanyId == c && (r.Name == "Dispatcher" || r.Name == "Administrator")
                                   select u.Id).Distinct().ToListAsync(ct).ConfigureAwait(false);

        string? Registration(Guid? id) => id is Guid v ? vehicles.FirstOrDefault(x => x.Id == v)?.Registration : null;
        string? DriverName(Guid? id) => id is Guid d && drivers.TryGetValue(d, out var driver) ? driver.FullName : null;

        DispatchTrip MapTrip(Trip t)
        {
            var own = stops.Where(s => s.TransportOrderId == t.TransportOrderId).ToList();
            var next = own.FirstOrDefault(s => s.Status is not (TransportStopStatus.Completed or TransportStopStatus.Skipped));
            return new DispatchTrip(
                t.Id,
                t.TripNumber,
                t.Status.ToString(),
                t.ExecutionState.ToString(),
                Registration(t.VehicleId),
                DriverName(t.DriverId),
                own.Count == 0 ? "" : $"{own[0].City ?? own[0].Name} → {own[^1].City ?? own[^1].Name}",
                t.RouteProgressPercent,
                t.RouteRemainingMeters,
                t.PlannedStartAt,
                t.PlannedArrivalAt,
                next is null ? null : string.Join(", ", new[] { next.Name, next.City }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct()),
                next?.PlannedAt,
                t.LastGpsAt);
        }

        var trips = running
            .OrderBy(t => t.Status == TripStatus.Active ? 0 : t.Status == TripStatus.Paused ? 1 : 2)
            .ThenBy(t => t.PlannedStartAt)
            .Select(MapTrip)
            .ToList();
        var now = DateTimeOffset.UtcNow;

        var rows = vehicles.Select(v =>
        {
            var t = telematics.GetValueOrDefault(v.Id);
            var p = lastPositions.GetValueOrDefault(v.Id);
            // The truck's own tracking (iTrack) is where the truck is; the driver's phone may be
            // elsewhere (at home, in another car). The phone's fix is used only when the vehicle
            // has no tracking or its tracking has been silent for 30 minutes.
            var trackingAlive = t?.FixAt is { } trackedAt && (now - trackedAt).TotalMinutes <= 30;
            var usePhone = p is not null && p.Source != PositionSource.Telematics && !trackingAlive && (t?.FixAt is null || p.Timestamp > t.FixAt);
            var fixAt = usePhone ? p!.Timestamp : t?.FixAt;
            var speed = usePhone ? p!.SpeedKmh : t?.SpeedKmh;
            var trip = running.Where(x => x.VehicleId == v.Id && x.Status != TripStatus.Planned).Select(MapTrip).FirstOrDefault()
                       ?? trips.FirstOrDefault(x => x.Vehicle == v.Registration);
            var driverId = v.CurrentDriverId ?? running.FirstOrDefault(x => x.VehicleId == v.Id)?.DriverId;
            var driver = driverId is Guid id ? drivers.GetValueOrDefault(id) : null;

            return new DispatchVehicle(
                v.Id,
                v.Registration,
                v.Name,
                driver?.FullName,
                usePhone ? "GPS" : t?.FixAt is not null ? "iTrack" : null,
                fixAt is null || (now - fixAt.Value).TotalMinutes > 30 ? "offline" : speed > 3 ? "moving" : "stopped",
                v.Status == VehicleStatus.Maintenance,
                fixAt,
                usePhone ? p!.Latitude : t?.Latitude,
                usePhone ? p!.Longitude : t?.Longitude,
                speed,
                usePhone ? p!.Bearing : t?.Bearing,
                usePhone ? null : t?.Address,
                t?.OdometerKm ?? v.OdometerKm,
                t?.BatteryVoltage,
                t?.Fuel1Liters,
                t?.Fuel2Liters,
                t?.FuelTotalLiters,
                t?.EngineTemperatureC,
                t?.Description,
                driver?.Id,
                driver?.Phone,
                t?.ExternalName,
                t?.UpdatedAt,
                ParseSensors(t?.MeasuresJson),
                trip,
                openAlerts.Count(a => a.VehicleId == v.Id));
        }).ToList();

        return new DispatchBoard(
            new DispatchKpi(
                rows.Count,
                rows.Count(x => x.Motion == "moving"),
                rows.Count(x => x.Motion == "stopped"),
                rows.Count(x => x.Motion == "offline"),
                running.Count(x => x.Status is TripStatus.Active or TripStatus.Paused),
                running.Count(x => x.Status == TripStatus.Planned),
                openAlerts.Count,
                openAlerts.Count(x => x.Type == "Delay"),
                openAlerts.Count(x => x.Type == "Incident"),
                borders,
                dispatcherIds.Count,
                dispatcherIds.Count(presence.IsOnline)),
            rows,
            trips,
            openAlerts.Take(20).Select(a => new DispatchAlert(a.Id, a.Type, a.Severity, a.Message, a.CreatedAt, Registration(a.VehicleId), a.VehicleId)).ToList(),
            now);
    }

    /// <summary>Every sensor of the tracking link ([{ name, value, at }]); empty when there is none.</summary>
    private static IReadOnlyList<DispatchSensor> ParseSensors(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            return document.RootElement.EnumerateArray()
                .Select(item => new DispatchSensor(
                    item.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "",
                    item.TryGetProperty("value", out var value) ? value.ToString() : "",
                    item.TryGetProperty("at", out var at) && at.ValueKind == System.Text.Json.JsonValueKind.String && DateTimeOffset.TryParse(at.GetString(), out var parsed) ? parsed : null))
                .Where(x => x.Name.Length > 0)
                .ToList();
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    /// <summary>The fleet list for the phone's fleet map (api/dispatch/vehicles): the board's vehicles.</summary>
    public async Task<IReadOnlyList<DispatchVehicle>?> VehiclesAsync(CancellationToken ct)
        => (await BoardAsync(ct).ConfigureAwait(false))?.Vehicles;
    /// <summary>
    /// Driving and rest time of a vehicle by EU 561/2006 (<see cref="ProMapCargo.OfflineRouting.DrivingRules"/>),
    /// from its stored positions of the last 15 days: the tracking when it reported, else the phone.
    /// An estimate from movement, not the tachograph. Kept for a minute (the page asks every 15 s).
    /// </summary>
    public async Task<ProMapCargo.OfflineRouting.DrivingStatus?> DrivingAsync(Guid vehicleId, CancellationToken ct)
    {
        if (current.CompanyId is not Guid c) return null;
        return await cache.GetOrCreateAsync($"dispatch:driving:{c}:{vehicleId}", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1);
            var since = DateTimeOffset.UtcNow.AddDays(-15);
            var telematics = await db.VehiclePositionEvents.AsNoTracking()
                .AnyAsync(x => x.CompanyId == c && x.VehicleId == vehicleId && x.Timestamp >= since && x.Source == PositionSource.Telematics, ct).ConfigureAwait(false);
            var fixes = await db.VehiclePositionEvents.AsNoTracking()
                .Where(x => x.CompanyId == c && x.VehicleId == vehicleId && x.Timestamp >= since)
                .Where(x => telematics ? x.Source == PositionSource.Telematics : x.Source != PositionSource.Telematics)
                .OrderBy(x => x.Timestamp)
                .Select(x => new { x.Timestamp, x.SpeedKmh })
                .ToListAsync(ct).ConfigureAwait(false);
            if (fixes.Count == 0) return null;
            // Tracking reports every ~20 s while driving, the phone every 10 s: 5 min without a fix is a gap.
            var periods = ProMapCargo.OfflineRouting.DrivingRules.PeriodsFromFixes(fixes.Select(x => (x.Timestamp, x.SpeedKmh)), TimeSpan.FromMinutes(5));
            return ProMapCargo.OfflineRouting.DrivingRules.Evaluate(periods, DateTimeOffset.UtcNow, ProMapCargo.Api.Infrastructure.Web.DisplayFormat.TimeZone);
        }).ConfigureAwait(false);
    }

    /// <summary>The vehicle's path from the stored positions (phone or iTrack), oldest first.</summary>
    public async Task<object?> TrackAsync(Guid vehicleId, int hours, CancellationToken ct)
    {
        if (current.CompanyId is not Guid c) return null;

        var since = DateTimeOffset.UtcNow.AddHours(-Math.Clamp(hours, 1, 72));
        // One source per path: the vehicle's tracking when it reported in the window, else the
        // driver's phone (two sources together zig-zag between truck and phone).
        var source = await db.VehiclePositionEvents.AsNoTracking()
            .AnyAsync(x => x.CompanyId == c && x.VehicleId == vehicleId && x.Timestamp >= since && x.Source == PositionSource.Telematics, ct).ConfigureAwait(false)
            ? PositionSource.Telematics
            : (PositionSource?)null;
        return await db.VehiclePositionEvents.AsNoTracking()
            .Where(x => x.CompanyId == c && x.VehicleId == vehicleId && x.Timestamp >= since)
            .Where(x => source == null ? x.Source != PositionSource.Telematics : x.Source == source)
            .OrderBy(x => x.Timestamp)
            .Select(x => new { Lat = x.Latitude, Lon = x.Longitude, x.SpeedKmh, x.Timestamp })
            .Take(5000)
            .ToListAsync(ct).ConfigureAwait(false);
    }
}
