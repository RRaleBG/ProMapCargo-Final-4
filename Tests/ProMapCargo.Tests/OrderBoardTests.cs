using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Tests;

/// <summary>The Transportni nalozi board: groups, Serbian labels, Belgrade dates and money per currency.</summary>
public class OrderBoardTests
{
    // 15.11.2026. 13:00 in Belgrade (UTC+1).
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly List<TransportOrder> orders = [];
    private readonly List<TransportStop> stops = [];
    private readonly List<Trip> trips = [];
    private readonly List<TransportCost> costs = [];
    private readonly Driver driver = new() { Id = Guid.NewGuid(), FullName = "Petar Petrović" };
    private readonly Vehicle truck = new() { Id = Guid.NewGuid(), Registration = "BG 123-AA" };

    private TransportOrder Order(string number, TransportOrderStatus status, decimal? price, string currency, DateTimeOffset? pickupAt, DateTimeOffset? deliveryAt,
        TransportStopStatus pickupStatus = TransportStopStatus.Planned, string customer = "Volvo")
    {
        var order = new TransportOrder
        {
            Id = Guid.NewGuid(), OrderNumber = number, CustomerName = customer, Status = status, TransportPrice = price, Currency = currency,
            DriverId = driver.Id, VehicleId = truck.Id, CreatedAt = Now.AddMinutes(-orders.Count),
        };
        orders.Add(order);
        stops.Add(new TransportStop { Id = Guid.NewGuid(), TransportOrderId = order.Id, Sequence = 1, Type = TransportStopType.Loading, Status = pickupStatus, Name = "Magacin", City = "Novi Sad", CountryCode = "RS", PlannedAt = pickupAt });
        stops.Add(new TransportStop { Id = Guid.NewGuid(), TransportOrderId = order.Id, Sequence = 2, Type = TransportStopType.Unloading, Name = "Volvo", City = "Geteborg", CountryCode = "SE", PlannedAt = deliveryAt });
        trips.Add(new Trip { Id = Guid.NewGuid(), TransportOrderId = order.Id, TripNumber = number, RouteProgressPercent = 41.6 });
        return order;
    }

    private void Cost(TransportOrder order, TransportCostCategory category, decimal amount, string currency, TransportCostStatus status = TransportCostStatus.Approved)
        => costs.Add(new TransportCost { Id = Guid.NewGuid(), TransportOrderId = order.Id, Category = category, Amount = amount, Currency = currency, Status = status });

    private OrderBoard Build() => OrderBoardBuilder.Build(
        new OrderBoardData(orders, stops, trips, costs, new() { [driver.Id] = driver.FullName }, new() { [truck.Id] = truck.Registration }), Now);

    [Fact]
    public void A_pending_cost_belongs_only_to_its_explicit_trip_and_review()
    {
        var first = Order("1", TransportOrderStatus.Assigned, 100m, "EUR", Now, Now);
        var second = Order("2", TransportOrderStatus.Assigned, 100m, "EUR", Now, Now);
        var cost = new TransportCost { Id = Guid.NewGuid(), TripId = trips[0].Id, TransportOrderId = second.Id,
            Category = TransportCostCategory.Fuel, Amount = 25, Currency = "EUR", Status = TransportCostStatus.Pending };
        costs.Add(cost);
        var rows = Build().Rows;
        Assert.Equal(25m, rows.Single(x => x.Id == first.Id).PendingCosts!.In("EUR"));
        Assert.Equal(cost.Id, rows.Single(x => x.Id == first.Id).PendingCostId);
        Assert.Null(rows.Single(x => x.Id == second.Id).Costs);
        cost.Status = TransportCostStatus.Approved;
        Assert.Equal(0, Build().Rows.Single(x => x.Id == first.Id).PendingCostCount);
        Assert.Equal(25m, Build().Rows.Single(x => x.Id == first.Id).Costs!.In("EUR"));
    }

    [Fact]
    public void A_running_trip_decides_the_group_of_an_order_still_marked_assigned()
    {
        var driving = Order("1", TransportOrderStatus.Assigned, 100m, "EUR", Now.AddDays(1), Now.AddDays(2));
        var loading = Order("2", TransportOrderStatus.Assigned, 100m, "EUR", Now.AddDays(1), Now.AddDays(2));
        var finished = Order("3", TransportOrderStatus.Assigned, 100m, "EUR", Now.AddDays(1), Now.AddDays(2));
        Order("4", TransportOrderStatus.Assigned, 100m, "EUR", Now.AddDays(1), Now.AddDays(2));
        Trip Of(TransportOrder order) => trips.Single(x => x.TransportOrderId == order.Id);
        (Of(driving).Status, Of(driving).ExecutionState) = (TripStatus.Active, TripExecutionState.InTransit);
        (Of(loading).Status, Of(loading).ExecutionState) = (TripStatus.Active, TripExecutionState.Loading);
        Of(finished).Status = TripStatus.Completed;

        var board = Build();
        string Group(string number) => board.Rows.Single(x => x.Number == number).Group;

        Assert.Equal("in-transit", Group("1"));
        Assert.Equal("loading", Group("2"));
        Assert.Equal("delivered", Group("3"));
        Assert.Equal("planned", Group("4"));
        Assert.Equal(1, board.Kpi.InTransit);
        Assert.Equal(1, board.Kpi.Planned);
    }

