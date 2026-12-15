using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Services.DriverApp;

/// <summary>Portal data, or null when the account is not linked to a driver.</summary>
/// <param name="Data">The portal as the phone and api/driver/portal read it (unchanged shape).</param>
/// <param name="View">The same data typed for the web page /driver (rendered by .NET).</param>
public sealed record DriverPortal(object? Data, DriverPortalView? View = null);

/// <summary>/driver for the web: driver, running trip, its stops, the next one and the dispatch phone.</summary>
public sealed record DriverPortalView(
    string FullName,
    string? EmployeeNumber,
    DriverPortalTrip? Trip,
    IReadOnlyList<DriverPortalStop> Stops,
    Guid? NextStopId,
    string? DispatchPhone)
{
    public DriverPortalStop? Next => Stops.FirstOrDefault(x => x.Id == NextStopId);
}

public sealed record DriverPortalTrip(string? Number, string Route, string? Vehicle, string Status, double ProgressPercent, DateTimeOffset? PlannedArrivalAt, DriverPortalRmpd? Rmpd = null);

/// <summary>The Polish RMPD notification of the trip's order; Number is null until it is registered.</summary>
public sealed record DriverPortalRmpd(string? Number, string Status);

public sealed record DriverPortalStop(Guid Id, int Sequence, string Type, string Status, string Name, string? City, DateTimeOffset? PlannedAt, string? Notes);

