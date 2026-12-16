using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Files;

namespace ProMapCargo.Api.Services.Transport;

public sealed record TrackingStop(string Place, string Kind, string State, DateTimeOffset? PlannedAt, DateTimeOffset? ArrivedAt, DateTimeOffset? CompletedAt);

public sealed record TrackingProof(string? RecipientName, DateTimeOffset ConfirmedAt, IReadOnlyList<Guid> FileIds);

/// <summary>What the customer sees on /t/{token}: no driver phone, no price, no other orders.</summary>
public sealed record TrackingView(
    string Company,
    string? CompanyPhone,
    string OrderNumber,
    string Customer,
    string Status,
    bool Delivered,
    IReadOnlyList<TrackingStop> Stops,
    double? Latitude,
    double? Longitude,
    string? PositionText,
    DateTimeOffset? PositionAt,
    DateTimeOffset? Eta,
    string? EtaTo,
    IReadOnlyList<TrackingProof> Proofs,
    DateTimeOffset ExpiresAt);

/// <summary>
/// Tracking link for the customer (W5): a dispatcher makes one per order (valid 14 days by
/// default, revocable); the customer opens /t/{token} without signing in and sees the order's
/// status, stops, the vehicle's last position (only while the order is on the road), the
/// estimated arrival and the proof of delivery.
/// </summary>
public sealed class OrderTrackingService(ProMapCargoDbContext db, ICurrentUserContext current, AuditWriter audit, FileStorageService files)
{
    public const int DefaultDays = 14;
    private const double EtaSpeedKmh = 65;

    // ---- Dispatcher side ----

