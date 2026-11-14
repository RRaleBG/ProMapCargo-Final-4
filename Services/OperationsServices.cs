using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Routing;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Services;

// Smaller areas behind the API controllers: each interface is what one controller needs.

/// <summary>Waiting events, border crossings and raw cost entries (api/operations).</summary>
public interface IOperationsService
{
    Task<List<WaitingEvent>> WaitingAsync(CancellationToken ct);

    Task<List<BorderCrossing>> BordersAsync(CancellationToken ct);

    Task<List<TransportCost>> CostsAsync(CancellationToken ct);

    Task<WaitingEvent> AddWaitingAsync(WaitingEvent item, CancellationToken ct);

    Task<TransportCost> AddCostAsync(TransportCost item, CancellationToken ct);
}

public sealed class OperationsService(ProMapCargoDbContext db, ICurrentUserContext current) : IOperationsService
{
    private Guid CompanyId => current.CompanyId ?? throw new UnauthorizedAccessException();

    public Task<List<WaitingEvent>> WaitingAsync(CancellationToken ct)
    {
        var c = CompanyId;
        return db.WaitingEvents.AsNoTracking().Where(x => x.CompanyId == c).OrderByDescending(x => x.StartedAt).Take(500).ToListAsync(ct);
    }

    public Task<List<BorderCrossing>> BordersAsync(CancellationToken ct)
    {
        var c = CompanyId;
        return db.BorderCrossings.AsNoTracking().Where(x => x.CompanyId == c).OrderByDescending(x => x.EnteredAt).Take(500).ToListAsync(ct);
    }

    public Task<List<TransportCost>> CostsAsync(CancellationToken ct)
    {
        var c = CompanyId;
        return db.TransportCosts.AsNoTracking().Where(x => x.CompanyId == c).OrderByDescending(x => x.CreatedAt).Take(500).ToListAsync(ct);
    }

    public async Task<WaitingEvent> AddWaitingAsync(WaitingEvent item, CancellationToken ct)
    {
        item.Id = Guid.NewGuid();
        item.CompanyId = CompanyId;
        if (item.StartedAt == default) item.StartedAt = DateTimeOffset.UtcNow;
        await RequireOwnReferencesAsync(item.CompanyId, item.TripId, item.VehicleId, item.DriverId, ct);
        db.WaitingEvents.Add(item);
        await db.SaveChangesAsync(ct);
        return item;
    }

    public async Task<TransportCost> AddCostAsync(TransportCost item, CancellationToken ct)
    {
        item.Id = Guid.NewGuid();
        item.CompanyId = CompanyId;
        item.Amount = item.Quantity * item.UnitPrice;
        // The body is the entity itself: what only the server decides is set here, so a client
        // cannot post an already approved cost or one in someone else's name.
        item.Status = TransportCostStatus.Pending;
        item.CreatedAt = DateTimeOffset.UtcNow;
        item.CreatedByUserId = current.UserId;
        item.ReceiptFileId = null;
        await RequireOwnReferencesAsync(item.CompanyId, item.TripId, item.VehicleId, item.DriverId, ct);
        db.TransportCosts.Add(item);
        await db.SaveChangesAsync(ct);
        return item;
    }

    private async Task RequireOwnReferencesAsync(Guid c, Guid? tripId, Guid? vehicleId, Guid? driverId, CancellationToken ct)
    {
        if ((tripId is { } t && !await db.Trips.AnyAsync(x => x.CompanyId == c && x.Id == t, ct)) ||
            (vehicleId is { } v && !await db.Vehicles.AnyAsync(x => x.CompanyId == c && x.Id == v, ct)) ||
            (driverId is { } d && !await db.Drivers.AnyAsync(x => x.CompanyId == c && x.Id == d, ct)))
        {
            throw new ValidationException("Tura, vozilo ili vozač ne pripadaju firmi.");
        }
    }
}

/// <summary>Decisions on change requests (/moderation); nothing is applied to routes or roads.</summary>
public interface IModerationService
{
    Task<object> DecideAsync(Guid id, string status, string? note, string? decidedByName, CancellationToken ct);
}

public sealed class ModerationService(ProMapCargoDbContext db, ICurrentUserContext current, AuditWriter audit) : IModerationService
{
    public async Task<object> DecideAsync(Guid id, string status, string? note, string? decidedByName, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        if (status is not ("approved" or "rejected" or "changes"))
            throw new ValidationException("Odluka mora biti odobreno, odbijeno ili traži izmene.");
        if (status is "rejected" or "changes" && string.IsNullOrWhiteSpace(note))
            throw new ValidationException("Unesite obrazloženje odluke.");

        var item = await db.ModerationRequests.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == id, ct)
                   ?? throw new NotFoundException("NotFound", "Zahtev nije pronađen.");
        if (item.Status != "pending")
            throw new ConflictException("Conflict", "O zahtevu je već odlučeno.");

