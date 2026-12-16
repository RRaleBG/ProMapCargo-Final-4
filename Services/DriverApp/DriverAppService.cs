using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.DriverApp;

/// <summary>What the signed-in driver does from the app or /driver: stops, break, incident, routes, own messages and profile.</summary>
public interface IDriverAppService
{
    /// <param name="at">When it happened on the phone (sent later without signal); null is now.</param>
    Task<object> UpdateStopAsync(Guid stopId, bool arrive, DateTimeOffset? at, CancellationToken ct);

    /// <summary>Proof of delivery of a stop: photos of the documents, the recipient's signature and name.</summary>
    Task<object> SaveDeliveryProofAsync(Guid stopId, DeliveryProofForm form, CancellationToken ct);

    Task<object> TogglePauseAsync(CancellationToken ct);

    Task<Guid> ReportIncidentAsync(IncidentRequest request, CancellationToken ct);

    Task<IReadOnlyList<DriverMessage>> MessagesAsync(CancellationToken ct);

    Task<object> ProfileAsync(CancellationToken ct);

    /// <summary>The driver's finished trips with countries, places and his earning ("Istorija" on the phone).</summary>
    Task<DriverTripHistory> HistoryAsync(CancellationToken ct);

    Task<object> DashboardAsync(CancellationToken ct);

    Task AcceptRouteAsync(Guid dispatchId, CancellationToken ct);

    Task RejectRouteAsync(Guid dispatchId, string? reason, CancellationToken ct);

    Task<Trip> StartTripAsync(Guid tripId, CancellationToken ct);
}

public sealed class DriverAppService(ProMapCargoDbContext db, ICurrentUserContext current, AuditWriter audit, DriverPortalQueries portalQueries, FileStorageService files) : IDriverAppService
{
    private static NotFoundException NoDriver() => new("NoDriver", "Nalog nije povezan sa vozačem.");

    public async Task<object> UpdateStopAsync(Guid stopId, bool arrive, DateTimeOffset? at, CancellationToken ct)
    {
        var (c, driver) = await DriverAsync(ct);
        var trip = await portalQueries.ActiveTripAsync(c, driver.Id, ct, tracked: true);
        var stop = trip is null ? null : await db.TransportStops.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == stopId && x.TransportOrderId == trip.TransportOrderId, ct);
        if (trip is null || stop is null) throw new NotFoundException("NotFound", "Stanica nije deo aktivne ture.");

        // The phone's own time when it was queued without signal: never in the future, at most
        // a week back, and a completion never before its arrival.
        var serverNow = DateTimeOffset.UtcNow;
        var now = at is { } reported && reported < serverNow ? (reported < serverNow.AddDays(-7) ? serverNow.AddDays(-7) : reported) : serverNow;
        if (!arrive && stop.ArrivedAt is { } arrivedAt && now < arrivedAt)
        {
            now = arrivedAt;
        }

