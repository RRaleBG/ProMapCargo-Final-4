using ProMapCargo.Api.Models;
using Money = ProMapCargo.Api.Services.Finance.CurrencyAmount;

namespace ProMapCargo.Api.Services.Transport;

/// <summary>
/// The Transportni nalozi page, built on the server: counters, one row per order with everything
/// shown (labels, places, times, money) and the choices of the customer and pickup filters.
/// Amounts of different currencies are never added together: every total is per currency.
/// </summary>
public sealed record OrderBoard(
    OrderBoardKpi Kpi,
    // Newest first.
    IReadOnlyList<OrderRow> Rows,
    IReadOnlyList<string> Customers,
    IReadOnlyList<string> Pickups)
{
    public int CountOf(string group) => Rows.Count(x => x.Group == group);
}

/// <summary>
/// Counters by group (a late order counts as "delayed", not in its own group). Value is the
/// agreed transport price of the orders that are not cancelled, per currency.
/// </summary>
public sealed record OrderBoardKpi(
    int Total,
    int InTransit,
    int Planned,
    int Delayed,
    // Orders whose delivery is planned for today (Europe/Belgrade), and how many of them are delivered.
    int DeliveriesToday,
    int DeliveredToday,
    CurrencyTotals Value);

/// <summary>A stop as the list and the panel show it.</summary>
public sealed record OrderStop(
    string TypeLabel,
    bool Unloading,
    // City, or the stop's name when the city is not written.
    string Place,
    // "Name, City, RS".
    string FullPlace,
    DateTimeOffset? PlannedAt,
    string StatusLabel);

/// <summary>One order with its trip, stops and money.</summary>
public sealed record OrderRow(
    Guid Id,
    string Number,
    string Customer,
    Guid CustomerId,
    // TransportOrderStatus by name, and its Serbian name.
    string Status,
    string StatusLabel,
    // Value of the status filters: planned, loading, in-transit, delivered, delayed, cancelled.
    string Group,
    string GroupLabel,
    string GroupCss,
    string PriorityLabel,
    string PriorityCss,
    OrderStop? Pickup,
    OrderStop? Delivery,
    IReadOnlyList<OrderStop> Stops,
    string? Cargo,
    bool Hazmat,
    string? Weight,
    string? Pallets,
    string? Volume,
    Money? Price,
    Money? Advance,
    // The driver's share of the price ("16 %") and what it comes to.
    string? DriverShare,
    Money? DriverEarning,
    // Costs written on the order that are not rejected (allowances and payouts are not costs); null without any.
    CurrencyTotals? Costs,
    Guid? TripId,
    string? TripNumber,
    Guid? DriverId,
    string? Driver,
    Guid? VehicleId,
    string? Vehicle,
    string? Progress,
    // Values of the date filter the pickup falls in: "today", "tomorrow", "week" (the next 7 days).
    string When,
    OrderInvoiceLink? Invoice = null)
{
    public Money? AdvanceEur { get; init; }
    public Money? AdvanceRsd { get; init; }
    public int PendingCostCount { get; init; }
    public Guid? PendingCostId { get; init; }
    public CurrencyTotals? PendingCosts { get; init; }
    /// <summary>Lower-case text the search box looks in.</summary>
    public string Search => string.Join(' ', new[] { Number, Customer, Cargo, TripNumber, Vehicle, Driver }
        .Concat(Stops.Select(x => x.FullPlace))
        .Where(x => !string.IsNullOrWhiteSpace(x))).ToLowerInvariant();
}

public sealed record OrderInvoiceLink(Guid Id, string Number, InvoiceStatus Status);

/// <summary>What the board is made of: the company's newest orders and what belongs to them.</summary>
public sealed record OrderBoardData(
    // Newest first.
    List<TransportOrder> Orders,
    List<TransportStop> Stops,
    List<Trip> Trips,
    List<TransportCost> Costs,
    Dictionary<Guid, string> Drivers,
    Dictionary<Guid, string> Vehicles,
    Dictionary<Guid, OrderInvoiceLink>? InvoicesByOrder = null);

