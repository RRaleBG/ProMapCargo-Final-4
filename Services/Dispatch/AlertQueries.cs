using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Dispatch;

/// <summary>Data of the alert center (/alerts): alerts with the vehicle, driver and trip they concern.</summary>
public sealed class AlertQueries(ProMapCargoDbContext db, ICurrentUserContext current)
{
    /// <summary>The page and the feed show the newest alerts, at most this many.</summary>
    public const int Limit = 500;

    /// <summary>The page /alerts, rendered by the server (AlertBoardBuilder).</summary>
    public async Task<AlertBoard> BoardAsync(CancellationToken ct)
    {
        var companyId = current.CompanyId ?? throw new UnauthorizedAccessException();
        return AlertBoardBuilder.Build(await LoadAsync(companyId, ct), DateTimeOffset.UtcNow);
    }

    /// <summary>The JSON of GET /api/alerts/feed. Null when the request has no company context.</summary>
    public async Task<object?> FeedAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId)
            return null;

        var (alerts, vehicles, drivers, trips) = await LoadAsync(companyId, ct);

        return (alerts.Select(x => new
        {
            x.Id,
            x.Type,
            x.Severity,
            x.Status,
            x.Message,
            x.Source,
            x.CreatedAt,
            x.ResolvedAt,
            x.MetadataJson,
            Vehicle = x.VehicleId is { } v && vehicles.TryGetValue(v, out var registration) ? registration : null,
            Driver = x.DriverId is { } d && drivers.TryGetValue(d, out var name) ? name : null,
            Trip = x.TripId is { } t && trips.TryGetValue(t, out var trip) ? trip.TripNumber : null,
            Latitude = x.TripId is { } t2 && trips.TryGetValue(t2, out var position) ? position.CurrentLatitude : null,
            Longitude = x.TripId is { } t3 && trips.TryGetValue(t3, out var position2) ? position2.CurrentLongitude : null,
        }));
    }

    private async Task<AlertBoardData> LoadAsync(Guid companyId, CancellationToken ct)
    {
        await AlertService.ReopenExpiredAsync(db, companyId, ct);
        // The newest alerts, plus every one that is not resolved yet: the bell counts all open
        // alerts, so the page must never leave an open one out because it is older than the limit.
        var newest = await db.OperationalAlerts.AsNoTracking().Where(x => x.CompanyId == companyId).OrderByDescending(x => x.CreatedAt).Take(Limit).ToListAsync(ct);
        var unresolved = await db.OperationalAlerts.AsNoTracking().Where(x => x.CompanyId == companyId && x.Status != "Resolved").ToListAsync(ct);
        var alerts = newest.Concat(unresolved).DistinctBy(x => x.Id).OrderByDescending(x => x.CreatedAt).ToList();
        if (FinanceAccess.IsStaff(current))
        {
            var pending = await FinanceAccess.Costs(db, current).AsNoTracking()
                .Where(x => x.Status == TransportCostStatus.Pending).ToListAsync(ct);
            alerts = alerts.Concat(pending.Select(PendingExpenseAlerts.FromCost))
                .OrderByDescending(x => x.CreatedAt).ToList();
        }
        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == companyId).ToDictionaryAsync(x => x.Id, x => x.Registration, ct);
        var drivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == companyId).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var trips = await db.Trips.AsNoTracking().Where(x => x.CompanyId == companyId).ToDictionaryAsync(x => x.Id, x => new AlertTrip(x.TripNumber, x.CurrentLatitude, x.CurrentLongitude), ct);
        return new AlertBoardData(alerts, vehicles, drivers, trips);
    }
}