        if (arrive)
        {
            if (stop.Status != TransportStopStatus.Planned) throw new ConflictException("Conflict", "Dolazak na ovu stanicu je već evidentiran.");
            stop.Status = TransportStopStatus.Arrived;
            stop.ArrivedAt = now;
            trip.ExecutionState = stop.Type switch
            {
                TransportStopType.Loading => TripExecutionState.Loading,
                TransportStopType.Unloading => TripExecutionState.Unloading,
                TransportStopType.Border => TripExecutionState.BorderCrossing,
                _ => TripExecutionState.AtStop,
            };
        }
        else
        {
            if (stop.Status is not (TransportStopStatus.Arrived or TransportStopStatus.InService)) throw new ConflictException("Conflict", "Prvo evidentirajte dolazak na stanicu.");
            stop.Status = TransportStopStatus.Completed;
            stop.CompletedAt = now;
            stop.WaitingMinutes = stop.ArrivedAt is { } arrived ? Math.Max(0, (int)(now - arrived).TotalMinutes - stop.ServiceMinutes) : 0;

            var remaining = await db.TransportStops.CountAsync(x => x.CompanyId == c && x.TransportOrderId == trip.TransportOrderId && x.Id != stop.Id
                                                                    && x.Status != TransportStopStatus.Completed && x.Status != TransportStopStatus.Skipped, ct);
            if (remaining == 0)
            {
                trip.Status = TripStatus.Completed;
                trip.ExecutionState = TripExecutionState.Completed;
                trip.CompletedAt = now;
                trip.RouteProgressPercent = 100;

                var order = await db.TransportOrders.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == trip.TransportOrderId, ct)
                            ?? throw new NotFoundException("NotFound", "Transportni nalog ture nije pronađen.");
                if (order.Status is not (TransportOrderStatus.Delivered or TransportOrderStatus.Closed or TransportOrderStatus.Cancelled))
                {
                    var previousStatus = order.Status;
                    order.Status = TransportOrderStatus.Delivered;
                    order.UpdatedAt = now;
                    audit.Add("Order.Delivered", nameof(TransportOrder), order.Id,
                        new { order.OrderNumber, Status = order.Status.ToString(), trip.TripNumber },
                        new { Status = previousStatus.ToString() });
                }
            }
            else
            {
                trip.Status = TripStatus.Active;
                trip.ExecutionState = TripExecutionState.InTransit;
                trip.StartedAt ??= now;
            }
        }

        audit.Add(arrive ? "Driver.StopArrive" : "Driver.StopComplete", nameof(TransportStop), stop.Id, new { stop.Name, stop.City, trip.TripNumber });
        await db.SaveChangesAsync(ct);
        return new { Status = stop.Status.ToString(), TripStatus = trip.Status.ToString() };
    }

    public async Task<object> TogglePauseAsync(CancellationToken ct)
    {
        var (c, driver) = await DriverAsync(ct);
        var trip = await portalQueries.ActiveTripAsync(c, driver.Id, ct, tracked: true);
        if (trip is null || trip.Status is not (TripStatus.Active or TripStatus.Paused))
            throw new ConflictException("Conflict", "Nema ture u toku.");

        // The same button starts and ends the break.
        var pausing = trip.Status == TripStatus.Active;
        trip.Status = pausing ? TripStatus.Paused : TripStatus.Active;
        trip.ExecutionState = pausing ? TripExecutionState.Waiting : TripExecutionState.InTransit;
        audit.Add(pausing ? "Driver.PauseStart" : "Driver.PauseEnd", nameof(Trip), trip.Id, new { trip.TripNumber });
        await db.SaveChangesAsync(ct);
        return new { Status = trip.Status.ToString() };
    }

    public async Task<Guid> ReportIncidentAsync(IncidentRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Message)) throw new ValidationException("Opišite incident.");
        var (c, driver) = await DriverAsync(ct);
        var trip = await portalQueries.ActiveTripAsync(c, driver.Id, ct);

        var alert = new OperationalAlert
        {
            Id = Guid.NewGuid(),
            CompanyId = c,
            Type = "Incident",
            Severity = request.Severity is "Critical" or "Warning" ? request.Severity : "Critical",
            Status = "Open",
            TripId = trip?.Id,
            VehicleId = trip?.VehicleId ?? driver.CurrentVehicleId,
            DriverId = driver.Id,
            Message = request.Message.Trim(),
            CreatedAt = DateTimeOffset.UtcNow,
            Source = "Driver",
            MetadataJson = System.Text.Json.JsonSerializer.Serialize(new { reportedBy = driver.FullName }),
        };
        db.OperationalAlerts.Add(alert);
        audit.Add("Driver.Incident", nameof(OperationalAlert), alert.Id, new { alert.Message, alert.Severity });
        await db.SaveChangesAsync(ct);
        return alert.Id;
    }

    /// <summary>
    /// What concerns this driver, newest first (last 30 days): alerts on the driver, the
    /// driver's trips or vehicle, routes dispatch sent, incidents the driver reported.
    /// Unlike /api/alerts it never shows other drivers' alerts.
    /// </summary>
    public async Task<IReadOnlyList<DriverMessage>> MessagesAsync(CancellationToken ct)
    {
        var (c, driver) = await DriverAsync(ct);
        var since = DateTimeOffset.UtcNow.AddDays(-30);
        var tripIds = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == c && x.DriverId == driver.Id)
            .Select(x => x.Id)
            .ToListAsync(ct);

        var alerts = await db.OperationalAlerts.AsNoTracking()
            .Where(x => x.CompanyId == c && x.CreatedAt >= since &&
                        (x.DriverId == driver.Id || (x.TripId != null && tripIds.Contains(x.TripId.Value)) ||
                         (driver.CurrentVehicleId != null && x.VehicleId == driver.CurrentVehicleId)))
            .OrderByDescending(x => x.CreatedAt)
            .Take(100)
            .Select(x => new
            {
                x.Id,
                Kind = x.Source == "Driver" ? "incident" : "alert",
                x.Type,
                x.Severity,
                x.Status,
                x.Message,
                x.CreatedAt,
                x.TripId,
            })
            .ToListAsync(ct);

        var tripNumbers = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == c && tripIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.TripNumber, ct);

        var routes = await db.RouteDispatches.AsNoTracking()
            .Where(x => x.CompanyId == c && x.DriverId == driver.Id && x.CreatedAt >= since)
            .OrderByDescending(x => x.CreatedAt)
            .Take(50)
            .Select(x => new { x.Id, x.TripId, Status = x.Status.ToString(), x.CreatedAt, x.SentAt, x.RejectionReason })
            .ToListAsync(ct);

        return alerts.Select(x => new DriverMessage(
                x.Id, x.Kind, x.Type, x.Severity, x.Status, x.Message, x.CreatedAt,
                x.TripId, x.TripId is { } t && tripNumbers.TryGetValue(t, out var n) ? n : null))
            .Concat(routes.Select(x => new DriverMessage(
                x.Id, "route", "Route", x.Status == "Rejected" ? "Warning" : "Info", x.Status,
                x.Status switch
                {
                    "Accepted" => "Ruta je prihvaćena.",
                    "Rejected" => string.IsNullOrWhiteSpace(x.RejectionReason) ? "Ruta je odbijena." : $"Ruta je odbijena: {x.RejectionReason}",
                    "Started" => "Vožnja po ruti je počela.",
                    "Superseded" => "Dispečer je poslao noviju rutu.",
                    "Cancelled" => "Dispečer je otkazao rutu.",
                    "Expired" => "Ruta je istekla bez odgovora.",
                    _ => "Dispečer je poslao novu rutu. Odgovorite na početnom ekranu.",
                },
                x.SentAt ?? x.CreatedAt, x.TripId, tripNumbers.TryGetValue(x.TripId, out var n) ? n : null)))
            .OrderByDescending(x => x.CreatedAt)
            .ToList();
    }

    /// <summary>The driver's own record for the app: documents with expiry, vehicle, trips done.</summary>
    public async Task<object> ProfileAsync(CancellationToken ct)
    {
        var (c, driver) = await DriverAsync(ct);
        var vehicle = driver.CurrentVehicleId is { } vehicleId
            ? await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == vehicleId, ct)
            : null;
        var monthStart = new DateTimeOffset(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var completed = await db.Trips.AsNoTracking().CountAsync(x => x.CompanyId == c && x.DriverId == driver.Id && x.Status == TripStatus.Completed, ct);
        var completedThisMonth = await db.Trips.AsNoTracking().CountAsync(x => x.CompanyId == c && x.DriverId == driver.Id && x.Status == TripStatus.Completed && x.CompletedAt >= monthStart, ct);

        return new
        {
            driver.Id,
            driver.FullName,
            driver.EmployeeNumber,
            Status = driver.Status.ToString(),
            driver.Phone,
            driver.Email,
            driver.LicenseNumber,
            driver.LicenseCategories,
            driver.LicenseExpiry,
            driver.Code95Expiry,
            driver.AdrExpiry,
            driver.TachographCardNumber,
            driver.TachographCardExpiry,
            driver.MedicalExpiry,
            driver.HireDate,
            Vehicle = vehicle is null ? null : new
            {
                vehicle.Id,
                vehicle.Registration,
                vehicle.Make,
                vehicle.Model,
                vehicle.GrossWeightTons,
                vehicle.HeightMeters,
                vehicle.WidthMeters,
                vehicle.LengthMeters,
                vehicle.Axles,
            },
            CompletedTrips = completed,
            CompletedTripsThisMonth = completedThisMonth,
        };
    }

    public async Task<DriverTripHistory> HistoryAsync(CancellationToken ct)
    {
        var (c, driver) = await DriverAsync(ct);
        var trips = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == c && x.DriverId == driver.Id &&
                        (x.Status == TripStatus.Completed || x.Status == TripStatus.Active || x.Status == TripStatus.Paused))
            // The running trip first, then the finished ones, newest first.
            .OrderBy(x => x.Status == TripStatus.Completed ? 1 : 0)
            .ThenByDescending(x => x.CompletedAt ?? x.StartedAt ?? x.CreatedAt)
            .Take(300)
            .ToListAsync(ct);
        var orderIds = trips.Select(x => x.TransportOrderId).Distinct().ToList();
        var orders = await db.TransportOrders.AsNoTracking()
            .Where(x => x.CompanyId == c && orderIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);
        var stops = await db.TransportStops.AsNoTracking()
            .Where(x => x.CompanyId == c && orderIds.Contains(x.TransportOrderId))
            .ToListAsync(ct);
        return DriverTripHistoryBuilder.Build(trips, orders, stops);
    }

    public async Task<object> DashboardAsync(CancellationToken ct)
    {
        var (c, driver) = await DriverAsync(ct);
        var trip = driver.CurrentTripId.HasValue
            ? await db.Trips.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == driver.CurrentTripId, ct)
            : null;
        var pending = await db.RouteDispatches.AsNoTracking()
            .Where(x => x.CompanyId == c && x.DriverId == driver.Id && (x.Status == RouteDispatchStatus.Pending || x.Status == RouteDispatchStatus.Sent))
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);
        return new { driver, activeTrip = trip, pendingRoute = pending };
    }

    public async Task AcceptRouteAsync(Guid dispatchId, CancellationToken ct)
    {
        var dispatch = await OwnDispatchAsync(dispatchId, ct);
        dispatch.Status = RouteDispatchStatus.Accepted;
        dispatch.AcceptedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    public async Task RejectRouteAsync(Guid dispatchId, string? reason, CancellationToken ct)
    {
        var dispatch = await OwnDispatchAsync(dispatchId, ct);
        dispatch.Status = RouteDispatchStatus.Rejected;
        dispatch.RejectedAt = DateTimeOffset.UtcNow;
        dispatch.RejectionReason = reason;
        await db.SaveChangesAsync(ct);
    }

    public async Task<Trip> StartTripAsync(Guid tripId, CancellationToken ct)
    {
        var (c, driver) = await DriverAsync(ct);
        var trip = await db.Trips.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == tripId && x.DriverId == driver.Id, ct)
                   ?? throw new NotFoundException("NotFound", "Tura nije pronađena.");
        if (trip.Status is TripStatus.Completed or TripStatus.Cancelled)
        {
            throw new ConflictException("Conflict", "Tura je već završena ili otkazana.");
        }

        trip.Status = TripStatus.Active;
        trip.ExecutionState = TripExecutionState.InTransit;
        trip.StartedAt ??= DateTimeOffset.UtcNow;
        audit.Add("Driver.TripStart", nameof(Trip), trip.Id, new { trip.TripNumber });
        await db.SaveChangesAsync(ct);
        return trip;
    }

    private async Task<RouteDispatch> OwnDispatchAsync(Guid dispatchId, CancellationToken ct)
    {
        var (c, driver) = await DriverAsync(ct);
        return await db.RouteDispatches.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == dispatchId && x.DriverId == driver.Id, ct)
               ?? throw new NotFoundException("NotFound", "Ruta nije pronađena.");
    }

    public async Task<object> SaveDeliveryProofAsync(Guid stopId, DeliveryProofForm form, CancellationToken ct)
    {
        var (c, driver) = await DriverAsync(ct);

        // Any stop of the driver's own trips: the proof is sent right before or after the last
        // stop is completed, and then the trip is no longer the active one.
        var stop = await db.TransportStops.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == stopId, ct)
            ?? throw new NotFoundException("NotFound", "Stanica nije pronađena.");
        var trip = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == c && x.TransportOrderId == stop.TransportOrderId && x.DriverId == driver.Id)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct)
            ?? throw new PermissionDeniedException("Dokaz isporuke možete poslati samo za svoju turu.");

        var photos = form.Photos?.Where(x => x is { Length: > 0 }).ToList() ?? [];
        if (photos.Count > MaxProofPhotos)
            throw new ValidationException($"Najviše {MaxProofPhotos} slika po stanici.");
        if (photos.Count == 0 && form.Signature is not { Length: > 0 } && string.IsNullOrWhiteSpace(form.RecipientName))
            throw new ValidationException("Dodajte sliku dokumenta, potpis ili ime primaoca.");

        var stored = new List<StoredFile>();
        StoredFile? signature;
        try
        {
            foreach (var photo in photos)
            {
                stored.Add((await files.SaveAsync(photo, c, ct))!);
            }

            signature = await files.SaveAsync(form.Signature, c, ct);
        }
        catch (ArgumentException ex)
        {
            throw new ValidationException(ex.Message);
        }

        // One confirmation per stop; a second send adds its photos and replaces the signature.
        var confirmation = await db.DeliveryConfirmations.SingleOrDefaultAsync(x => x.CompanyId == c && x.StopId == stop.Id, ct);
        if (confirmation is null)
        {
            confirmation = new DeliveryConfirmation
            {
                Id = Guid.NewGuid(),
                CompanyId = c,
                TransportOrderId = stop.TransportOrderId,
                TripId = trip.Id,
                StopId = stop.Id,
                DriverId = driver.Id,
            };
            db.DeliveryConfirmations.Add(confirmation);
        }

        var serverNow = DateTimeOffset.UtcNow;
        confirmation.ConfirmedAt = form.At is { } at && at < serverNow && at > serverNow.AddDays(-7) ? at : serverNow;
        confirmation.RecipientName = Clean(form.RecipientName) ?? confirmation.RecipientName;
        confirmation.Notes = Clean(form.Notes) ?? confirmation.Notes;
        if (signature is not null)
        {
            confirmation.SignatureReference = signature.Id.ToString();
        }

        if (stored.Count > 0)
        {
            confirmation.DocumentReference = string.Join(';',
                ProofFileIds(confirmation.DocumentReference).Concat(stored.Select(x => x.Id)).Distinct());
        }

        audit.Add("Driver.DeliveryProof", nameof(TransportStop), stop.Id, new { stop.Name, Photos = stored.Count, Signed = signature is not null, confirmation.RecipientName });
        await db.SaveChangesAsync(ct);
        return new
        {
            confirmation.Id,
            confirmation.RecipientName,
            SignatureFileId = ProofFileIds(confirmation.SignatureReference).Cast<Guid?>().FirstOrDefault(),
            PhotoFileIds = ProofFileIds(confirmation.DocumentReference),
        };
    }

    private const int MaxProofPhotos = 8;

    /// <summary>Stored file ids kept in a reference field ("id;id;...").</summary>
    public static List<Guid> ProofFileIds(string? reference)
        => (reference ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => Guid.TryParse(x, out var id) ? id : Guid.Empty)
            .Where(x => x != Guid.Empty)
            .ToList();

    private static string? Clean(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, 200)];

    private async Task<(Guid CompanyId, Driver Driver)> DriverAsync(CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var driver = await db.Drivers.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == c && x.UserId == current.UserId, ct)
                     ?? throw NoDriver();
        return (c, driver);
    }
}

public sealed record RejectRequest(string? Reason);

/// <summary>Body of a stop arrive/complete: the phone's time when it was queued without signal.</summary>
public sealed record StopActionRequest(DateTimeOffset? At);

/// <summary>Proof of delivery from the phone (multipart form).</summary>
public sealed class DeliveryProofForm
{
    public List<IFormFile>? Photos { get; set; }
    public IFormFile? Signature { get; set; }
    public string? RecipientName { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset? At { get; set; }
}

public sealed record IncidentRequest(string? Message, string? Severity);

/// <summary>One entry of the driver's message list (mobile "Poruke").</summary>
public sealed record DriverMessage(
    Guid Id,
    string Kind,
    string Type,
    string Severity,
    string Status,
    string Text,
    DateTimeOffset CreatedAt,
    Guid? TripId,
    string? TripNumber);