    public async Task<OrderTrackingLink?> ActiveLinkAsync(Guid orderId, CancellationToken ct)
    {
        var companyId = RequireCompany();
        var now = DateTimeOffset.UtcNow;
        return await db.OrderTrackingLinks.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.TransportOrderId == orderId && x.RevokedAt == null && x.ExpiresAt > now)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<OrderTrackingLink> CreateAsync(Guid orderId, int days, CancellationToken ct)
    {
        var companyId = RequireCompany();
        if (!await db.TransportOrders.AnyAsync(x => x.CompanyId == companyId && x.Id == orderId, ct))
        {
            throw new NotFoundException("NotFound", "Nalog nije pronađen.");
        }

        if (await ActiveLinkAsync(orderId, ct) is { } existing)
        {
            return existing;
        }

        var link = new OrderTrackingLink
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            TransportOrderId = orderId,
            Token = NewToken(),
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(Math.Clamp(days, 1, 90)),
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedByUserId = current.UserId,
        };
        db.OrderTrackingLinks.Add(link);
        audit.Add("Order.TrackingLink", nameof(TransportOrder), orderId, new { link.ExpiresAt });
        await db.SaveChangesAsync(ct);
        return link;
    }

    public async Task RevokeAsync(Guid orderId, CancellationToken ct)
    {
        var companyId = RequireCompany();
        var links = await db.OrderTrackingLinks.Where(x => x.CompanyId == companyId && x.TransportOrderId == orderId && x.RevokedAt == null).ToListAsync(ct);
        foreach (var link in links)
        {
            link.RevokedAt = DateTimeOffset.UtcNow;
        }

        audit.Add("Order.TrackingLinkRevoked", nameof(TransportOrder), orderId, new { Links = links.Count });
        await db.SaveChangesAsync(ct);
    }

    // ---- Customer side (no sign-in) ----

    public async Task<TrackingView?> ViewAsync(string token, CancellationToken ct)
    {
        if (await FindAsync(token, ct) is not { } link)
        {
            return null;
        }

        await db.OrderTrackingLinks.Where(x => x.Id == link.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Views, x => x.Views + 1).SetProperty(x => x.LastViewedAt, DateTimeOffset.UtcNow), ct);

        var order = await db.TransportOrders.AsNoTracking().SingleAsync(x => x.Id == link.TransportOrderId, ct);
        return await BuildViewAsync(order, link.ExpiresAt, ct);
    }

    /// <summary>
    /// The customer's view of an order: the tracking page and the public API (PublicApiService) show
    /// the same thing. ExpiresAt: when the link ends (the API passes its own horizon).
    /// </summary>
    public async Task<TrackingView> BuildViewAsync(TransportOrder order, DateTimeOffset expiresAt, CancellationToken ct)
    {
        var company = await db.Companies.AsNoTracking().SingleAsync(x => x.Id == order.CompanyId, ct);
        var stops = await db.TransportStops.AsNoTracking().Where(x => x.TransportOrderId == order.Id).OrderBy(x => x.Sequence).ToListAsync(ct);
        var trip = await db.Trips.AsNoTracking().Where(x => x.TransportOrderId == order.Id).OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);
        var confirmations = await db.DeliveryConfirmations.AsNoTracking().Where(x => x.TransportOrderId == order.Id).OrderBy(x => x.ConfirmedAt).ToListAsync(ct);

        var delivered = order.Status is TransportOrderStatus.Delivered or TransportOrderStatus.Closed;
        var onTheRoad = !delivered && order.Status is not (TransportOrderStatus.Cancelled or TransportOrderStatus.Draft or TransportOrderStatus.Planned or TransportOrderStatus.Assigned);

        // The newest position: the phone on the trip or the vehicle's iTrack.
        double? lat = null, lon = null;
        string? where = null;
        DateTimeOffset? at = null;
        if (onTheRoad)
        {
            if (trip is { CurrentLatitude: { } tLat, CurrentLongitude: { } tLon })
            {
                (lat, lon, at) = (tLat, tLon, trip.LastGpsAt);
            }

            var vehicleId = trip?.VehicleId ?? order.VehicleId;
            if (vehicleId is Guid v && await db.VehicleTelematics.AsNoTracking().SingleOrDefaultAsync(x => x.VehicleId == v, ct) is { Latitude: { } iLat, Longitude: { } iLon } telematics
                && (at is null || telematics.FixAt > at))
            {
                (lat, lon, at, where) = (iLat, iLon, telematics.FixAt, telematics.Address);
            }
        }

        // Estimated arrival at the next stop not done yet.
        DateTimeOffset? eta = null;
        string? etaTo = null;
        var next = stops.FirstOrDefault(x => x.Status is not (TransportStopStatus.Completed or TransportStopStatus.Skipped)
                                             && x.Type is TransportStopType.Loading or TransportStopType.Unloading or TransportStopType.LoadingAndUnloading);
        if (onTheRoad && next is not null && lat is { } la && lon is { } lo)
        {
            var km = trip is { RouteRemainingMeters: > 0 } && next == stops.LastOrDefault(x => x.Type is TransportStopType.Unloading or TransportStopType.LoadingAndUnloading)
                ? trip.RouteRemainingMeters / 1000
                : Haversine(la, lo, next.Latitude, next.Longitude) * 1.25;
            eta = (at ?? DateTimeOffset.UtcNow) > DateTimeOffset.UtcNow.AddHours(-2)
                ? DateTimeOffset.UtcNow.AddHours(km / EtaSpeedKmh)
                : null;
            etaTo = next.City ?? next.Name;
        }

        return new TrackingView(
            company.Name,
            company.DispatchPhone,
            order.OrderNumber,
            order.CustomerName,
            OrderLabels.Status(order.Status),
            delivered,
            stops.Where(x => x.Type is TransportStopType.Loading or TransportStopType.Unloading or TransportStopType.LoadingAndUnloading or TransportStopType.Border)
                .Select(x => new TrackingStop(
                    x.City ?? x.Name,
                    x.Type switch
                    {
                        TransportStopType.Loading => "Utovar",
                        TransportStopType.Unloading => "Istovar",
                        TransportStopType.LoadingAndUnloading => "Utovar i istovar",
                        _ => "Granica",
                    },
                    x.Status switch
                    {
                        TransportStopStatus.Completed => "Završeno",
                        TransportStopStatus.Arrived or TransportStopStatus.InService => "Vozilo je na mestu",
                        TransportStopStatus.Skipped => "Preskočeno",
                        _ => "Planirano",
                    },
                    x.PlannedAt, x.ArrivedAt, x.CompletedAt))
                .ToList(),
            lat, lon, where, at, eta, etaTo,
            confirmations.Select(c => new TrackingProof(c.RecipientName, c.ConfirmedAt,
                DriverApp.DriverAppService.ProofFileIds(c.SignatureReference).Concat(DriverApp.DriverAppService.ProofFileIds(c.DocumentReference)).ToList())).ToList(),
            expiresAt);
    }

    /// <summary>A proof photo or signature of this order, for the customer's page.</summary>
    public async Task<(StoredFile File, string Path)?> ProofFileAsync(string token, Guid fileId, CancellationToken ct)
    {
        if (await FindAsync(token, ct) is not { } link)
        {
            return null;
        }

        var references = await db.DeliveryConfirmations.AsNoTracking()
            .Where(x => x.TransportOrderId == link.TransportOrderId)
            .Select(x => new { x.SignatureReference, x.DocumentReference })
            .ToListAsync(ct);
        if (!references.Any(r => DriverApp.DriverAppService.ProofFileIds(r.SignatureReference).Contains(fileId) || DriverApp.DriverAppService.ProofFileIds(r.DocumentReference).Contains(fileId)))
        {
            return null;
        }

        var file = await db.StoredFiles.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == link.CompanyId && x.Id == fileId, ct);
        var path = file is null ? null : files.FullPath(file);
        return file is not null && path is not null && File.Exists(path) ? (file, path) : null;
    }

    public static string NewToken()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private async Task<OrderTrackingLink?> FindAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length is < 40 or > 64)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        return await db.OrderTrackingLinks.AsNoTracking().SingleOrDefaultAsync(x => x.Token == token && x.RevokedAt == null && x.ExpiresAt > now, ct);
    }

    private Guid RequireCompany()
    {
        var companyId = current.CompanyId ?? throw new UnauthorizedAccessException();
        if (!current.Can("orders.manage") && !current.Can("dispatch.manage"))
        {
            throw new PermissionDeniedException("Nemate pravo da delite praćenje naloga.");
        }

        return companyId;
    }

    private static double Haversine(double lat1, double lon1, double lat2, double lon2)
    {
        static double Rad(double d) => d * Math.PI / 180;
        var a = Math.Pow(Math.Sin(Rad(lat2 - lat1) / 2), 2) + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Pow(Math.Sin(Rad(lon2 - lon1) / 2), 2);
        return 6371 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
}
