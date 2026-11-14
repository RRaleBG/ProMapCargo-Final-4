using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Routing;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Services.Dispatch;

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