public static class OrderBoardBuilder
{
    // A stop is late when its planned time passed this long ago and it is not done.
    private static readonly TimeSpan LateAfter = TimeSpan.FromMinutes(30);

    public static OrderBoard Build(OrderBoardData data, DateTimeOffset now)
    {
        var today = DisplayFormat.Local(now).Date;
        var stops = data.Stops.OrderBy(x => x.Sequence).ToLookup(x => x.TransportOrderId);
        var trips = data.Trips.OrderByDescending(x => x.CreatedAt).ToLookup(x => x.TransportOrderId);
        var tripOrders = data.Trips.ToDictionary(x => x.Id, x => x.TransportOrderId);
        var costs = data.Costs
            .Where(x => x.Status != TransportCostStatus.Rejected && x.Category is not (TransportCostCategory.Allowance or TransportCostCategory.Payment))
            .ToLookup(x => x.TripId is { } tripId ? tripOrders.GetValueOrDefault(tripId) : x.TransportOrderId ?? Guid.Empty);

        var rows = data.Orders.Select(order => Row(order, stops[order.Id].ToList(), trips[order.Id].FirstOrDefault(), costs[order.Id], data, now, today)).ToList();

        var deliveriesToday = rows.Where(x => x.Delivery?.PlannedAt is { } at && DisplayFormat.Local(at).Date == today).ToList();
        return new OrderBoard(
            new OrderBoardKpi(
                rows.Count,
                rows.Count(x => x.Group == "in-transit"),
                rows.Count(x => x.Group == "planned"),
                rows.Count(x => x.Group == "delayed"),
                deliveriesToday.Count,
                deliveriesToday.Count(x => x.Group == "delivered"),
                CurrencyTotals.Of(rows.Where(x => x.Group != "cancelled" && x.Price is not null).Select(x => x.Price!))),
            rows,
            Choices(rows.Select(x => x.Customer)),
            Choices(rows.Select(x => x.Pickup?.Place)));
    }