    [Fact]
    public void Money_is_kept_apart_per_currency()
    {
        var first = Order("1", TransportOrderStatus.Assigned, 6600m, "EUR", Now.AddDays(2), Now.AddDays(5));
        first.DriverEarningPercent = 16m;
        first.AdvanceAmountEur = 250m;
        first.AdvanceAmountRsd = 15000m;
        Order("2", TransportOrderStatus.InTransit, 120000m, "rsd", Now.AddDays(2), Now.AddDays(3));
        Order("3", TransportOrderStatus.Planned, 400m, "EUR", Now.AddDays(2), Now.AddDays(3));
        Order("4", TransportOrderStatus.Cancelled, 9999m, "EUR", Now.AddDays(2), Now.AddDays(3));
        Order("5", TransportOrderStatus.Draft, null, "EUR", Now.AddDays(2), Now.AddDays(3));
        Cost(first, TransportCostCategory.Fuel, 300m, "EUR");
        Cost(first, TransportCostCategory.Toll, 4000m, "RSD", TransportCostStatus.Pending);
        Cost(first, TransportCostCategory.Food, 99m, "EUR", TransportCostStatus.Rejected);
        Cost(first, TransportCostCategory.Allowance, 500m, "EUR");

        var board = Build();

        // A cancelled order is in the list, not in the value; an order without a price adds nothing.
        Assert.Equal(5, board.Kpi.Total);
        Assert.Equal("7.000,00 EUR · 120.000,00 RSD", board.Kpi.Value.Text);

        var row = board.Rows[0];
        Assert.Equal("6.600,00 EUR", row.Price!.Text);
        Assert.Equal("250,00 EUR", row.Advance!.Text);
        Assert.Equal("250,00 EUR", row.AdvanceEur!.Text);
        Assert.Equal("15.000,00 RSD", row.AdvanceRsd!.Text);
        Assert.Equal("16 %", row.DriverShare);
        Assert.Equal("1.056,00 EUR", row.DriverEarning!.Text);
        // Rejected costs and allowances are not costs of the order.
        Assert.Equal("300,00 EUR · 4.000,00 RSD", row.Costs!.Text);
        Assert.Equal("120.000,00 RSD", board.Rows[1].Price!.Text);
        Assert.Null(board.Rows[1].Costs);
        Assert.Null(board.Rows[4].Price);
    }

    [Fact]
    public void Advance_of_an_order_in_another_currency_is_not_relabelled()
    {
        // The advance is EUR or RSD money even when the order is in BAM: the legacy "advance in
        // the order's currency" is empty, and the two real amounts keep their own currency.
        var order = Order("9", TransportOrderStatus.Assigned, 5000m, "BAM", Now.AddDays(2), Now.AddDays(3));
        order.AdvanceAmountEur = 250m;
        order.AdvanceAmountRsd = 15000m;

        var row = Build().Rows.Single();

        Assert.Equal("5.000,00 BAM", row.Price!.Text);
        Assert.Null(row.Advance);
        Assert.Equal("250,00 EUR", row.AdvanceEur!.Text);
        Assert.Equal("15.000,00 RSD", row.AdvanceRsd!.Text);
    }

    [Fact]
    public void A_late_order_is_delayed_until_it_is_delivered_or_cancelled()
    {
        Order("late", TransportOrderStatus.InTransit, null, "EUR", Now.AddHours(-2), Now.AddDays(1));
        Order("grace", TransportOrderStatus.Assigned, null, "EUR", Now.AddMinutes(-20), Now.AddDays(1));
        Order("done-stop", TransportOrderStatus.InTransit, null, "EUR", Now.AddHours(-2), Now.AddDays(1), TransportStopStatus.Completed);
        Order("delivered", TransportOrderStatus.Delivered, null, "EUR", Now.AddDays(-3), Now.AddDays(-2));
        Order("cancelled", TransportOrderStatus.Cancelled, null, "EUR", Now.AddDays(-3), Now.AddDays(-2));
        Order("loading", TransportOrderStatus.Loading, null, "EUR", Now.AddDays(1), Now.AddDays(2));

        var board = Build();

        Assert.Equal(["delayed", "planned", "in-transit", "delivered", "cancelled", "loading"], board.Rows.Select(x => x.Group));
        Assert.Equal(["Kasni", "Planirano", "U transportu", "Isporučeno", "Otkazano", "Utovar"], board.Rows.Select(x => x.GroupLabel));
        // The order's own status stays, in Serbian.
        Assert.Equal("InTransit", board.Rows[0].Status);
        Assert.Equal("U transportu", board.Rows[0].StatusLabel);
        Assert.Equal("Dodeljen", board.Rows[1].StatusLabel);
        Assert.Equal((6, 1, 1, 1), (board.Kpi.Total, board.Kpi.InTransit, board.Kpi.Planned, board.Kpi.Delayed));
        Assert.Equal(1, board.CountOf("loading"));
        Assert.Equal(1, board.CountOf("delivered"));
    }

