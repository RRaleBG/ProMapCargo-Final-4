using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Services.Dispatch;

/// <summary>Operational alerts: status changes, resolve, open count and the list (feed with vehicle/driver/trip: AlertQueries).</summary>
public interface IAlertService
{
    Task<object> SetStatusAsync(Guid id, AlertStatusRequest request, CancellationToken ct);

    Task<object> ResolveAsync(Guid id, CancellationToken ct);

    Task<object> CountAsync(CancellationToken ct);

    Task<object> ListAsync(bool summary = false, CancellationToken ct = default);
}

public sealed class AlertService(ProMapCargoDbContext db, ICurrentUserContext current, AuditWriter audit) : IAlertService
{
    public const int DefaultSnoozeHours = 4;

    /// <summary>Snoozed alerts whose time is up are open again (checked whenever alerts are read or counted).</summary>
    public static Task<int> ReopenExpiredAsync(ProMapCargoDbContext db, Guid companyId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        return db.OperationalAlerts
            .Where(x => x.CompanyId == companyId && x.Status == "Snoozed" && x.SnoozedUntil != null && x.SnoozedUntil <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Open").SetProperty(x => x.SnoozedUntil, (DateTimeOffset?)null), ct);
    }

    public async Task<object> SetStatusAsync(Guid id, AlertStatusRequest request, CancellationToken ct)
    {
        var companyId = current.CompanyId ?? throw new UnauthorizedAccessException();
        if (request.Status is not ("Open" or "Acknowledged" or "Snoozed" or "Resolved"))
            throw new ValidationException("Status upozorenja nije ispravan.");

        var alert = await db.OperationalAlerts.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == id, ct);
        if (alert is null)
            throw new NotFoundException("NotFound", "Nije pronađeno.");

        var old = alert.Status;
        alert.Status = request.Status;
        alert.ResolvedAt = request.Status == "Resolved" ? DateTimeOffset.UtcNow : null;
        // "Odloži" always has an end: 4 hours unless asked otherwise, at most 3 days.
        alert.SnoozedUntil = request.Status == "Snoozed"
            ? DateTimeOffset.UtcNow.AddHours(Math.Clamp(request.Hours ?? DefaultSnoozeHours, 1, 72))
            : null;
        audit.Add("Alert." + request.Status, "OperationalAlert", alert.Id, new { alert.Type, Status = alert.Status, alert.SnoozedUntil }, new { Status = old });
        await db.SaveChangesAsync(ct);
        return new { alert.Id, alert.Status, alert.ResolvedAt };
    }

    public async Task<object> ResolveAsync(Guid id, CancellationToken ct)
    {
        var companyId = current.CompanyId ?? throw new UnauthorizedAccessException();

        var alert = await db.OperationalAlerts.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == id, ct);
        if (alert is null)
            throw new NotFoundException("NotFound", "Nije pronađeno.");

        if (alert.Status != "Resolved")
        {
            alert.Status = "Resolved";
            alert.ResolvedAt = DateTimeOffset.UtcNow;
            audit.Add("Alert.Resolve", "OperationalAlert", alert.Id, new { alert.Type, alert.Message });
            await db.SaveChangesAsync(ct);
        }

        return new { alert.Id, alert.Status, alert.ResolvedAt };
    }

    public async Task<object> CountAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId)
            return new { count = 0 }; // no company: an empty count, not an error

        await ReopenExpiredAsync(db, companyId, ct);
        var count = await db.OperationalAlerts
            .AsNoTracking()
            .Where(x =>
                x.CompanyId == companyId &&
                x.Status == "Open")
            .CountAsync(ct);

        if (FinanceAccess.IsStaff(current))
            count += await FinanceAccess.Costs(db, current)
                .CountAsync(x => x.Status == Models.TransportCostStatus.Pending, ct);

        return new { count };
    }

    public async Task<object> ListAsync(bool summary = false, CancellationToken ct = default)
    {
        if (current.CompanyId is not Guid companyId)
            return new List<object>(); // no company: an empty list, not an error

        await ReopenExpiredAsync(db, companyId, ct);
        var query = db.OperationalAlerts
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId);

        var result = await query.OrderByDescending(x => x.CreatedAt).Take(summary ? 100 : 500).ToListAsync(ct);
        if (FinanceAccess.IsStaff(current))
        {
            var pending = await FinanceAccess.Costs(db, current).AsNoTracking()
                .Where(x => x.Status == Models.TransportCostStatus.Pending).ToListAsync(ct);
            result = result.Concat(pending.Select(PendingExpenseAlerts.FromCost))
                .OrderByDescending(x => x.CreatedAt).ToList();
        }
        if (summary)
            return result.Select(x => new { x.Id, x.Type, x.Severity, x.Status, x.TripId, x.VehicleId,
                x.DriverId, x.Message, x.CreatedAt, x.ResolvedAt, x.Source }).ToList();

        return result;
    }
}

/// <summary>Hours: only for "Snoozed" (1-72, default 4).</summary>
public sealed record AlertStatusRequest(string Status, int? Hours = null);
