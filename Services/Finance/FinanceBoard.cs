using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Finance;

/// <summary>
/// The Finansije page, built on the server: whose view it is, counters, the active and the
/// previous trip, the fuel card, the balance and one row per cost with everything shown.
/// Amounts of different currencies are never added together: every total is per currency.
/// </summary>
public sealed record FinanceBoard(
    bool DispatchMode,
    bool IsDriverAccount,
    // Administrator or dispatcher: pending costs get "Odobri" and "Odbij".
    bool CanReview,
    FinanceDriver? Driver,
    FinanceKpi Kpi,
    FinanceTripCard? ActiveTrip,
    FinanceTripCard? PreviousTrip,
    FinanceFuelCard? FuelCard,
    FinanceBalance Balance,
    IReadOnlyList<FinanceRow> Rows,
    IReadOnlyList<FinancePaymentCard> Cards,
    IReadOnlyList<FinanceOption> TripOptions,
    IReadOnlyList<FinanceOption> VehicleOptions)
{
    public FinanceCompanySummary? CompanySummary { get; init; }
    public IReadOnlyList<FinanceOption> DriverOptions { get; init; } = [];
    public IReadOnlyList<FinanceDriverSummary> DriverSummaries { get; init; } = [];

    /// <summary>The first costs waiting for a check, for the side list.</summary>
    public IEnumerable<FinanceRow> Pending => Rows.Where(x => x.Status == nameof(TransportCostStatus.Pending)).Take(6);
}

public sealed record FinanceDriverSummary(Guid? DriverId, string Driver, int Count, int PendingCount,
    CurrencyTotals Approved, CurrencyTotals Pending);

public sealed record FinanceCompanySummary(
    int Drivers,
    int Vehicles,
    int Trips,
    int CostCount,
    int PendingCount,
    CurrencyTotals Spent,
    CurrencyTotals Pending,
    IReadOnlyList<FinanceDispatcherSummary> Dispatchers);

public sealed record FinanceDispatcherSummary(
    Guid? DispatcherUserId,
    string DispatcherName,
    int DriverCount,
    int TripCount,
    int CostCount,
    int PendingCount,
    CurrencyTotals Spent,
    CurrencyTotals Pending);

/// <summary>One amount in one currency.</summary>
public sealed record CurrencyAmount(string Currency, decimal Amount)
{
    public string Text => DisplayFormat.Number(Amount, 2, Currency);

    /// <summary>"+1.250,00 EUR" / "-40,00 EUR"; zero has no sign.</summary>
    public string Signed => (Amount > 0 ? "+" : "") + Text;
}

/// <summary>A total kept apart per currency, EUR first; never empty (zero in the default currency).</summary>
public sealed record CurrencyTotals(IReadOnlyList<CurrencyAmount> Items)
{
    /// <summary>"1.250,00 EUR · 34.000,00 RSD".</summary>
    public string Text => string.Join(" · ", Items.Select(x => x.Text));

    public string Signed => string.Join(" · ", Items.Select(x => x.Signed));

    public bool AnyNegative => Items.Any(x => x.Amount < 0);

    /// <summary>The same amounts with the opposite sign (money paid out).</summary>
    public CurrencyTotals Negated => new(Items.Select(x => x with { Amount = -x.Amount }).ToList());

    public decimal In(string currency) => Items.FirstOrDefault(x => x.Currency == currency)?.Amount ?? 0;

    public static CurrencyTotals Of(IEnumerable<CurrencyAmount> amounts, string defaultCurrency = "EUR")
    {
        var items = amounts.GroupBy(x => x.Currency)
            .Select(g => new CurrencyAmount(g.Key, g.Sum(x => x.Amount)))
            .OrderBy(x => x.Currency == "EUR" ? 0 : 1).ThenBy(x => x.Currency, StringComparer.Ordinal)
            .ToList();
        return new CurrencyTotals(items.Count > 0 ? items : [new CurrencyAmount(defaultCurrency, 0)]);
    }
}

