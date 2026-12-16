using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Finance;

/// <summary>
/// Data of /finance: a driver's balance, the budget of the active trip, fuel card and the
/// cost ledger, or all drivers' costs in dispatch mode.
/// </summary>
public sealed class FinanceQueries(ProMapCargoDbContext db, ICurrentUserContext current)
{
    // Paid by the driver: the company owes it back (with allowances, minus payouts).
    private static readonly string[] DriverPaid = ["cash", "driver-card"];

    /// <summary>Null when the request has no company context.</summary>
    public async Task<object?> OverviewAsync(Guid? driverId, string mode, CancellationToken ct)
    {
        if (current.CompanyId is not Guid c) return null;

        var data = await LoadAsync(c, driverId, mode, ct).ConfigureAwait(false);
        var (drivers, vehicles, trips, costs, stops) = (data.Drivers, data.Vehicles, data.Trips, data.Costs, data.Stops);
        var (me, driver, dispatchMode) = (data.Me, data.Driver, data.DispatchMode);

        string Route(Trip trip) => string.Join(" → ", stops.Where(s => s.TransportOrderId == trip.TransportOrderId).Select(s => s.City ?? s.Name));
        string? Registration(Guid? id) => vehicles.FirstOrDefault(v => v.Id == id)?.Registration;
        string? TripNumber(Guid? id) => trips.FirstOrDefault(t => t.Id == id)?.TripNumber;

        var driverTrips = trips.Where(t => driver is not null && t.DriverId == driver.Id).ToList();
        var activeTrip = driverTrips.FirstOrDefault(t => t.Status is TripStatus.Active or TripStatus.Paused)
                         ?? driverTrips.FirstOrDefault(t => t.Status == TripStatus.Planned);
        var previousTrip = driverTrips.Where(t => t.Status == TripStatus.Completed).OrderByDescending(t => t.CompletedAt).FirstOrDefault();

        var scoped = dispatchMode ? costs : costs.Where(x => driver is not null &&
            (x.DriverId == driver.Id || (x.DriverId is null && trips.Any(t => t.DriverId == driver.Id
                && (x.TripId is not null ? t.Id == x.TripId : t.TransportOrderId == x.TransportOrderId))))).ToList();
        var counted = scoped.Where(x => x.Status != TransportCostStatus.Rejected).ToList();

        decimal Spent(Trip? trip) => trip is null ? 0 : costs
            .Where(x => (x.TripId is not null ? x.TripId == trip.Id : x.TransportOrderId == trip.TransportOrderId)
                && x.Status != TransportCostStatus.Rejected && x.Category is not (TransportCostCategory.Allowance or TransportCostCategory.Payment))
            .Sum(x => x.Amount);

        decimal Balance(IEnumerable<TransportCost> items) => items.Sum(x =>
            x.Category == TransportCostCategory.Payment ? -x.Amount
            : x.Category == TransportCostCategory.Allowance || DriverPaid.Contains(x.PaymentMethod) ? x.Amount
            : 0);

        var settled = counted.Where(x => x.Status is TransportCostStatus.Approved or TransportCostStatus.Paid).ToList();
        var monthStart = new DateTimeOffset(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var activeCosts = activeTrip is null ? [] : costs.Where(x =>
            (x.TripId is not null ? x.TripId == activeTrip.Id : x.TransportOrderId == activeTrip.TransportOrderId)
            && x.Status != TransportCostStatus.Rejected).ToList();

        object? TripCard(Trip? trip) => trip is null ? null : new
        {
            trip.Id,
            Number = trip.TripNumber,
            Route = Route(trip),
            Status = trip.Status.ToString(),
            Vehicle = Registration(trip.VehicleId),
            Driver = drivers.FirstOrDefault(d => d.Id == trip.DriverId)?.FullName,
            StartedAt = trip.StartedAt ?? trip.PlannedStartAt,
            trip.PlannedArrivalAt,
            trip.CompletedAt,
            Budget = trip.BudgetAmount,
            trip.Currency,
            Spent = Spent(trip),
            Remaining = (trip.BudgetAmount ?? 0) - Spent(trip),
            ByCategory = costs
                .Where(x => (x.TripId is not null ? x.TripId == trip.Id : x.TransportOrderId == trip.TransportOrderId)
                    && x.Status != TransportCostStatus.Rejected && x.Category is not (TransportCostCategory.Allowance or TransportCostCategory.Payment))
                .GroupBy(x => x.Category switch
                {
                    TransportCostCategory.Fuel or TransportCostCategory.AdBlue => "fuel",
                    TransportCostCategory.Toll => "toll",
                    TransportCostCategory.Parking => "parking",
                    _ => "other",
                })
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount)),
        };