/// <summary>Data of the /driver portal: active trip, stops and the dispatch phone.</summary>
public sealed class DriverPortalQueries(ProMapCargoDbContext db, ICurrentUserContext current, IEesService ees)
{
    /// <summary>Null when the request has no company context.</summary>
    public async Task<DriverPortal?> PortalAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid c) return null;
        var driver = await db.Drivers.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == c && x.UserId == current.UserId, ct);
        if (driver is null) return new DriverPortal(null);

        var trip = await ActiveTripAsync(c, driver.Id, ct);
        var stops = trip is null ? [] : await db.TransportStops.AsNoTracking()
            .Where(x => x.CompanyId == c && x.TransportOrderId == trip.TransportOrderId)
            .OrderBy(x => x.Sequence)
            .ToListAsync(ct);
        var next = stops.FirstOrDefault(x => x.Status is TransportStopStatus.Planned or TransportStopStatus.Arrived or TransportStopStatus.InService);
        var vehicle = trip?.VehicleId is { } vehicleId ? await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == vehicleId, ct) : null;
        var paymentCards = vehicle is null ? new List<string>() : vehicle.PaymentCards.Count > 0 ? vehicle.PaymentCards : vehicle.FuelCard is { Length: > 0 } legacy ? [legacy] : [];
        var trailer = vehicle?.TrailerId is { } trailerId ? await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == c && x.Id == trailerId).Select(x => x.Registration).FirstOrDefaultAsync(ct) : null;
        var phone = await db.Companies.AsNoTracking().Where(x => x.Id == c).Select(x => x.DispatchPhone).FirstOrDefaultAsync(ct);
        var costs = trip is null
            ? []
            : await db.TransportCosts.AsNoTracking()
                .Where(x => x.CompanyId == c && x.TripId == trip.Id)
                .OrderByDescending(x => x.IncurredAt ?? x.CreatedAt)
                .ToListAsync(ct);
        var historyTrips = trip is null
            ? []
            : await db.Trips.AsNoTracking()
                .Where(x => x.CompanyId == c && x.Id != trip.Id && (x.DriverId == driver.Id || (vehicle != null && x.VehicleId == vehicle.Id)))
                .OrderByDescending(x => x.StartedAt ?? x.PlannedStartAt ?? x.CreatedAt)
                .Take(12)
                .ToListAsync(ct);
        var historyOrderIds = historyTrips.Select(x => x.TransportOrderId).Distinct().ToList();
        var historyOrders = historyOrderIds.Count == 0
            ? new Dictionary<Guid, TransportOrder>()
            : await db.TransportOrders.AsNoTracking().Where(x => x.CompanyId == c && historyOrderIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x, ct);
        var historyStops = historyOrderIds.Count == 0
            ? []
            : await db.TransportStops.AsNoTracking().Where(x => x.CompanyId == c && historyOrderIds.Contains(x.TransportOrderId)).OrderBy(x => x.Sequence).ToListAsync(ct);
        var routeId = trip?.ActiveRouteId ?? (trip is null ? null : await db.TripRoutes.AsNoTracking().Where(x => x.CompanyId == c && x.TripId == trip.Id).OrderByDescending(x => x.ActivatedAt ?? x.CreatedAt).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct));
        var routeCountries = routeId is Guid activeRouteId
            ? await db.RouteCountrySegments.AsNoTracking().Where(x => x.CompanyId == c && x.TripRouteId == activeRouteId).OrderBy(x => x.Sequence).ToListAsync(ct)
            : [];
        var allTrips = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == c && x.DriverId == driver.Id)
            .OrderByDescending(x => x.StartedAt ?? x.PlannedStartAt ?? x.CreatedAt)
            .Take(25)
            .ToListAsync(ct);
        var allTripIds = allTrips.Select(x => x.Id).ToList();
        var allTripCosts = allTripIds.Count == 0
            ? []
            : await db.TransportCosts.AsNoTracking().Where(x => x.CompanyId == c && x.TripId != null && allTripIds.Contains(x.TripId.Value)).OrderByDescending(x => x.IncurredAt ?? x.CreatedAt).ToListAsync(ct);
        var repairs = vehicle is null
            ? []
            : await db.VehicleLogEntries.AsNoTracking().Where(x => x.CompanyId == c && x.VehicleId == vehicle.Id).OrderByDescending(x => x.OccurredAt).Take(12).ToListAsync(ct);
        // A route sent by dispatch that the driver has not answered yet (accept / reject in the app).
        var pendingRoute = await db.RouteDispatches.AsNoTracking()
            .Where(x => x.CompanyId == c && x.DriverId == driver.Id && (x.Status == RouteDispatchStatus.Pending || x.Status == RouteDispatchStatus.Sent))
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new { x.Id, x.TripId, Status = x.Status.ToString(), x.CreatedAt, x.SentAt })
            .FirstOrDefaultAsync(ct);

        var rolling = EuStay(await ees.ForDriverAsync(driver.Id, ct));
        var tripOrder = trip is null ? null : await db.TransportOrders.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == trip.TransportOrderId, ct);
        var money = TripFinance.Calculate(trip, tripOrder, costs);
        // At a Polish roadside check the driver shows this number.
        var rmpd = trip is null ? null : await db.RmpdDeclarations.AsNoTracking()
            .Where(x => x.CompanyId == c && x.TransportOrderId == trip.TransportOrderId && x.Status != RmpdDeclarationStatus.Cancelled)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new DriverPortalRmpd(x.RmpdNumber, x.Status.ToString()))
            .FirstOrDefaultAsync(ct);

        var view = new DriverPortalView(
            driver.FullName,
            driver.EmployeeNumber,
            trip is null ? null : new DriverPortalTrip(
                trip.TripNumber,
                stops.Count == 0 ? "" : (stops[0].City ?? stops[0].Name) + " → " + (stops[^1].City ?? stops[^1].Name),
                vehicle?.Registration,
                trip.Status.ToString(),
                trip.RouteProgressPercent,
                trip.PlannedArrivalAt,
                rmpd),
            stops.Select(x => new DriverPortalStop(x.Id, x.Sequence, x.Type.ToString(), x.Status.ToString(), x.Name, x.City, x.PlannedAt, x.Notes)).ToList(),
            next?.Id,
            phone);

        return new DriverPortal(new
        {
            Driver = new { driver.Id, driver.FullName, driver.EmployeeNumber, Status = driver.Status.ToString(), driver.CurrentVehicleId },
            Trip = trip is null ? null : new
            {
                trip.Id,
                trip.TripNumber,
                Status = trip.Status.ToString(),
                State = trip.ExecutionState.ToString(),
                trip.RouteProgressPercent,
                trip.PlannedArrivalAt,
                Route = stops.Count == 0 ? "" : (stops[0].City ?? stops[0].Name) + " → " + (stops[^1].City ?? stops[^1].Name),
                Vehicle = vehicle?.Registration,
                // Trailer currently on the truck (assigned on /vehicles).
                Trailer = trailer,
                trip.VehicleId,
                // The phone plans routes for this truck (bridges, weight limits).
                TruckProfile = vehicle is null ? null : new
                {
                    vehicle.GrossWeightTons,
                    vehicle.HeightMeters,
                    vehicle.WidthMeters,
                    vehicle.LengthMeters,
                    vehicle.AxleLoadTons,
                    vehicle.Axles,
                    // The speed shown on the navigation screen turns red above it.
                    vehicle.MaxSpeedKmh,
                },
                PaymentCards = paymentCards,
                Rmpd = rmpd,
            },
            Stops = stops.Select(x => new
            {
                x.Id, x.Sequence, Type = x.Type.ToString(), Status = x.Status.ToString(), x.Name, x.City, x.CountryCode,
                x.PlannedAt, x.ArrivedAt, x.CompletedAt, x.Notes,
                x.Address, x.Latitude, x.Longitude,
            }),
            NextStopId = next?.Id,
            DispatchPhone = phone,
            PendingRoute = pendingRoute,
            Notes = ExtractTripNotes(stops),
            Financial = trip is null ? null : new
            {
                // One calculation with the web trip details (TripFinance).
                money.Currency,
                money.BudgetAmount,
                SpentAmount = money.SpentAmount,
                DriverPaidAmount = money.DriverPaidAmount,
                AllowanceAmount = money.AllowanceAmount,
                PaidOutAmount = money.PaidOutAmount,
                PendingAmount = money.PendingAmount,
                Costs = costs.Select(x => new { x.Id, Category = x.Category.ToString(), Status = x.Status.ToString(), x.Amount, x.Currency, x.PaymentMethod, x.CardLabel, x.Location, x.CountryCode, At = x.IncurredAt ?? x.CreatedAt, x.Notes }),
                // Cash advance for the trip and how much of it the driver's business expenses cover.
                money.AdvanceAmount,
                money.AdvanceSpentAmount,
                money.AdvanceBalance,
                money.AdvanceAmountEur,
                money.AdvanceSpentAmountEur,
                money.AdvanceBalanceEur,
                money.AdvanceAmountRsd,
                money.AdvanceSpentAmountRsd,
                money.AdvanceBalanceRsd,
                money.DriverEarningAmount,
                money.TransportPrice,
                money.OtherCurrencies,
            },
            EuStay = rolling,
            DriverHistory = historyTrips.Where(x => x.DriverId == driver.Id).Select(x => new
            {
                x.Id,
                x.TripNumber,
                OrderNumber = historyOrders.TryGetValue(x.TransportOrderId, out var order) ? order.OrderNumber : null,
                Route = BuildRouteLabel(historyStops, x, historyOrders),
                x.StartedAt,
                x.CompletedAt,
                Status = x.Status.ToString(),
            }),
            VehicleHistory = vehicle is null ? [] : historyTrips.Where(x => x.VehicleId == vehicle.Id).Select(x => new
            {
                x.Id,
                x.TripNumber,
                OrderNumber = historyOrders.TryGetValue(x.TransportOrderId, out var order) ? order.OrderNumber : null,
                Route = BuildRouteLabel(historyStops, x, historyOrders),
                x.StartedAt,
                x.CompletedAt,
                Status = x.Status.ToString(),
            }),
            Trips = allTrips.Select(x => new
            {
                x.Id,
                x.TripNumber,
                Status = x.Status.ToString(),
                State = x.ExecutionState.ToString(),
                Route = BuildRouteLabel(historyStops.Concat(stops).ToList(), x, historyOrders),
                x.PlannedStartAt,
                x.PlannedArrivalAt,
                x.StartedAt,
                x.CompletedAt,
                x.RouteProgressPercent,
                Budget = x.BudgetAmount,
                Spent = allTripCosts.Where(cost => cost.TripId == x.Id && cost.Status != TransportCostStatus.Rejected && cost.Category is not (TransportCostCategory.Allowance or TransportCostCategory.Payment)).Sum(cost => cost.Amount),
                Costs = allTripCosts.Where(cost => cost.TripId == x.Id).Select(cost => new { cost.Id, Category = cost.Category.ToString(), Status = cost.Status.ToString(), cost.Amount, cost.Currency, cost.PaymentMethod, cost.CardLabel, cost.Location, cost.CountryCode, At = cost.IncurredAt ?? cost.CreatedAt, cost.Notes })
            }),
            VehicleRepairs = repairs.Select(x => new { x.Id, Kind = x.Kind.ToString(), x.Title, x.Description, x.OccurredAt, x.OdometerKm, x.Cost, x.Currency, Status = x.Status.ToString(), x.Severity, x.Workshop, x.ResolvedAt }),
        }, view);
    }

    /// <summary>The driver's running trip, else the next planned one.</summary>
    public Task<Trip?> ActiveTripAsync(Guid c, Guid driverId, CancellationToken ct, bool tracked = false)
    {
        var trips = tracked ? db.Trips : db.Trips.AsNoTracking();
        return trips.Where(x => x.CompanyId == c && x.DriverId == driverId && (x.Status == TripStatus.Active || x.Status == TripStatus.Paused || x.Status == TripStatus.Planned))
            .OrderByDescending(x => x.Status == TripStatus.Active || x.Status == TripStatus.Paused)
            .ThenBy(x => x.PlannedStartAt)
            .FirstOrDefaultAsync(ct);
    }

    private static string? ExtractTripNotes(IEnumerable<TransportStop> stops)
    {
        var notes = stops.Where(x => !string.IsNullOrWhiteSpace(x.Notes)).Select(x => $"{x.Sequence}. {x.Name}: {x.Notes}").ToList();
        return notes.Count == 0 ? null : string.Join(Environment.NewLine, notes);
    }

    private static string BuildRouteLabel(IReadOnlyList<TransportStop> allStops, Trip trip, IReadOnlyDictionary<Guid, TransportOrder> orders)
    {
        var orderStops = allStops.Where(x => x.TransportOrderId == trip.TransportOrderId).ToList();
        if (orderStops.Count > 0)
        {
            return (orderStops[0].City ?? orderStops[0].Name) + " → " + (orderStops[^1].City ?? orderStops[^1].Name);
        }

        return orders.TryGetValue(trip.TransportOrderId, out var order)
            ? order.OrderNumber
            : "Ruta nije dostupna";
    }

    /// <summary>
    /// The phone's "EU 90/180" card (same JSON as before): the EES count from the driver's GPS
    /// days and manual stays (Services/Ees), plus score and the dates the app can show.
    /// </summary>
    private static object? EuStay(EesDriverReport? report)
    {
        if (report is null)
        {
            return null;
        }

        var s = report.Status;
        var status = s.Level switch
        {
            EesLevel.Overstay => $"Prekoračenje: {s.UsedDays} od 90 dana",
            _ when s.RemainingDays <= 0 => "Limit je dostignut",
            EesLevel.Critical or EesLevel.Warning => $"Preostaje još {s.RemainingDays} dana u Šengenu",
            _ => $"Iskorišćeno {s.UsedDays} od 90 dana u poslednjih 180",
        };

        return new
        {
            DaysUsed = s.UsedDays,
            DaysRemaining = s.RemainingDays,
            WindowStart = s.WindowStart,
            WindowEnd = s.Today,
            StatusText = status,
            Countries = report.Countries,
            s.Score,
            Level = s.Level.ToString(),
            s.CanStayUntil,
            s.NextEntryPossibleOn,
            s.InSchengenNow,
        };
    }
}
