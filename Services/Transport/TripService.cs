using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Transport;

// ITripService: Trips: list, details (a driver sees only his own), active route, dispatch to the driver.
public sealed class TripService(ProMapCargoDbContext context, ICurrentUserContext currentUser, AuditWriter auditWriter)
    : CompanyScopedService(context, currentUser, auditWriter), ITripService
{
    public async Task<List<Trip>> TripsAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        var query = db.Trips.Where(x => x.CompanyId == companyId);

        if (IsDriverOnly)
        {
            var ownDriverId = await CurrentDriverIdAsync(companyId, ct);
            query = query.Where(x => ownDriverId != null && x.DriverId == ownDriverId);
        }

        return await query
            .OrderByDescending(x => x.CreatedAt)
            .Take(500)
            .ToListAsync(ct);
    }

    public async Task<TripBoard> TripBoardAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        var trips = await TripsAsync(ct);
        var orderIds = trips.Select(x => x.TransportOrderId).Distinct().ToList();
        var driverIds = trips.Where(x => x.DriverId != null).Select(x => x.DriverId!.Value).Distinct().ToList();
        var vehicleIds = trips.Where(x => x.VehicleId != null).Select(x => x.VehicleId!.Value).Distinct().ToList();
        var orders = await db.TransportOrders.AsNoTracking().Where(x => x.CompanyId == companyId && orderIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);
        var drivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == companyId && driverIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == companyId && vehicleIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Registration, ct);
        var stops = await db.TransportStops.AsNoTracking().Where(x => x.CompanyId == companyId && orderIds.Contains(x.TransportOrderId))
            .OrderBy(x => x.Sequence).Select(x => new { x.TransportOrderId, x.City, x.Name }).ToListAsync(ct);

        var rows = trips.Select(t =>
        {
            var order = orders.GetValueOrDefault(t.TransportOrderId);
            var own = stops.Where(s => s.TransportOrderId == t.TransportOrderId).ToList();
            var status = t.Status.ToString();
            return new TripRow(
                t.Id,
                t.TripNumber ?? t.Id.ToString()[..8].ToUpperInvariant(),
                status,
                TripLabels.Status(status),
                TripLabels.StatusCss(status),
                TripLabels.State(t.ExecutionState.ToString()),
                t.IsOffRoute,
                order?.OrderNumber,
                order?.CustomerName,
                t.DriverId is Guid d ? drivers.GetValueOrDefault(d) : null,
                t.VehicleId is Guid v ? vehicles.GetValueOrDefault(v) : null,
                own.Count == 0 ? "Ruta nije definisana" : $"{own[0].City ?? own[0].Name} → {own[^1].City ?? own[^1].Name}",
                Math.Clamp(t.RouteProgressPercent, 0, 100),
                t.RouteCoveredMeters,
                t.RouteRemainingMeters,
                t.PlannedDistanceMeters,
                t.StartedAt ?? t.PlannedStartAt,
                t.CompletedAt ?? t.PlannedArrivalAt,
                t.LastGpsAt);
        }).ToList();

        var counts = rows.GroupBy(x => x.Status).ToDictionary(x => x.Key, x => x.Count());
        counts["all"] = rows.Count;
        return new TripBoard(counts, rows);
    }

    public async Task<TripDetails?> TripDetailsAsync(Guid tripId, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        var trip = await db.Trips.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == tripId, ct);
        if (trip is null)
        {
            return null;
        }

        var driverView = IsDriverOnly;
        if (driverView && (trip.DriverId is null || trip.DriverId != await CurrentDriverIdAsync(companyId, ct)))
        {
            return null;
        }

        var order = await db.TransportOrders.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == trip.TransportOrderId, ct);
        var stops = await db.TransportStops.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.TransportOrderId == trip.TransportOrderId)
            .OrderBy(x => x.Sequence)
            .ToListAsync(ct);
        var driver = trip.DriverId is { } driverId
            ? await db.Drivers.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == driverId, ct)
            : null;
        var vehicle = trip.VehicleId is { } vehicleId
            ? await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == vehicleId, ct)
            : null;
        var dispatcher = await ResolveDispatchUserAsync(companyId, trip, ct);
        var route = await db.TripRoutes.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.TripId == trip.Id)
            .OrderByDescending(x => x.ActivatedAt ?? x.CreatedAt)
            .FirstOrDefaultAsync(ct);
        var routeId = route?.Id ?? trip.ActiveRouteId;

        var borderCrossings = await db.BorderCrossings.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.TripId == trip.Id)
            .OrderBy(x => x.EnteredAt ?? x.ClearedAt)
            .ToListAsync(ct);
        var waitingEvents = await db.WaitingEvents.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.TripId == trip.Id)
            .OrderByDescending(x => x.StartedAt)
            .ToListAsync(ct);
        var countrySegments = routeId is Guid segmentRouteId
            ? await db.RouteCountrySegments.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.TripRouteId == segmentRouteId)
                .OrderBy(x => x.Sequence)
                .ToListAsync(ct)
            : [];
        var costs = await db.TransportCosts.AsNoTracking()
            .Where(x => x.CompanyId == companyId && (x.TripId != null ? x.TripId == trip.Id : x.TransportOrderId == trip.TransportOrderId))
            .OrderByDescending(x => x.IncurredAt ?? x.CreatedAt)
            .ToListAsync(ct);
        var historyVehicleId = trip.VehicleId;
        var historyDriverId = trip.DriverId;
        var historySource = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId &&
                        x.Id != trip.Id &&
                        ((historyVehicleId != null && x.VehicleId == historyVehicleId) ||
                         (historyDriverId != null && x.DriverId == historyDriverId)))
            .OrderByDescending(x => x.StartedAt ?? x.PlannedStartAt ?? x.CreatedAt)
            .Take(30)
            .ToListAsync(ct);
        var historyOrderIds = historySource.Select(x => x.TransportOrderId).Distinct().ToList();
        var historyOrders = historyOrderIds.Count == 0
            ? new Dictionary<Guid, TransportOrder>()
            : await db.TransportOrders.AsNoTracking()
                .Where(x => x.CompanyId == companyId && historyOrderIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x, ct);
        var historyStops = historyOrderIds.Count == 0
            ? []
            : await db.TransportStops.AsNoTracking()
                .Where(x => x.CompanyId == companyId && historyOrderIds.Contains(x.TransportOrderId))
                .OrderBy(x => x.Sequence)
                .ToListAsync(ct);

        var money = TripFinance.Calculate(trip, order, costs);
        var stopIds = stops.Select(x => x.Id).ToList();
        var proofs = stopIds.Count == 0
            ? new Dictionary<Guid, TripStopProof>()
            : (await db.DeliveryConfirmations.AsNoTracking()
                    .Where(x => x.CompanyId == companyId && stopIds.Contains(x.StopId))
                    .ToListAsync(ct))
                .GroupBy(x => x.StopId)
                .ToDictionary(g => g.Key, g =>
                {
                    var c = g.OrderByDescending(x => x.ConfirmedAt).First();
                    return new TripStopProof(c.RecipientName, c.ConfirmedAt,
                        DriverApp.DriverAppService.ProofFileIds(c.SignatureReference).Cast<Guid?>().FirstOrDefault(),
                        DriverApp.DriverAppService.ProofFileIds(c.DocumentReference), c.Notes);
                });

        return new TripDetails(
            driverView,
            new TripDetailsSummary(
                trip.Id,
                trip.TripNumber,
                trip.Status.ToString(),
                trip.ExecutionState.ToString(),
                trip.StartedAt,
                trip.CompletedAt,
                trip.PlannedStartAt,
                trip.PlannedArrivalAt,
                trip.PlannedDistanceMeters,
                trip.PlannedDurationSeconds,
                trip.RouteCoveredMeters,
                trip.RouteRemainingMeters,
                trip.RouteProgressPercent,
                trip.DistanceToRouteMeters,
                trip.IsOffRoute,
                trip.CurrentLatitude,
                trip.CurrentLongitude,
                trip.CurrentSpeedKmh,
                trip.LastGpsAt,
                driverView ? null : money.BudgetAmount,
                money.Currency,
                driverView ? null : money.BudgetRemaining),
            order is null ? null : new TripOrderDetails(
                order.Id,
                order.OrderNumber,
                order.CustomerName,
                order.Status.ToString(),
                order.Priority.ToString(),
                order.CargoDescription,
                order.CargoWeightTons,
                order.CargoVolumeM3,
                order.Pallets,
                order.Hazmat,
                ExtractTripNotes(stops),
                [.. stops.Select(s => MapStop(s) with { Proof = proofs.GetValueOrDefault(s.Id) })]),
            driver is null ? null : new TripDriverDetails(
                driver.Id,
                driver.FullName,
                driver.EmployeeNumber,
                driver.Phone,
                driver.Email,
                driver.Status.ToString(),
                driver.LicenseNumber,
                driver.LicenseCategories,
                driver.CurrentVehicleId,
                driver.LastGpsAt,
                driverView ? null : driver.Notes,
                [.. historySource.Where(x => x.DriverId == driver.Id).Select(x => MapHistoryTrip(x, historyOrders, historyStops))]),
            vehicle is null ? null : new TripVehicleDetails(
                vehicle.Id,
                vehicle.Registration,
                vehicle.Name,
                vehicle.Make,
                vehicle.Model,
                vehicle.Type.ToString(),
                vehicle.Status.ToString(),
                vehicle.FleetNumber,
                vehicle.FuelCard,
                vehicle.TrailerId,
                vehicle.OdometerKm,
                vehicle.GrossWeightTons,
                vehicle.AxleLoadTons,
                vehicle.LengthMeters,
                vehicle.WidthMeters,
                vehicle.HeightMeters,
                vehicle.Axles,
                vehicle.MaxSpeedKmh,
                vehicle.Hazmat,
                vehicle.Notes,
                driverView
                    ? []
                    : historySource.Where(x => x.VehicleId == vehicle.Id).Select(x => MapHistoryTrip(x, historyOrders, historyStops)).ToList()),
            dispatcher,
            new TripFinancialDetails(
                money.Currency,
                driverView ? null : money.BudgetAmount,
                money.SpentAmount,
                money.AllowanceAmount,
                money.PaidOutAmount,
                money.DriverPaidAmount,
                money.PendingAmount,
                [.. costs.Select(MapCost)],
                money.TransportPrice,
                money.DriverEarningPercent,
                money.DriverEarningAmount,
                money.AdvanceAmount,
                money.AdvanceSpentAmount,
                money.AdvanceBalance,
                money.AdvanceAmountEur,
                money.AdvanceSpentAmountEur,
                money.AdvanceBalanceEur,
                money.AdvanceAmountRsd,
                money.AdvanceSpentAmountRsd,
                money.AdvanceBalanceRsd,
                money.OtherCurrencies),
            new TripComplianceDetails(
                countrySegments.Select(x => new TripCountrySegmentDetails(x.Sequence, x.CountryCode, x.DistanceMeters, x.DurationSeconds, x.EstimatedEntry, x.EstimatedExit)).ToList(),
                borderCrossings.Select(x => new TripBorderCrossingDetails(x.Id, x.CountryFrom, x.CountryTo, x.BorderPoint, x.Status.ToString(), x.EnteredAt, x.ClearedAt, x.WaitingMinutes, x.Inspection, x.CostAmount, x.Currency, x.Notes)).ToList(),
                waitingEvents.Select(x => new TripWaitingEventDetails(x.Id, x.Reason.ToString(), x.StartedAt, x.EndedAt, x.DurationMinutes, x.CostAmount, x.Currency, x.Notes)).ToList()),
            route is null ? null : new TripRouteInfo(route.Id, route.Status.ToString(), route.Engine, route.UsedFallback, route.DistanceMeters, route.DurationSeconds, route.EstimatedArrival, route.ActivatedAt, route.CreatedAt));
    }

    public async Task<TripRoute?> ActiveRouteAsync(Guid tripId, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("trips.manage", "dispatch.manage");

        return await db.TripRoutes
            .AsNoTracking()
            .Where(x =>
                x.CompanyId == companyId &&
                x.TripId == tripId &&
                x.Status == TripRouteStatus.Active)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<RouteDispatch?> DispatchAsync(Guid tripId, Guid routeId, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("trips.manage", "dispatch.manage");

        var trip = await db.Trips.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == tripId, ct) ?? throw new InvalidOperationException("Tura nije pronađena.");
        var route = await db.TripRoutes
            .SingleOrDefaultAsync(
                x =>
                    x.CompanyId == companyId &&
                    x.Id == routeId &&
                    x.TripId == tripId,
                ct) ?? throw new InvalidOperationException("Ruta nije pronađena za izabranu turu.");

        if (trip.DriverId is null)
        {
            throw new InvalidOperationException("Tura nema dodeljenog vozača.");
        }

        if (trip.VehicleId is null)
        {
            throw new InvalidOperationException("Tura nema dodeljeno vozilo.");
        }

        var dispatch = new RouteDispatch
        {
            Id = Guid.NewGuid(),

            CompanyId = companyId,

            TripId = trip.Id,
            TripRouteId = route.Id,

            DriverId = trip.DriverId.Value,
            VehicleId = trip.VehicleId.Value,

            Status = RouteDispatchStatus.Pending,

            CreatedAt = DateTimeOffset.UtcNow
        };

        db.RouteDispatches.Add(dispatch);

        await db.SaveChangesAsync(ct);

        return dispatch;
    }

    // ---- Orders: list with stops (/orders) and edit ("Izmeni") ----

    private async Task<TripDispatcherDetails?> ResolveDispatchUserAsync(Guid companyId, Trip trip, CancellationToken ct)
    {
        var dispatchUserId = await db.RouteDispatches.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.TripId == trip.Id && x.SentByUserId != null)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => x.SentByUserId)
            .FirstOrDefaultAsync(ct);

        Guid? userId = dispatchUserId;
        if (userId is null && trip.TransportOrderId != Guid.Empty)
        {
            userId = await db.AuditLogs.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.EntityType == nameof(TransportOrder) && x.EntityId == trip.TransportOrderId.ToString() && x.UserId != null)
                .OrderByDescending(x => x.CreatedAt)
                .Select(x => x.UserId)
                .FirstOrDefaultAsync(ct);
        }

        if (userId is not Guid dispatcherId)
        {
            return null;
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == dispatcherId, ct);
        return user is null ? null : new TripDispatcherDetails(user.Id, user.DisplayName, user.Email, user.PhoneNumber);
    }

    private static string? ExtractTripNotes(IEnumerable<TransportStop> stops)
    {
        var notes = stops
            .Where(x => !string.IsNullOrWhiteSpace(x.Notes))
            .Select(x => $"{x.Sequence}. {x.Name}: {x.Notes}")
            .ToList();
        return notes.Count == 0 ? null : string.Join(Environment.NewLine, notes);
    }

    private static TripStopDetails MapStop(TransportStop stop)
        => new(stop.Id, stop.Sequence, stop.Type.ToString(), stop.Status.ToString(), stop.Name, stop.Address, stop.City, stop.CountryCode, stop.Latitude, stop.Longitude, stop.PlannedAt, stop.ArrivedAt, stop.CompletedAt, stop.WaitingMinutes, stop.ServiceMinutes, stop.Notes);

    internal static TripHistoryItem MapHistoryTrip(Trip trip, IReadOnlyDictionary<Guid, TransportOrder> orders, IReadOnlyList<TransportStop> stops)
    {
        orders.TryGetValue(trip.TransportOrderId, out var order);
        var route = string.Join(" → ", stops.Where(x => x.TransportOrderId == trip.TransportOrderId).Select(x => x.City ?? x.Name));
        return new TripHistoryItem(trip.Id, trip.TripNumber, trip.Status.ToString(), trip.ExecutionState.ToString(), order?.OrderNumber, route, trip.StartedAt ?? trip.PlannedStartAt, trip.CompletedAt ?? trip.PlannedArrivalAt, trip.RouteProgressPercent);
    }

    internal static TripCostDetails MapCost(TransportCost cost)
        => new(cost.Id, cost.Category.ToString(), cost.Status.ToString(), cost.Source.ToString(), cost.Amount, cost.Currency, cost.Quantity, cost.Unit, cost.UnitPrice, cost.IncurredAt ?? cost.CreatedAt, cost.Location, cost.CountryCode, cost.PaymentMethod, cost.CardLabel, cost.OdometerKm, cost.Notes, cost.ReceiptFileId, cost.CreatedByUserId);
}
