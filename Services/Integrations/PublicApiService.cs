using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Files;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Api.Services.Integrations;

public sealed record PublicOrderSummary(string OrderNumber, string Status, string StatusLabel, DateTimeOffset UpdatedAt);

public sealed record PublicStop(string Place, string Kind, string State, DateTimeOffset? PlannedAt, DateTimeOffset? ArrivedAt, DateTimeOffset? CompletedAt);

public sealed record PublicPosition(double Latitude, double Longitude, string? Text, DateTimeOffset? At);

public sealed record PublicProof(string? RecipientName, DateTimeOffset ConfirmedAt, IReadOnlyList<string> Files);

/// <summary>
/// One order as a customer's system sees it: the same as the customer's tracking page (no
/// driver phone, no price), plus machine-readable status. Status: the TransportOrderStatus name.
/// </summary>
public sealed record PublicOrder(
    string OrderNumber,
    string Customer,
    string Status,
    string StatusLabel,
    bool Delivered,
    IReadOnlyList<PublicStop> Stops,
    PublicPosition? Position,
    DateTimeOffset? Eta,
    string? EtaTo,
    IReadOnlyList<PublicProof> Proofs,
    DateTimeOffset UpdatedAt);

/// <summary>
/// Public API for customers' TMS/ERP (api/public/v1, X-Api-Key): order status, stops, ETA and proof
/// of delivery. A key sees its company's orders, or only one customer's when it is tied to one.
/// </summary>
public sealed class PublicApiService(ProMapCargoDbContext db, OrderTrackingService tracking, FileStorageService files)
{
    public async Task<ApiKey?> AuthenticateAsync(string? key, CancellationToken ct)
    {
        if (!IntegrationRules.LooksLikeKey(key))
        {
            return null;
        }

        var hash = IntegrationRules.Hash(key!);
        var apiKey = await db.ApiKeys.AsNoTracking().SingleOrDefaultAsync(x => x.KeyHash == hash && x.RevokedAt == null, ct);
        if (apiKey is not null && (apiKey.LastUsedAt is null || apiKey.LastUsedAt < DateTimeOffset.UtcNow.AddMinutes(-1)))
        {
            await db.ApiKeys.Where(x => x.Id == apiKey.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastUsedAt, DateTimeOffset.UtcNow), ct);
        }

        return apiKey;
    }

    /// <summary>Orders changed since the time (status, stops or proofs), newest first, at most 200.</summary>
    public async Task<IReadOnlyList<PublicOrderSummary>> OrdersAsync(ApiKey key, DateTimeOffset? since, CancellationToken ct)
    {
        var from = since ?? DateTimeOffset.UtcNow.AddDays(-30);
        var rows = await Scope(key)
            .GroupJoin(db.WebhookOrderStates, o => o.Id, s => s.TransportOrderId, (o, states) => new { o, states })
            .SelectMany(x => x.states.DefaultIfEmpty(), (x, s) => new
            {
                x.o.OrderNumber,
                x.o.Status,
                Changed = s != null && s.UpdatedAt > x.o.UpdatedAt ? s.UpdatedAt : x.o.UpdatedAt,
            })
            .Where(x => x.Changed >= from)
            .OrderByDescending(x => x.Changed)
            .Take(200)
            .ToListAsync(ct);

        return rows.Select(x => new PublicOrderSummary(x.OrderNumber, x.Status.ToString(), OrderLabels.Status(x.Status), x.Changed)).ToList();
    }

    public async Task<PublicOrder?> OrderAsync(ApiKey key, string orderNumber, CancellationToken ct)
    {
        var order = await FindAsync(key, orderNumber, ct);
        if (order is null)
        {
            return null;
        }

        var changed = await db.WebhookOrderStates.AsNoTracking().Where(x => x.TransportOrderId == order.Id).Select(x => (DateTimeOffset?)x.UpdatedAt).SingleOrDefaultAsync(ct);
        return await ToPublicAsync(order, changed, ct);
    }

    /// <summary>The order as webhooks and the API send it.</summary>
    public async Task<PublicOrder> ToPublicAsync(TransportOrder order, DateTimeOffset? changedAt, CancellationToken ct)
    {
        var view = await tracking.BuildViewAsync(order, DateTimeOffset.UtcNow, ct);
        var number = Uri.EscapeDataString(order.OrderNumber);
        return new PublicOrder(
            view.OrderNumber,
            view.Customer,
            order.Status.ToString(),
            view.Status,
            view.Delivered,
            view.Stops.Select(s => new PublicStop(s.Place, s.Kind, s.State, s.PlannedAt, s.ArrivedAt, s.CompletedAt)).ToList(),
            view.Latitude is { } lat && view.Longitude is { } lon ? new PublicPosition(lat, lon, view.PositionText, view.PositionAt) : null,
            view.Eta,
            view.EtaTo,
            view.Proofs.Select(p => new PublicProof(p.RecipientName, p.ConfirmedAt,
                p.FileIds.Select(id => $"/api/public/v1/orders/{number}/proofs/{id}").ToList())).ToList(),
            changedAt is { } c && c > order.UpdatedAt ? c : order.UpdatedAt);
    }

    /// <summary>A proof photo or signature of the order.</summary>
    public async Task<(StoredFile File, string Path)?> ProofFileAsync(ApiKey key, string orderNumber, Guid fileId, CancellationToken ct)
    {
        var order = await FindAsync(key, orderNumber, ct);
        if (order is null)
        {
            return null;
        }

        var references = await db.DeliveryConfirmations.AsNoTracking()
            .Where(x => x.TransportOrderId == order.Id)
            .Select(x => new { x.SignatureReference, x.DocumentReference })
            .ToListAsync(ct);
        if (!references.Any(r => DriverApp.DriverAppService.ProofFileIds(r.SignatureReference).Contains(fileId)
                                 || DriverApp.DriverAppService.ProofFileIds(r.DocumentReference).Contains(fileId)))
        {
            return null;
        }

        var file = await db.StoredFiles.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == key.CompanyId && x.Id == fileId, ct);
        var path = file is null ? null : files.FullPath(file);
        return file is not null && path is not null && File.Exists(path) ? (file, path) : null;
    }

    private IQueryable<TransportOrder> Scope(ApiKey key)
        => db.TransportOrders.AsNoTracking()
            .Where(o => o.CompanyId == key.CompanyId && o.Status != TransportOrderStatus.Draft)
            .Where(o => key.CustomerId == null || o.CustomerId == key.CustomerId);

    private Task<TransportOrder?> FindAsync(ApiKey key, string orderNumber, CancellationToken ct)
    {
        var number = orderNumber?.Trim() ?? "";
        return number.Length is 0 or > 100
            ? Task.FromResult<TransportOrder?>(null)
            : Scope(key).FirstOrDefaultAsync(o => o.OrderNumber == number, ct);
    }
}