public sealed record FinanceDriver(Guid Id, string FullName, string? EmployeeNumber, string Initials);

/// <summary>
/// Balance: what the company owes the driver (allowances and costs he paid himself, approved
/// or paid out) minus payouts. Remaining and net are in the currency of the trip's budget.
/// </summary>
public sealed record FinanceKpi(
    CurrencyTotals Balance,
    CurrencyTotals MonthDelta,
    CurrencyAmount? ActiveRemaining,
    string? ActiveTripNumber,
    CurrencyAmount? PreviousNet,
    string? PreviousTripNumber,
    CurrencyTotals TripCosts,
    int TripCostCount,
    CurrencyTotals PendingAmount,
    int PendingCount);

/// <summary>
/// A trip with its budget. The budget is in the trip's currency: only costs in that currency
/// are set against it (Remaining, UsedPercent); the others are listed in OutsideBudget.
/// </summary>
public sealed record FinanceTripCard(
    Guid Id,
    string? Number,
    string Route,
    string StatusLabel,
    Guid? VehicleId,
    string? Vehicle,
    Guid? DriverId,
    string? Driver,
    DateTimeOffset? StartedAt,
    DateTimeOffset? PlannedArrivalAt,
    CurrencyAmount? Budget,
    CurrencyTotals Spent,
    CurrencyAmount? Remaining,
    decimal UsedPercent,
    CurrencyTotals? OutsideBudget,
    CurrencyTotals Fuel,
    CurrencyTotals Toll,
    CurrencyTotals Parking,
    CurrencyTotals Other)
{
    public CurrencyAmount? AdvanceEur { get; init; }
    public CurrencyAmount? AdvanceRsd { get; init; }
}

/// <summary>The fuel card of the vehicle and the fuel bought on the active trip.</summary>
public sealed record FinanceFuelCard(
    string Provider,
    string LastDigits,
    string Vehicle,
    string? Driver,
    bool Active,
    decimal Liters,
    CurrencyTotals Amount,
    // "1,452 EUR/L", per currency; null without fuel.
    string? AveragePrice,
    IReadOnlyList<FinanceFuelRow> Transactions);

public sealed record FinanceFuelRow(
    string Title,
    DateTimeOffset At,
    string? CountryCode,
    string? CardLabel,
    decimal Liters,
    string UnitPrice,
    CurrencyAmount Amount,
    string StatusLabel,
    string StatusCss);

/// <summary>Driver's balance; CashAdvances is not recorded yet (always zero, as in the API).</summary>
public sealed record FinanceBalance(CurrencyTotals Receivables, CurrencyTotals Payments, CurrencyTotals Total);

