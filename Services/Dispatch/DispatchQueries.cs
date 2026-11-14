using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Dispatch;

/// <summary>Data of /dispatch (Command Center): fleet on the map, active trips, events, fleet status, borders.</summary>
public sealed class DispatchQueries(ProMapCargoDbContext db, ICurrentUserContext current, UserPresenceTracker presence)
{
    /// <summary>Null when the request has no company context.</summary>
    public async Task<object?> OverviewAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid c) return null;

        var dispatchDriverIds = current.IsAdministrator
            ? null
            : await ResolveDispatcherDriverIdsAsync(c, ct).ConfigureAwait(false);
        var dispatchVehicleIds = current.IsAdministrator
            ? null
            : await ResolveDispatcherVehicleIdsAsync(c, dispatchDriverIds, ct).ConfigureAwait(false);

        var vehiclesQuery = db.Vehicles.AsNoTracking().Where(x => x.CompanyId == c && x.Type != VehicleType.Trailer);
        if (dispatchVehicleIds is { Count: > 0 })
        {
            vehiclesQuery = vehiclesQuery.Where(x => dispatchVehicleIds.Contains(x.Id));
        }

        var vehicles = await vehiclesQuery.ToListAsync(ct);
        // Vehicles without a running trip: their newest position (phone or vehicle tracking, last 7 days).
        var vehicleIds = vehicles.Select(x => x.Id).ToList();
        var since = DateTimeOffset.UtcNow.AddDays(-7);
        var lastPositions = await db.VehiclePositionEvents.AsNoTracking()
            .Where(x => x.CompanyId == c && vehicleIds.Contains(x.VehicleId) && x.Timestamp >= since)
            .GroupBy(x => x.VehicleId)
            .Select(g => g.OrderByDescending(x => x.Timestamp).First())
            .ToDictionaryAsync(x => x.VehicleId, ct);
        var drivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == c).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var tripsQuery = db.Trips.AsNoTracking().Where(x => x.CompanyId == c && x.Status != TripStatus.Cancelled);
        if (dispatchVehicleIds is { Count: > 0 })
        {
            tripsQuery = tripsQuery.Where(x => (x.VehicleId != null && dispatchVehicleIds.Contains(x.VehicleId.Value)) || (x.DriverId != null && dispatchDriverIds!.Contains(x.DriverId.Value)));
        }

        var trips = await tripsQuery.ToListAsync(ct);
        var running = trips.Where(x => x.Status is TripStatus.Active or TripStatus.Paused or TripStatus.Planned).ToList();
        var orderIds = running.Select(x => x.TransportOrderId).ToList();
        var stops = await db.TransportStops.AsNoTracking().Where(x => x.CompanyId == c && orderIds.Contains(x.TransportOrderId)).OrderBy(x => x.Sequence).ToListAsync(ct);
        var alerts = await db.OperationalAlerts.AsNoTracking().Where(x => x.CompanyId == c).OrderByDescending(x => x.CreatedAt).Take(50).ToListAsync(ct);
        var borders = await db.BorderCrossings.AsNoTracking()
            .Where(x => x.CompanyId == c && (x.Status == BorderCrossingStatus.Approaching || x.Status == BorderCrossingStatus.Queued || x.Status == BorderCrossingStatus.Inspection))
            .ToListAsync(ct);
        var dispatcherIds = await (from ur in db.UserRoles
                                   join r in db.Roles on ur.RoleId equals r.Id
                                   join u in db.Users on ur.UserId equals u.Id
                                   where u.CompanyId == c && (r.Name == "Dispatcher" || r.Name == "Administrator")
                                   select u.Id).Distinct().ToListAsync(ct);

        string Route(Trip t)
        {
            var own = stops.Where(s => s.TransportOrderId == t.TransportOrderId).ToList();
            return own.Count == 0 ? "" : $"{own[0].City ?? own[0].Name} → {own[^1].City ?? own[^1].Name}";
        }

        var openAlerts = alerts.Where(x => x.Status == "Open").ToList();
        var activeVehicleIds = running.Where(t => t.Status != TripStatus.Planned).Select(t => t.VehicleId).ToHashSet();
        var loadingVehicleIds = running.Where(t => t.ExecutionState is TripExecutionState.Loading or TripExecutionState.Unloading or TripExecutionState.ReadyForDeparture).Select(t => t.VehicleId).ToHashSet();

        return (new
        {
            Kpi = new
            {
                ActiveTrips = running.Count(t => t.Status == TripStatus.Active),
                Dispatchers = dispatcherIds.Count,
                DispatchersOnline = dispatcherIds.Count(presence.IsOnline),
                Vehicles = vehicles.Count,
                Delays = openAlerts.Count(x => x.Type == "Delay"),
                Borders = borders.Count,
                Incidents = openAlerts.Count(x => x.Type == "Incident"),
            },
            Fleet = vehicles.Select(v =>
            {
                var trip = running.FirstOrDefault(t => t.VehicleId == v.Id && t.Status != TripStatus.Planned);
                return new
                {
                    v.Id,
                    v.Registration,
                    Driver = v.CurrentDriverId is { } d && drivers.TryGetValue(d, out var name) ? name : null,
                    Status = v.Status == VehicleStatus.Maintenance ? "maintenance" : trip is null ? "available" : "active",
                    HasAlert = openAlerts.Any(a => a.VehicleId == v.Id),
                    Lat = trip?.CurrentLatitude ?? lastPositions.GetValueOrDefault(v.Id)?.Latitude,
                    Lon = trip?.CurrentLongitude ?? lastPositions.GetValueOrDefault(v.Id)?.Longitude,
                    SpeedKmh = trip?.CurrentSpeedKmh ?? lastPositions.GetValueOrDefault(v.Id)?.SpeedKmh,
                    TripId = trip?.Id,
                    Route = trip is null ? null : Route(trip),
                };
            }),
            Trips = running.OrderByDescending(t => t.Status == TripStatus.Active).ThenBy(t => t.PlannedStartAt).Select(t => new
            {
                t.Id,
                t.TripNumber,
                Vehicle = vehicles.FirstOrDefault(v => v.Id == t.VehicleId)?.Registration,
                Driver = t.DriverId is { } d && drivers.TryGetValue(d, out var name) ? name : null,
                Route = Route(t),
                Status = t.Status.ToString(),
                State = t.ExecutionState.ToString(),
                t.RouteProgressPercent,
                Eta = t.PlannedArrivalAt,
                t.PlannedStartAt,
            }),
            Events = alerts.Take(20).Select(a => new
            {
                a.Id,
                a.Type,
                a.Severity,
                a.Status,
                a.Message,
                a.CreatedAt,
                Vehicle = vehicles.FirstOrDefault(v => v.Id == a.VehicleId)?.Registration,
            }),
            FleetStatus = new
            {
                InTransit = activeVehicleIds.Count - loadingVehicleIds.Count(activeVehicleIds.Contains),
                Loading = loadingVehicleIds.Count,
                Available = vehicles.Count(v => v.Status == VehicleStatus.Active && !activeVehicleIds.Contains(v.Id)),
                Maintenance = vehicles.Count(v => v.Status is VehicleStatus.Maintenance or VehicleStatus.OutOfService),
            },
            Borders = borders.GroupBy(x => new { x.BorderPoint, x.CountryFrom, x.CountryTo }).Select(g => new
            {
                g.Key.BorderPoint,
                g.Key.CountryFrom,
                g.Key.CountryTo,
                Vehicles = g.Count(),
                WaitingMinutes = g.Max(x => x.WaitingMinutes),
            }),
        });
    }
    /// <summary>
    /// The fleet list of /dispatch, from the database: every vehicle (from the forms or an iTrack
    /// link) with its driver and, when tracked, the latest state of vehicle_telematics, else the
    /// newest stored position. Same vehicle scope as the overview. Null without a company.
    /// </summary>
    public async Task<object?> VehiclesAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid c) return null;

        var dispatchVehicleIds = await DispatchVehicleIdsAsync(c, ct).ConfigureAwait(false);
        var vehiclesQuery = db.Vehicles.AsNoTracking().Where(x => x.CompanyId == c && x.Type != VehicleType.Trailer);
        if (dispatchVehicleIds is { Count: > 0 })
        {
            vehiclesQuery = vehiclesQuery.Where(x => dispatchVehicleIds.Contains(x.Id));
        }

        var vehicles = await vehiclesQuery.OrderBy(x => x.Registration).ToListAsync(ct).ConfigureAwait(false);
        var ids = vehicles.Select(x => x.Id).ToList();
        var telematics = await db.VehicleTelematics.AsNoTracking().Where(x => x.CompanyId == c && ids.Contains(x.VehicleId))
            .ToDictionaryAsync(x => x.VehicleId, ct).ConfigureAwait(false);
        var since = DateTimeOffset.UtcNow.AddDays(-7);
        var lastPositions = await db.VehiclePositionEvents.AsNoTracking()
            .Where(x => x.CompanyId == c && ids.Contains(x.VehicleId) && x.Timestamp >= since)
            .GroupBy(x => x.VehicleId)
            .Select(g => g.OrderByDescending(x => x.Timestamp).First())
            .ToDictionaryAsync(x => x.VehicleId, ct).ConfigureAwait(false);
        var driverIds = vehicles.Where(x => x.CurrentDriverId != null).Select(x => x.CurrentDriverId!.Value).ToList();
        var drivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == c && driverIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.FullName, ct).ConfigureAwait(false);
        var now = DateTimeOffset.UtcNow;

        return vehicles.Select(v =>
        {
            var t = telematics.GetValueOrDefault(v.Id);
            var p = lastPositions.GetValueOrDefault(v.Id);
            var fixAt = t?.FixAt ?? p?.Timestamp;
            var speed = t?.FixAt != null ? t.SpeedKmh : p?.SpeedKmh;
            return new
            {
                v.Id,
                v.Registration,
                v.Name,
                Driver = v.CurrentDriverId is Guid d ? drivers.GetValueOrDefault(d) : null,
                Source = t is null ? (p is null ? null : "GPS") : "iTrack",
                // Moving above 3 km/h; no signal when the last fix is older than 30 minutes.
                Motion = fixAt is null || (now - fixAt.Value).TotalMinutes > 30 ? "offline" : speed > 3 ? "moving" : "stopped",
                Maintenance = v.Status == VehicleStatus.Maintenance,
                FixAt = fixAt,
                Latitude = t?.Latitude ?? p?.Latitude,
                Longitude = t?.Longitude ?? p?.Longitude,
                SpeedKmh = speed,
                Bearing = t?.Bearing ?? p?.Bearing,
                Address = t?.Address,
                OdometerKm = t?.OdometerKm ?? v.OdometerKm,
                t?.BatteryVoltage,
                t?.Fuel1Liters,
                t?.Fuel2Liters,
                t?.FuelTotalLiters,
                t?.EngineTemperatureC,
                t?.Description,
            };
        }).ToList();
    }

    /// <summary>The vehicle's path from the stored positions (phone or iTrack), oldest first.</summary>
    public async Task<object?> TrackAsync(Guid vehicleId, int hours, CancellationToken ct)
    {
        if (current.CompanyId is not Guid c) return null;
        var dispatchVehicleIds = await DispatchVehicleIdsAsync(c, ct).ConfigureAwait(false);
        if (dispatchVehicleIds is { Count: > 0 } && !dispatchVehicleIds.Contains(vehicleId)) return Array.Empty<object>();

        var since = DateTimeOffset.UtcNow.AddHours(-Math.Clamp(hours, 1, 72));
        return await db.VehiclePositionEvents.AsNoTracking()
            .Where(x => x.CompanyId == c && x.VehicleId == vehicleId && x.Timestamp >= since)
            .OrderBy(x => x.Timestamp)
            .Select(x => new { Lat = x.Latitude, Lon = x.Longitude, x.SpeedKmh, x.Timestamp })
            .Take(5000)
            .ToListAsync(ct).ConfigureAwait(false);
    }

    private async Task<HashSet<Guid>?> DispatchVehicleIdsAsync(Guid c, CancellationToken ct) =>
        current.IsAdministrator
            ? null
            : await ResolveDispatcherVehicleIdsAsync(c, await ResolveDispatcherDriverIdsAsync(c, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    private async Task<HashSet<Guid>?> ResolveDispatcherDriverIdsAsync(Guid companyId, CancellationToken ct)
    {
        if (!current.IsInRole("Dispatcher") || current.UserId is not Guid userId)
        {
            return null;
        }

        var assignedTripIds = await db.RouteDispatches.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.SentByUserId == userId)
            .Select(x => x.TripId)
            .Distinct()
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (assignedTripIds.Count == 0)
        {
            return [];
        }

        return await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId && assignedTripIds.Contains(x.Id) && x.DriverId != null)
            .Select(x => x.DriverId!.Value)
            .Distinct()
            .ToHashSetAsync(ct)
            .ConfigureAwait(false);
    }

    private async Task<HashSet<Guid>?> ResolveDispatcherVehicleIdsAsync(Guid companyId, HashSet<Guid>? driverIds, CancellationToken ct)
    {
        if (driverIds is null)
        {
            return null;
        }

        var vehicleIds = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.VehicleId != null && x.DriverId != null && driverIds.Contains(x.DriverId.Value))
            .Select(x => x.VehicleId!.Value)
            .Distinct()
            .ToHashSetAsync(ct)
            .ConfigureAwait(false);

        foreach (var currentVehicleId in await db.Drivers.AsNoTracking().Where(x => x.CompanyId == companyId && x.CurrentVehicleId != null && driverIds.Contains(x.Id)).Select(x => x.CurrentVehicleId!.Value).Distinct().ToListAsync(ct).ConfigureAwait(false))
        {
            vehicleIds.Add(currentVehicleId);
        }

        return vehicleIds;
    }
}