        item.Status = status;
        item.DecidedAt = DateTimeOffset.UtcNow;
        item.DecidedByUserId = current.UserId;
        item.DecidedByName = decidedByName;
        item.DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        audit.Add(status switch { "approved" => "Moderation.Approve", "rejected" => "Moderation.Reject", _ => "Moderation.RequestChanges" }, "ModerationRequest", item.Id, new { item.Number, item.Status, item.DecisionNote });
        await db.SaveChangesAsync(ct);
        return new { item.Id, item.Status };
    }
}

/// <summary>Errors reported by the phones, kept in the audit log (Action "Mobile.Error").</summary>
public interface IMobileErrorService
{
    Task<int> RecordAsync(IReadOnlyList<MobileErrorReport> reports, string? ipAddress, CancellationToken ct);
}

public sealed class MobileErrorService(ProMapCargoDbContext db, ICurrentUserContext current) : IMobileErrorService
{
    public const string AuditAction = "Mobile.Error";
    private const int MaxReportsPerRequest = 50;

    public async Task<int> RecordAsync(IReadOnlyList<MobileErrorReport> reports, string? ipAddress, CancellationToken ct)
    {
        if (reports is not { Count: > 0 })
        {
            throw new ValidationException("Nema izveštaja.");
        }

        foreach (var report in reports.Take(MaxReportsPerRequest))
        {
            var clean = report with
            {
                DeviceId = Cut(report.DeviceId, 80) ?? "nepoznat",
                Device = Cut(report.Device, 120),
                OsVersion = Cut(report.OsVersion, 40),
                AppVersion = Cut(report.AppVersion, 40),
                Kind = Cut(report.Kind, 20) ?? "error",
                Screen = Cut(report.Screen, 120),
                Message = Cut(report.Message, 1000) ?? "(bez poruke)",
                Details = Cut(report.Details, 8000),
            };

            db.AuditLogs.Add(new AuditLog
            {
                Id = Guid.NewGuid(),
                CompanyId = current.CompanyId ?? Guid.Empty,
                UserId = current.UserId,
                CreatedAt = clean.OccurredAt is { } at && at < DateTimeOffset.UtcNow.AddMinutes(5) ? at : DateTimeOffset.UtcNow,
                Action = AuditAction,
                EntityType = "MobileDevice",
                EntityId = clean.DeviceId!,
                NewValueJson = JsonSerializer.Serialize(clean),
                IpAddress = ipAddress,
                Source = "Mobile",
            });
        }

        await db.SaveChangesAsync(ct);
        return Math.Min(reports.Count, MaxReportsPerRequest);
    }

    private static string? Cut(string? value, int max)
        => string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value.Trim() : value[..max];
}

/// <summary>One error from a phone.</summary>
public sealed record MobileErrorReport(
    string? DeviceId,
    string? Device,
    string? OsVersion,
    string? AppVersion,
    string? Kind,
    string? Screen,
    string? Message,
    string? Details,
    DateTimeOffset? OccurredAt);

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

/// <summary>Uploaded receipts and documents, only within the user's company.</summary>
public interface IStoredFileService
{
    Task<(StoredFile File, string Path)> FindAsync(Guid id, CancellationToken ct);
}

public sealed class StoredFileService(ProMapCargoDbContext db, ICurrentUserContext current, FileStorageService files) : IStoredFileService
{
    public async Task<(StoredFile File, string Path)> FindAsync(Guid id, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var file = await db.StoredFiles.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == id, ct);
        var path = file is null ? null : files.FullPath(file);
        return file is not null && File.Exists(path)
            ? (file, path)
            : throw new NotFoundException("NotFound", "Fajl nije pronađen.");
    }
}

/// <summary>Administrator's manual road restrictions (api/admin/restrictions).</summary>
public interface IRestrictionAdminService
{
    Task<long> CountAsync(CancellationToken ct);

    Task<RoadRestriction> AddAsync(RoadRestriction restriction, CancellationToken ct);
}

public sealed class RestrictionAdminService(ProMapCargoDbContext db) : IRestrictionAdminService
{
    public Task<long> CountAsync(CancellationToken ct) => db.RoadRestrictions.LongCountAsync(ct);

    public async Task<RoadRestriction> AddAsync(RoadRestriction restriction, CancellationToken ct)
    {
        if (restriction.Geometry is null)
        {
            throw new ValidationException("Geometry je obavezna.");
        }

        restriction.Geometry.SRID = 4326;
        db.RoadRestrictions.Add(restriction);
        await db.SaveChangesAsync(ct);
        return restriction;
    }
}