        var vehicle = vehicles.FirstOrDefault(v => v.Id == (activeTrip?.VehicleId ?? driver?.CurrentVehicleId));
        var fuel = activeCosts.Where(x => x.Category == TransportCostCategory.Fuel).ToList();

        return (new
        {
            Mode = dispatchMode ? "dispatch" : "driver",
            IsDriverAccount = me is not null,
            CanReview = FinanceAccess.CanReview(current),
            Driver = driver is null ? null : new { driver.Id, driver.FullName, driver.EmployeeNumber },
            Drivers = drivers.Select(d => new { d.Id, d.FullName }),
            Kpi = new
            {
                Balance = Balance(counted.Where(x => x.Status is TransportCostStatus.Approved or TransportCostStatus.Paid)),
                MonthDelta = Balance(counted.Where(x => x.Status is TransportCostStatus.Approved or TransportCostStatus.Paid && (x.IncurredAt ?? x.CreatedAt) >= monthStart)),
                ActiveRemaining = activeTrip is null ? (decimal?)null : (activeTrip.BudgetAmount ?? 0) - Spent(activeTrip),
                ActiveTripNumber = activeTrip?.TripNumber,
                PreviousNet = previousTrip is null ? (decimal?)null : (previousTrip.BudgetAmount ?? 0) - Spent(previousTrip),
                PreviousTripNumber = previousTrip?.TripNumber,
                TripCosts = Spent(activeTrip),
                TripCostCount = activeCosts.Count(x => x.Category is not (TransportCostCategory.Allowance or TransportCostCategory.Payment)),
                PendingAmount = scoped.Where(x => x.Status == TransportCostStatus.Pending).Sum(x => x.Amount),
                PendingCount = scoped.Count(x => x.Status == TransportCostStatus.Pending),
            },
            // Receivables: costs the driver paid and allowances; payouts reduce the balance.
            Balance = new
            {
                Receivables = settled.Where(x => x.Category == TransportCostCategory.Allowance || DriverPaid.Contains(x.PaymentMethod)).Sum(x => x.Amount),
                CashAdvances = 0m,
                Payments = settled.Where(x => x.Category == TransportCostCategory.Payment).Sum(x => x.Amount),
            },
            ActiveTrip = TripCard(activeTrip),
            PreviousTrip = TripCard(previousTrip),
            FuelCard = vehicle is null ? null : new
            {
                Label = vehicle.FuelCard,
                Vehicle = vehicle.Registration,
                Driver = driver?.FullName,
                Active = vehicle.Status != VehicleStatus.OutOfService,
                Liters = fuel.Sum(x => x.Quantity),
                Amount = fuel.Sum(x => x.Amount),
                AveragePrice = fuel.Sum(x => x.Quantity) > 0 ? fuel.Sum(x => x.Amount) / fuel.Sum(x => x.Quantity) : 0,
                Transactions = fuel.Select(x => new { x.Id, x.Location, x.CountryCode, At = x.IncurredAt ?? x.CreatedAt, x.CardLabel, x.Quantity, x.UnitPrice, x.Amount, Status = x.Status.ToString() }),
            },
            Transactions = scoped.Select(x => new
            {
                x.Id,
                Category = x.Category.ToString(),
                Status = x.Status.ToString(),
                x.Amount,
                x.Currency,
                At = x.IncurredAt ?? x.CreatedAt,
                x.Location,
                x.CountryCode,
                x.PaymentMethod,
                x.CardLabel,
                x.Quantity,
                x.Unit,
                x.UnitPrice,
                x.OdometerKm,
                x.Notes,
                x.TripId,
                TripNumber = TripNumber(x.TripId),
                Vehicle = Registration(x.VehicleId),
                Driver = drivers.FirstOrDefault(d => d.Id == x.DriverId)?.FullName,
                x.ReceiptFileId,
            }),
            Options = new
            {
                Trips = trips.Where(t => dispatchMode || driver is null || t.DriverId == driver.Id)
                    .Select(t => new { t.Id, t.TripNumber, t.VehicleId, Status = t.Status.ToString() }),
                Vehicles = vehicles.Where(v => v.Type != VehicleType.Trailer).OrderBy(v => v.Registration).Select(v => new { v.Id, v.Registration, v.OdometerKm }),
                Cards = vehicles.OrderBy(v => v.Registration)
                    .SelectMany(v => (v.PaymentCards.Count > 0 ? v.PaymentCards : v.FuelCard is { Length: > 0 } legacy ? [legacy] : [])
                        .Select(label => new { Label = label, Vehicle = v.Registration, Active = v.Status != VehicleStatus.OutOfService })),
            },
        });
    }

    /// <summary>
    /// The /finance page built on the server (Pages/Finance): the same data and the same choice of
    /// driver and trips as OverviewAsync, with totals per currency and every label resolved.
    /// </summary>
    public async Task<FinanceBoard> BoardAsync(string? mode, CancellationToken ct, Guid? driverId = null)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var data = await LoadAsync(c, driverId, mode ?? "", ct).ConfigureAwait(false);
        var companySummary = current.IsAdministrator ? await CompanySummaryAsync(c, ct).ConfigureAwait(false) : null;
        return FinanceBoardBuilder.Build(data, DateTimeOffset.UtcNow, companySummary);
    }

    private async Task<FinanceCompanySummary> CompanySummaryAsync(Guid companyId, CancellationToken ct)
    {
        var drivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == companyId)
            .Select(x => new { x.Id, x.DispatcherUserId }).ToListAsync(ct).ConfigureAwait(false);
        var dispatcherRoleIds = db.Roles.Where(x => x.NormalizedName == "DISPATCHER").Select(x => x.Id);
        var dispatcherUserIds = db.UserRoles.Where(x => dispatcherRoleIds.Contains(x.RoleId)).Select(x => x.UserId);
        var assignedDispatcherIds = drivers.Where(x => x.DispatcherUserId != null).Select(x => x.DispatcherUserId!.Value).Distinct().ToList();
        var dispatchers = await db.Users.AsNoTracking()
            .Where(x => x.CompanyId == companyId && (dispatcherUserIds.Contains(x.Id) || assignedDispatcherIds.Contains(x.Id)))
            .OrderBy(x => x.DisplayName)
            .Select(x => new { x.Id, x.DisplayName })
            .ToListAsync(ct).ConfigureAwait(false);
        var groups = dispatchers.ToDictionary(x => x.Id, x => new FinanceStats(x.DisplayName));
        var unassigned = new FinanceStats("Nedodeljeno");
        var dispatcherByDriver = new Dictionary<Guid, Guid>();
        foreach (var driver in drivers)
        {
            if (driver.DispatcherUserId is Guid dispatcherId && groups.ContainsKey(dispatcherId))
            {
                dispatcherByDriver[driver.Id] = dispatcherId;
                groups[dispatcherId].DriverCount++;
            }
            else
            {
                unassigned.DriverCount++;
            }
        }

        var tripDrivers = await db.Trips.AsNoTracking().Where(x => x.CompanyId == companyId)
            .Select(x => new { x.Id, x.DriverId }).ToDictionaryAsync(x => x.Id, x => x.DriverId, ct).ConfigureAwait(false);
        var tripCounts = await db.Trips.AsNoTracking().Where(x => x.CompanyId == companyId)
            .GroupBy(x => x.DriverId)
            .Select(g => new { DriverId = g.Key, Count = g.Count() })
            .ToListAsync(ct).ConfigureAwait(false);
        foreach (var tripCount in tripCounts)
        {
            var destination = tripCount.DriverId is Guid driverId && dispatcherByDriver.TryGetValue(driverId, out var dispatcherId)
                ? groups[dispatcherId]
                : unassigned;
            destination.TripCount += tripCount.Count;
        }

        var costGroups = await db.TransportCosts.AsNoTracking().Where(x => x.CompanyId == companyId)
            .GroupBy(x => new { x.DriverId, x.TripId, x.Category, x.Status, x.Currency })
            .Select(g => new { g.Key.DriverId, g.Key.TripId, g.Key.Category, g.Key.Status, g.Key.Currency, Amount = g.Sum(x => x.Amount), Count = g.Count() })
            .ToListAsync(ct).ConfigureAwait(false);
        foreach (var cost in costGroups)
        {
            if (cost.Status == TransportCostStatus.Rejected)
            {
                continue;
            }

            var driverId = cost.DriverId ?? (cost.TripId is Guid tripId && tripDrivers.TryGetValue(tripId, out var tripDriverId) ? tripDriverId : null);
            var destination = driverId is Guid assignedDriverId && dispatcherByDriver.TryGetValue(assignedDriverId, out var dispatcherId)
                ? groups[dispatcherId]
                : unassigned;
            destination.CostCount += cost.Count;
            if (cost.Status == TransportCostStatus.Pending)
            {
                destination.PendingCount += cost.Count;
                destination.PendingAmounts.Add(new CurrencyAmount(CurrencyCode(cost.Currency), cost.Amount));
            }
            else if (cost.Status is TransportCostStatus.Approved or TransportCostStatus.Paid &&
                     cost.Category is not (TransportCostCategory.Allowance or TransportCostCategory.Payment))
            {
                destination.SpentAmounts.Add(new CurrencyAmount(CurrencyCode(cost.Currency), cost.Amount));
            }
        }

        var dispatcherRows = groups.Select(x => x.Value.ToDispatcherSummary(x.Key))
            .OrderByDescending(x => x.DriverCount).ThenBy(x => x.DispatcherName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (unassigned.DriverCount > 0 || unassigned.TripCount > 0 || unassigned.CostCount > 0)
        {
            dispatcherRows.Add(unassigned.ToDispatcherSummary(null));
        }

        var all = groups.Values.Append(unassigned).ToList();
        return new FinanceCompanySummary(
            drivers.Count,
            await db.Vehicles.CountAsync(x => x.CompanyId == companyId && x.Type != VehicleType.Trailer, ct).ConfigureAwait(false),
            tripCounts.Sum(x => x.Count),
            all.Sum(x => x.CostCount),
            all.Sum(x => x.PendingCount),
            CurrencyTotals.Of(all.SelectMany(x => x.SpentAmounts)),
            CurrencyTotals.Of(all.SelectMany(x => x.PendingAmounts)),
            dispatcherRows);
    }

    private static string CurrencyCode(string? currency)
        => string.IsNullOrWhiteSpace(currency) ? "EUR" : currency.Trim().ToUpperInvariant();

    private sealed class FinanceStats(string name)
    {
        public int DriverCount { get; set; }
        public int TripCount { get; set; }
        public int CostCount { get; set; }
        public int PendingCount { get; set; }
        public List<CurrencyAmount> SpentAmounts { get; } = [];
        public List<CurrencyAmount> PendingAmounts { get; } = [];

        public FinanceDispatcherSummary ToDispatcherSummary(Guid? dispatcherUserId) => new(
            dispatcherUserId, name, DriverCount, TripCount, CostCount, PendingCount,
            CurrencyTotals.Of(SpentAmounts), CurrencyTotals.Of(PendingAmounts));
    }

    /// <summary>What both the overview and the board are made of: rows of the company the user may see, and whose view it is.</summary>
    private async Task<FinanceData> LoadAsync(Guid c, Guid? driverId, string mode, CancellationToken ct)
    {
        HashSet<Guid>? dispatcherDriverIds = !FinanceAccess.AssignedOnly(current)
            ? null
            : await db.Drivers.AsNoTracking().Where(x => x.CompanyId == c && x.DispatcherUserId == current.UserId)
                .Select(x => x.Id).ToHashSetAsync(ct).ConfigureAwait(false);
        var driversQuery = db.Drivers.AsNoTracking().Where(x => x.CompanyId == c);
        if (dispatcherDriverIds is not null)
        {
            driversQuery = driversQuery.Where(x => dispatcherDriverIds.Contains(x.Id));
        }

        var drivers = await driversQuery.OrderBy(x => x.FullName).ToListAsync(ct);
        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == c).ToListAsync(ct);
        var tripsQuery = db.Trips.AsNoTracking().Where(x => x.CompanyId == c);
        if (dispatcherDriverIds is not null)
        {
            tripsQuery = tripsQuery.Where(x => x.DriverId != null && dispatcherDriverIds.Contains(x.DriverId.Value));
        }

        var trips = await tripsQuery.OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        var costs = await FinanceAccess.Costs(db, current).AsNoTracking()
            .OrderByDescending(x => x.IncurredAt ?? x.CreatedAt).ToListAsync(ct);
        var orderIds = trips.Select(x => x.TransportOrderId).Distinct().ToList();
        var orders = await db.TransportOrders.AsNoTracking().Where(x => x.CompanyId == c && orderIds.Contains(x.Id)).ToListAsync(ct).ConfigureAwait(false);
        var stops = await db.TransportStops.AsNoTracking().Where(x => x.CompanyId == c && orderIds.Contains(x.TransportOrderId)).OrderBy(x => x.Sequence).ToListAsync(ct);

        // Own view of a driver account; otherwise the chosen driver or the one on an active trip.
        var me = FinanceAccess.IsStaff(current) ? null : drivers.FirstOrDefault(x => x.UserId == current.UserId);
        // Someone else's costs only with a finance or dispatch permission.
        if (me is null && !FinanceAccess.IsStaff(current))
        {
            throw new PermissionDeniedException();
        }

        if (driverId is not null && (me is not null ? me.Id != driverId : !drivers.Any(x => x.Id == driverId)))
            throw new PermissionDeniedException();
        var dispatchMode = me is null && driverId is null;
        var driver = me ?? (driverId is { } selected ? drivers.Single(x => x.Id == selected) : null);

        return new FinanceData(drivers, vehicles, trips, orders, costs, stops, me, driver, dispatchMode,
            FinanceAccess.CanReview(current));
    }

}