    private static OrderRow Row(TransportOrder order, List<TransportStop> stops, Trip? trip, IEnumerable<TransportCost> costs, OrderBoardData data, DateTimeOffset now, DateTime today)
    {
        var currency = Code(order.Currency);
        var pickup = stops.FirstOrDefault(x => x.Type is TransportStopType.Loading or TransportStopType.LoadingAndUnloading) ?? stops.FirstOrDefault();
        var delivery = stops.LastOrDefault(x => x.Type is TransportStopType.Unloading or TransportStopType.LoadingAndUnloading) ?? stops.LastOrDefault();

        var group = OrderLabels.Group(order.Status);

        // The order's own status is not moved when the driver starts the trip (it stays
        // "Assigned"), so an order on the road read "Planirano". The running trip says where
        // the order really is.
        if (group == "planned" && trip is { Status: TripStatus.Active or TripStatus.Paused })
        {
            group = trip.ExecutionState is TripExecutionState.Loading or TripExecutionState.Loaded or TripExecutionState.ReadyForDeparture
                ? "loading"
                : "in-transit";
        }
        else if (group is "planned" or "loading" or "in-transit" && trip is { Status: TripStatus.Completed })
        {
            group = "delivered";
        }

        var late = stops.Any(x => x.Status is not (TransportStopStatus.Completed or TransportStopStatus.Skipped) && x.PlannedAt < now - LateAfter);
        if (late && group is not ("delivered" or "cancelled")) group = "delayed";
        var (groupLabel, groupCss) = OrderLabels.GroupBadge(group);
        var (priorityLabel, priorityCss) = OrderLabels.Priority(order.Priority);

        var earning = TripFinance.DriverEarning(order);
        var costList = costs.Select(x => new Money(Code(x.Currency), x.Amount)).ToList();

        return new OrderRow(
            order.Id,
            order.OrderNumber,
            order.CustomerName,
            order.CustomerId ?? Guid.Empty,
            order.Status.ToString(),
            OrderLabels.Status(order.Status),
            group,
            groupLabel,
            groupCss,
            priorityLabel,
            priorityCss,
            pickup is null ? null : Stop(pickup),
            delivery is null ? null : Stop(delivery),
            stops.Select(Stop).ToList(),
            Clean(order.CargoDescription),
            order.Hazmat,
            order.CargoWeightTons is { } tons ? Quantity(tons, "t") : null,
            order.Pallets is { } pallets ? Pieces(pallets) : null,
            order.CargoVolumeM3 is { } volume ? Quantity(volume, "m³") : null,
            order.TransportPrice is { } price ? new Money(currency, price) : null,
            order.AdvanceAmount is { } advance ? new Money(currency, advance) : null,
            order.DriverEarningPercent is { } percent ? Quantity(percent, "%") : null,
            earning is { } share ? new Money(currency, share) : null,
            costList.Count > 0 ? CurrencyTotals.Of(costList) : null,
            trip?.Id,
            Clean(trip?.TripNumber),
            order.DriverId,
            order.DriverId is { } driverId ? data.Drivers.GetValueOrDefault(driverId) : null,
            order.VehicleId,
            order.VehicleId is { } vehicleId ? data.Vehicles.GetValueOrDefault(vehicleId) : null,
            trip is null ? null : Quantity((decimal)Math.Round(trip.RouteProgressPercent), "%"),
            When(pickup?.PlannedAt, today),
            data.InvoicesByOrder?.GetValueOrDefault(order.Id))
        {
            PendingCostCount = costs.Count(x => x.Status == TransportCostStatus.Pending),
            PendingCostId = costs.FirstOrDefault(x => x.Status == TransportCostStatus.Pending)?.Id,
            PendingCosts = costs.Any(x => x.Status == TransportCostStatus.Pending)
                ? CurrencyTotals.Of(costs.Where(x => x.Status == TransportCostStatus.Pending).Select(x => new Money(Code(x.Currency), x.Amount))) : null,
            AdvanceEur = order.AdvanceAmountEur is { } advanceEur ? new Money("EUR", advanceEur) : null,
            AdvanceRsd = order.AdvanceAmountRsd is { } advanceRsd ? new Money("RSD", advanceRsd) : null,
        };
    }

    private static OrderStop Stop(TransportStop stop) => new(
        TripLabels.StopType(stop.Type.ToString()),
        stop.Type is TransportStopType.Unloading or TransportStopType.LoadingAndUnloading,
        Clean(stop.City) ?? stop.Name,
        string.Join(", ", new[] { stop.Name, stop.City, stop.CountryCode }.Where(x => !string.IsNullOrWhiteSpace(x))),
        stop.PlannedAt,
        TripLabels.StopStatus(stop.Status.ToString()));

    private static string When(DateTimeOffset? plannedAt, DateTime today)
    {
        if (plannedAt is not { } at) return "";
        var days = (DisplayFormat.Local(at).Date - today).Days;
        return days switch
        {
            0 => "today week",
            1 => "tomorrow week",
            > 1 and < 7 => "week",
            _ => "",
        };
    }

    private static List<string> Choices(IEnumerable<string?> values) => values
        .Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!)
        .Distinct().OrderBy(x => x, StringComparer.Create(DisplayFormat.Culture, ignoreCase: true)).ToList();

    // "18 t", "18,5 t": as many decimals as were entered, at most two.
    private static string Quantity(decimal value, string unit) => value.ToString("#,0.##", DisplayFormat.Culture) + " " + unit;

    // 1 paleta, 2 palete, 5 paleta.
    private static string Pieces(int n) => $"{n} {(n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? "palete" : "paleta")}";

    // Stored as written; an empty currency was entered in EUR.
    private static string Code(string? currency) => string.IsNullOrWhiteSpace(currency) ? "EUR" : currency.Trim().ToUpperInvariant();

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