/// <summary>One cost of the ledger.</summary>
public sealed record FinanceRow(
    Guid Id,
    string CategoryLabel,
    // Value of the category filter: fuel, toll, parking, allowance, payment, other.
    string CategoryGroup,
    string IconCss,
    string Icon,
    string Title,
    string Detail,
    string Status,
    string StatusLabel,
    string StatusCss,
    string PaymentLabel,
    string? PaymentMethodLabel,
    string? CardLabel,
    DateTimeOffset At,
    CurrencyAmount Amount,
    // An allowance is owed to the driver ("+"); every other row is money spent or paid out ("-").
    bool Positive,
    Guid? TripId,
    string? TripNumber,
    Guid? VehicleId,
    string? Vehicle,
    Guid? DriverId,
    string? Driver,
    Guid? ReceiptFileId,
    string? Notes)
{
    public string AmountText => (Positive ? "+" : "-") + Amount.Text;
    public string? CountryCode { get; init; }
    public decimal Quantity { get; init; }
    public string? Unit { get; init; }
    public decimal UnitPrice { get; init; }
    public int? OdometerKm { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>The fields the "Novi trošak" form needs to open this row for correction.</summary>
    public FinanceRowEdit? Edit { get; init; }
}

/// <summary>One recorded cost as the edit form receives it (raw values, not labels).</summary>
public sealed record FinanceRowEdit(
    Guid Id,
    string Category,
    decimal Amount,
    string Currency,
    string? PaymentMethod,
    string? CardLabel,
    string? Notes,
    string? Location,
    DateTimeOffset IncurredAt,
    Guid? TripId,
    Guid? VehicleId,
    decimal Quantity,
    decimal UnitPrice,
    int? OdometerKm,
    string Status);

/// <summary>A payment card written on a vehicle.</summary>
public sealed record FinancePaymentCard(string Label, string Logo, string LogoCss, string Kind, string Vehicle, bool Active);

/// <summary>A choice of the "Novi trošak" form.</summary>
public sealed record FinanceOption(Guid Id, string Label, bool Selected);

/// <summary>What the overview and the board are made of: rows of the company the user may see, and whose view it is.</summary>
public sealed record FinanceData(
    List<Driver> Drivers,
    List<Vehicle> Vehicles,
    // Newest first.
    List<Trip> Trips,
    List<TransportOrder> Orders,
    // Newest first, at most 1000.
    List<TransportCost> Costs,
    List<TransportStop> Stops,
    // The signed-in user's own driver record, when the account is a driver.
    Driver? Me,
    Driver? Driver,
    bool DispatchMode,
    bool CanReview);

public static class FinanceBoardBuilder
{
    // Paid by the driver: the company owes it back (with allowances, minus payouts).
    private static readonly string[] DriverPaid = ["cash", "driver-card"];

    public static FinanceBoard Build(FinanceData data, DateTimeOffset now, FinanceCompanySummary? companySummary = null)
    {
        var driver = data.DispatchMode ? null : data.Driver;
        var drivers = data.Drivers.ToDictionary(x => x.Id);
        var vehicles = data.Vehicles.ToDictionary(x => x.Id);
        var trips = data.Trips.ToDictionary(x => x.Id);
        var orders = data.Orders.ToDictionary(x => x.Id);

        var driverTrips = data.Trips.Where(t => driver is not null && t.DriverId == driver.Id).ToList();
        var activeTrip = driverTrips.FirstOrDefault(t => t.Status is TripStatus.Active or TripStatus.Paused)
                         ?? driverTrips.FirstOrDefault(t => t.Status == TripStatus.Planned);
        var previousTrip = driverTrips.Where(t => t.Status == TripStatus.Completed).OrderByDescending(t => t.CompletedAt).FirstOrDefault();

        var allRows = data.Costs.Select(x => Row(x, drivers, vehicles, trips)).ToList();
        var selectedIds = allRows.Where(x => driver is not null && x.DriverId == driver.Id).Select(x => x.Id).ToHashSet();
        var scoped = data.DispatchMode ? data.Costs : data.Costs.Where(x => selectedIds.Contains(x.Id)).ToList();
        var counted = scoped.Where(x => x.Status != TransportCostStatus.Rejected).ToList();
        var settled = counted.Where(x => x.Status is TransportCostStatus.Approved or TransportCostStatus.Paid).ToList();
        var pending = scoped.Where(x => x.Status == TransportCostStatus.Pending).ToList();
        var activeCosts = activeTrip is null ? [] : data.Costs.Where(x =>
            (x.TripId is not null ? x.TripId == activeTrip.Id : x.TransportOrderId == activeTrip.TransportOrderId)
            && x.Status != TransportCostStatus.Rejected).ToList();

        var local = DisplayFormat.Local(now);
        var monthStart = new DateTimeOffset(local.Year, local.Month, 1, 0, 0, 0, local.Offset);

        var receivables = settled.Where(x => x.Category == TransportCostCategory.Allowance || (x.Category != TransportCostCategory.Payment && DriverPaid.Contains(x.PaymentMethod))).ToList();
        var payments = settled.Where(x => x.Category == TransportCostCategory.Payment).ToList();
        CurrencyTotals Balance(Func<TransportCost, bool> filter) => CurrencyTotals.Of(
            receivables.Where(filter).Select(Money).Concat(payments.Where(filter).Select(x => new CurrencyAmount(Code(x.Currency), -x.Amount))));

        var active = activeTrip is null ? null : TripCard(activeTrip, data, drivers, vehicles, orders);
        var previous = previousTrip is null ? null : TripCard(previousTrip, data, drivers, vehicles, orders);

        var vehicle = (activeTrip?.VehicleId ?? driver?.CurrentVehicleId) is { } vehicleId ? vehicles.GetValueOrDefault(vehicleId) : null;
        var fuel = activeCosts.Where(x => x.Category == TransportCostCategory.Fuel).ToList();

        return new FinanceBoard(
            data.DispatchMode,
            data.Me is not null,
            data.CanReview,
            driver is null ? null : new FinanceDriver(driver.Id, driver.FullName, Clean(driver.EmployeeNumber), Initials(driver.FullName)),
            new FinanceKpi(
                Balance(_ => true),
                Balance(x => (x.IncurredAt ?? x.CreatedAt) >= monthStart),
                active?.Remaining,
                activeTrip?.TripNumber,
                previous?.Remaining,
                previousTrip?.TripNumber,
                active?.Spent ?? CurrencyTotals.Of([]),
                activeCosts.Count(x => x.Category is not (TransportCostCategory.Allowance or TransportCostCategory.Payment)),
                CurrencyTotals.Of(pending.Select(Money)),
                pending.Count),
            active,
            previous,
            vehicle is null ? null : FuelCard(vehicle, driver, fuel),
            new FinanceBalance(CurrencyTotals.Of(receivables.Select(Money)), CurrencyTotals.Of(payments.Select(Money)), Balance(_ => true)),
            allRows.Where(x => data.DispatchMode || selectedIds.Contains(x.Id)).ToList(),
            data.Vehicles.SelectMany(v => (v.PaymentCards.Count > 0 ? v.PaymentCards : v.FuelCard is { Length: > 0 } legacy ? [legacy] : [])
                .Select(label => PaymentCard(v, label))).OrderBy(x => x.Label, StringComparer.CurrentCultureIgnoreCase).ToList(),
            TripOptions(data.Trips.Where(t => data.DispatchMode || driver is null || t.DriverId == driver.Id).ToList(), !data.DispatchMode),
            data.Vehicles.Where(v => v.Type != VehicleType.Trailer).OrderBy(v => v.Registration).Select(v => new FinanceOption(v.Id, v.Registration, false)).ToList())
        {
            CompanySummary = companySummary,
            DriverOptions = data.Me is null ? data.Drivers.Select(x => new FinanceOption(x.Id, x.FullName, x.Id == driver?.Id)).ToList() : [],
            DriverSummaries = data.Me is null ? allRows.GroupBy(x => x.DriverId).Select(group => new FinanceDriverSummary(
                group.Key, group.First().Driver ?? "Bez vozača", group.Count(), group.Count(x => x.Status == "Pending"),
                CurrencyTotals.Of(group.Where(x => x.Status is "Approved" or "Paid").Select(x => x.Amount)),
                CurrencyTotals.Of(group.Where(x => x.Status == "Pending").Select(x => x.Amount))))
                .OrderBy(x => x.Driver).ToList() : [],
        };
    }

    private static FinanceTripCard TripCard(Trip trip, FinanceData data, Dictionary<Guid, Driver> drivers,
        Dictionary<Guid, Vehicle> vehicles, Dictionary<Guid, TransportOrder> orders)
    {
        var currency = Code(trip.Currency);
        var order = orders.GetValueOrDefault(trip.TransportOrderId);
        // Costs of the trip from every driver; allowances and payouts are not trip costs.
        var costs = data.Costs
            .Where(x => (x.TripId is not null ? x.TripId == trip.Id : x.TransportOrderId == trip.TransportOrderId)
                && x.Status != TransportCostStatus.Rejected && x.Category is not (TransportCostCategory.Allowance or TransportCostCategory.Payment))
            .ToList();
        var spent = CurrencyTotals.Of(costs.Select(Money), currency);
        var outside = costs.Where(x => Code(x.Currency) != currency).ToList();
        var budget = trip.BudgetAmount;

        CurrencyTotals Group(string group) => CurrencyTotals.Of(costs.Where(x => CostLabels.Group(x.Category.ToString()) == group).Select(Money), currency);

        return new FinanceTripCard(
            trip.Id,
            trip.TripNumber,
            string.Join(" → ", data.Stops.Where(s => s.TransportOrderId == trip.TransportOrderId).Select(s => s.City ?? s.Name)),
            TripLabels.Status(trip.Status.ToString()),
            trip.VehicleId,
            trip.VehicleId is { } vehicleId ? vehicles.GetValueOrDefault(vehicleId)?.Registration : null,
            trip.DriverId,
            trip.DriverId is { } driverId ? drivers.GetValueOrDefault(driverId)?.FullName : null,
            trip.StartedAt ?? trip.PlannedStartAt,
            trip.PlannedArrivalAt,
            budget is { } b ? new CurrencyAmount(currency, b) : null,
            spent,
            budget is { } total ? new CurrencyAmount(currency, total - spent.In(currency)) : null,
            budget is > 0 ? Math.Clamp(Math.Round(spent.In(currency) / budget.Value * 100, 1), 0, 100) : 0,
            outside.Count > 0 ? CurrencyTotals.Of(outside.Select(Money)) : null,
            Group("fuel"),
            Group("toll"),
            Group("parking"),
            Group("other"))
        {
            AdvanceEur = order?.AdvanceAmountEur is { } advanceEur ? new CurrencyAmount("EUR", advanceEur) : null,
            AdvanceRsd = order?.AdvanceAmountRsd is { } advanceRsd ? new CurrencyAmount("RSD", advanceRsd) : null,
        };
    }

    private static FinanceFuelCard FuelCard(Vehicle vehicle, Driver? driver, List<TransportCost> fuel)
    {
        var label = Clean(vehicle.PaymentCards.FirstOrDefault() ?? vehicle.FuelCard) ?? "";
        var digits = label.Length >= 4 && label[^4..].All(char.IsAsciiDigit) ? label[^4..] : "••••";
        var average = fuel.Where(x => x.Quantity > 0).GroupBy(x => Code(x.Currency))
            .OrderBy(g => g.Key == "EUR" ? 0 : 1).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => DisplayFormat.Number(g.Sum(x => x.Amount) / g.Sum(x => x.Quantity), 3, g.Key + "/L"))
            .ToList();

        return new FinanceFuelCard(
            label.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "—",
            digits,
            vehicle.Registration,
            driver?.FullName,
            vehicle.Status != VehicleStatus.OutOfService,
            fuel.Sum(x => x.Quantity),
            CurrencyTotals.Of(fuel.Select(Money)),
            average.Count > 0 ? string.Join(" · ", average) : null,
            fuel.Select(x =>
            {
                var (statusLabel, statusCss) = Status(x.Status);
                return new FinanceFuelRow(Clean(x.Location) ?? "Gorivo", x.IncurredAt ?? x.CreatedAt, Clean(x.CountryCode), Clean(x.CardLabel), x.Quantity,
                    DisplayFormat.Number(x.UnitPrice, 3, Code(x.Currency) + "/L"), Money(x), statusLabel, statusCss);
            }).ToList());
    }

    private static FinanceRow Row(TransportCost x, Dictionary<Guid, Driver> drivers, Dictionary<Guid, Vehicle> vehicles, Dictionary<Guid, Trip> trips)
    {
        var trip = x.TripId is { } explicitTrip ? trips.GetValueOrDefault(explicitTrip)
            : trips.Values.FirstOrDefault(t => x.TransportOrderId is not null && t.TransportOrderId == x.TransportOrderId);
        var driverId = x.DriverId ?? trip?.DriverId;
        var vehicleId = x.VehicleId ?? trip?.VehicleId;
        var category = x.Category.ToString();
        var name = CostLabels.Category(category);
        var (iconCss, icon) = CostLabels.Icon(category);
        var (statusLabel, statusCss) = Status(x.Status);
        var method = Clean(x.PaymentMethod) is { } m ? CostLabels.Payment(m) : null;
        var card = Clean(x.CardLabel);

        return new FinanceRow(
            x.Id,
            name,
            CostLabels.Group(category),
            iconCss,
            icon,
            Clean(x.Location) ?? name,
            x.Category is TransportCostCategory.Fuel or TransportCostCategory.AdBlue ? $"{name} · {DisplayFormat.Number(x.Quantity, 2, "L")}" : name,
            x.Status.ToString(),
            statusLabel,
            statusCss,
            card ?? method ?? "—",
            method,
            card,
            x.IncurredAt ?? x.CreatedAt,
            Money(x),
            x.Category == TransportCostCategory.Allowance,
            x.TripId ?? trip?.Id,
            trip?.TripNumber,
            vehicleId,
            vehicleId is { } v ? vehicles.GetValueOrDefault(v)?.Registration : null,
            driverId,
            driverId is { } d ? drivers.GetValueOrDefault(d)?.FullName : null,
            x.ReceiptFileId,
            Clean(x.Notes))
        {
            CountryCode = x.CountryCode, Quantity = x.Quantity, Unit = x.Unit,
            UnitPrice = x.UnitPrice, OdometerKm = x.OdometerKm, CreatedAt = x.CreatedAt,
            Edit = new FinanceRowEdit(x.Id, category, x.Amount, Code(x.Currency), Clean(x.PaymentMethod), card,
                Clean(x.Notes), Clean(x.Location), x.IncurredAt ?? x.CreatedAt, x.TripId ?? trip?.Id, x.VehicleId ?? trip?.VehicleId,
                x.Quantity, x.UnitPrice, x.OdometerKm, x.Status.ToString()),
        };
    }

    private static FinancePaymentCard PaymentCard(Vehicle vehicle, string cardLabel)
    {
        var label = cardLabel.Trim();
        var provider = label.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        var company = provider.Equals("company", StringComparison.OrdinalIgnoreCase);
        return new FinancePaymentCard(
            label,
            company ? "VISA" : provider.ToUpperInvariant(),
            company ? "visa" : provider.ToLowerInvariant(),
            company ? "Službena kartica" : "Kartica za gorivo",
            vehicle.Registration,
            vehicle.Status != VehicleStatus.OutOfService);
    }

    // The active trip is offered first: most costs belong to it.
    private static List<FinanceOption> TripOptions(List<Trip> trips, bool selectActive)
    {
        var active = selectActive ? trips.FirstOrDefault(t => t.Status is TripStatus.Active or TripStatus.Paused) : null;
        return trips.Select(t => new FinanceOption(t.Id, Clean(t.TripNumber) ?? t.Id.ToString()[..8], t.Id == active?.Id)).ToList();
    }

    // The page's own badge classes (finance-status-*), with the names every page uses.
    private static (string Label, string Css) Status(TransportCostStatus status) => (CostLabels.Status(status.ToString()).Label, status switch
    {
        TransportCostStatus.Approved => "finance-status-success",
        TransportCostStatus.Paid => "finance-status-info",
        TransportCostStatus.Rejected => "finance-status-danger",
        _ => "finance-status-warning",
    });

    private static CurrencyAmount Money(TransportCost cost) => new(Code(cost.Currency), cost.Amount);

    // Stored as written; rows older than the currency column have none and were entered in EUR.
    private static string Code(string? currency) => string.IsNullOrWhiteSpace(currency) ? "EUR" : currency.Trim().ToUpperInvariant();

    private static string Initials(string name)
    {
        var letters = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => x[..1]).Take(2);
        return string.Concat(letters).ToUpperInvariant() is { Length: > 0 } initials ? initials : "—";
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