    [Fact]
    public void Dates_are_read_in_Belgrade_time()
    {
        // 23:30 UTC on the 15th is already the 16th in Belgrade: tomorrow, not today.
        Order("night", TransportOrderStatus.Assigned, null, "EUR", new DateTimeOffset(2026, 11, 15, 23, 30, 0, TimeSpan.Zero), Now.AddDays(4));
        Order("today", TransportOrderStatus.Delivered, null, "EUR", Now.AddHours(1), Now.AddHours(5));
        Order("week", TransportOrderStatus.Assigned, null, "EUR", Now.AddDays(6), Now.AddDays(8));
        Order("later", TransportOrderStatus.Assigned, null, "EUR", Now.AddDays(7), Now.AddDays(9));
        Order("no-time", TransportOrderStatus.Draft, null, "EUR", null, null);

        var board = Build();

        Assert.Equal(["tomorrow week", "today week", "week", "", ""], board.Rows.Select(x => x.When));
        Assert.Equal((1, 1), (board.Kpi.DeliveriesToday, board.Kpi.DeliveredToday));
    }

    [Fact]
    public void An_order_row_exposes_its_existing_invoice()
    {
        var order = Order("N-9", TransportOrderStatus.Delivered, 8600m, "EUR", Now.AddDays(-2), Now.AddDays(-1));
        var invoice = new OrderInvoiceLink(Guid.NewGuid(), "2026-001", InvoiceStatus.Issued);
        var data = new OrderBoardData(orders, stops, trips, costs, new() { [driver.Id] = driver.FullName },
            new() { [truck.Id] = truck.Registration }, new() { [order.Id] = invoice });

        var row = OrderBoardBuilder.Build(data, Now).Rows.Single();

        Assert.Equal(invoice, row.Invoice);
    }

    [Fact]
    public void A_row_carries_its_labels_places_and_search_text()
    {
        var order = Order("N-7", TransportOrderStatus.Assigned, null, "EUR", Now.AddDays(1), Now.AddDays(2), customer: "Žito d.o.o.");
        order.Priority = TransportOrderPriority.Critical;
        order.CargoDescription = " Auto delovi ";
        order.CargoWeightTons = 18.5m;
        order.Pallets = 22;
        order.CargoVolumeM3 = 20m;
        Order("N-8", TransportOrderStatus.Draft, null, "EUR", Now.AddDays(1), Now.AddDays(2), customer: "Agro");
        stops.Insert(0, new TransportStop { Id = Guid.NewGuid(), TransportOrderId = order.Id, Sequence = 3, Type = TransportStopType.Border, Name = "Horgoš", CountryCode = "RS" });

        var board = Build();
        var row = board.Rows[0];

        Assert.Equal(("Kritičan", "high"), (row.PriorityLabel, row.PriorityCss));
        Assert.Equal(("Normalan", "medium"), (board.Rows[1].PriorityLabel, board.Rows[1].PriorityCss));
        Assert.Equal(("Auto delovi", "18,5 t", "22 palete", "20 m³", "42 %"), (row.Cargo, row.Weight, row.Pallets, row.Volume, row.Progress));
        // Stops in their sequence; pickup is the first loading, delivery the last unloading (not the border after it).
        Assert.Equal(["Utovar", "Istovar", "Granica"], row.Stops.Select(x => x.TypeLabel));
        Assert.Equal(("Novi Sad", "Magacin, Novi Sad, RS"), (row.Pickup!.Place, row.Pickup.FullPlace));
        Assert.Equal("Geteborg", row.Delivery!.Place);
        Assert.Equal("Horgoš", row.Stops[2].Place);
        Assert.Equal(("N-7", "Petar Petrović", "BG 123-AA"), (row.TripNumber, row.Driver, row.Vehicle));
        Assert.Contains("žito d.o.o.", row.Search);
        Assert.Contains("geteborg", row.Search);
        Assert.Contains("petar petrović", row.Search);
        Assert.Equal(["Agro", "Žito d.o.o."], board.Customers);
        Assert.Equal(["Novi Sad"], board.Pickups);
    }
}
