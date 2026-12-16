using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Dispatch;

namespace ProMapCargo.Tests;

/// <summary>The Upozorenja board: counters, Serbian labels, Belgrade dates and the actions a status allows.</summary>
public class AlertBoardTests
{
    // 15.11.2026. 13:00 in Belgrade (UTC+1).
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly List<OperationalAlert> alerts = [];
    private readonly Guid truck = Guid.NewGuid();
    private readonly Guid driver = Guid.NewGuid();
    private readonly Guid trip = Guid.NewGuid();
    private readonly Guid parked = Guid.NewGuid();

    private OperationalAlert Alert(string type, string severity, string status, DateTimeOffset? at = null, string message = "Poruka", string source = "System")
    {
        var alert = new OperationalAlert { Id = Guid.NewGuid(), Type = type, Severity = severity, Status = status, Message = message, Source = source, CreatedAt = at ?? Now.AddMinutes(-alerts.Count - 1) };
        alerts.Add(alert);
        return alert;
    }

    private AlertBoard Build() => AlertBoardBuilder.Build(
        new AlertBoardData(
            alerts,
            new() { [truck] = "BG 123-AA" },
            new() { [driver] = "Petar Petrović" },
            new() { [trip] = new AlertTrip("TR-2026-00941", 44.01652, 21.00591), [parked] = new AlertTrip("TR-2026-00950", null, null) }),
        Now);

    [Fact]
    public void Pending_expense_is_counted_and_links_to_its_review_not_generic_resolution()
    {
        var cost = new TransportCost
        {
            Id = Guid.NewGuid(), Category = TransportCostCategory.Fuel, Amount = 123m, Currency = "EUR",
            Status = TransportCostStatus.Pending, TripId = trip, DriverId = driver, VehicleId = truck, CreatedAt = Now,
        };
        alerts.Add(ProMapCargo.Api.Services.Finance.PendingExpenseAlerts.FromCost(cost));
        var board = Build();
        var row = Assert.Single(board.Rows);
        Assert.Equal(cost.Id, row.Id);
        Assert.Equal("finance", row.Category);
        Assert.Equal("open", row.Status);
        Assert.Equal(1, board.Kpi.Open);
        Assert.Equal(1, board.Sources.Single(x => x.Label == "Finansije").Count);
        Assert.Contains($"cost={cost.Id}", row.ModuleUrl);
        Assert.Contains("123,00 EUR", row.Message);
        Assert.Empty(row.Actions);
    }

    [Fact]
    public void Counters_count_open_alerts_and_today_is_the_Belgrade_day()
    {
        Alert("Compliance", "Critical", "Open");
        Alert("Maintenance", "Critical", "Acknowledged");
        Alert("Delay", "Warning", "Open");
        Alert("Fuel", "Info", "Open");
        Alert("Border", "Info", "Resolved");
        // 14.11. 23:30 UTC is already 15.11. 00:30 in Belgrade; 14.11. 22:30 UTC is still the 14th.
        Alert("GpsLost", "Warning", "Snoozed", new DateTimeOffset(2026, 11, 14, 23, 30, 0, TimeSpan.Zero));
        Alert("OffRoute", "Warning", "Resolved", new DateTimeOffset(2026, 11, 14, 22, 30, 0, TimeSpan.Zero));

        var board = Build();

        Assert.Equal(new AlertBoardKpi(Open: 3, Critical: 1, High: 1, Today: 6, Resolved: 2), board.Kpi);
        Assert.Equal("13:00", board.AsOf);
        // Open alerts only, by where they come from.
        Assert.Equal(
            ["Navigacija 0", "Usklađenost 1", "GPS i praćenje 0", "Vozni park 0", "Vozači 0", "Finansije 1", "Operativa 1"],
            board.Sources.Select(x => $"{x.Label} {x.Count}"));
        Assert.Equal(["critical Kritično 1 33%", "high Visoko 1 33%", "info Info 1 33%"], board.Bars.Select(x => $"{x.Css} {x.Label} {x.Count} {x.Percent}%"));
        Assert.Equal(["Otvorena", "Preuzeta", "Odložena", "Rešena"], board.Statuses.Select(x => x.Label));
    }

    [Fact]
    public void A_row_has_Serbian_labels_its_vehicle_driver_and_trip_and_the_Belgrade_time()
    {
        var alert = Alert("Delay", "Warning", "Open", new DateTimeOffset(2026, 11, 14, 23, 30, 0, TimeSpan.Zero), "Kašnjenje na utovaru 15 minuta", "Trip");
        alert.VehicleId = truck;
        alert.DriverId = driver;
        alert.TripId = trip;

        var row = Build().Rows.Single();

        Assert.Equal(("Kašnjenje ture", "Kašnjenje na utovaru 15 minuta"), (row.Title, row.Message));
        Assert.Equal(("high", "Visoko"), (row.Severity, row.SeverityLabel));
        Assert.Equal(("orders", "Transportni nalozi", "clipboard-list"), (row.Category, row.CategoryLabel, row.Icon));
        Assert.Equal(("open", "Otvoreno"), (row.Status, row.StatusLabel));
        Assert.Equal("15.11.2026. 00:30", row.Created);
        Assert.Null(row.Resolved);
        Assert.Equal(("BG 123-AA", "Petar Petrović", "TR-2026-00941", "44.0165, 21.0059"), (row.Vehicle, row.Driver, row.Trip, row.Position));
        Assert.Equal(("BG 123-AA", "Petar Petrović · TR-2026-00941"), (row.ContextMain, row.ContextSub));
        Assert.Equal("Tura", row.SourceLabel);
        Assert.Equal("/trips", row.ModuleUrl);
        Assert.Contains("petar petrović", row.Search);
        Assert.Contains("kašnjenje na utovaru", row.Search);
        Assert.Contains("tr-2026-00941", row.Search);
    }

    [Fact]
    public void Unknown_values_are_never_shown_as_English_names()
    {
        // A type, severity, status and source this version does not know; ids that point nowhere.
        var alert = Alert("TyrePressure", "Severe", "Escalated", source: "Telematics");
        alert.VehicleId = Guid.NewGuid();
        alert.TripId = parked;

        var board = Build();
        var row = board.Rows.Single();

        Assert.Equal(("Upozorenje", "system", "Sistem"), (row.Title, row.Category, row.CategoryLabel));
        Assert.Equal(("medium", "Srednje"), (row.Severity, row.SeverityLabel));
        // Not lost from sight: it counts as open.
        Assert.Equal(("open", "Otvoreno"), (row.Status, row.StatusLabel));
        Assert.Equal(1, board.Kpi.Open);
        Assert.Null(row.Vehicle);
        Assert.Null(row.Position);
        Assert.Equal(("TR-2026-00950", ""), (row.ContextMain, row.ContextSub));
        Assert.Null(row.ModuleUrl);
        // The source has no translation: shown as written.
        Assert.Equal("Telematics", row.SourceLabel);
        // "Srednje" is a filter choice and a bar only while such an alert exists.
        Assert.Equal(["critical", "high", "medium", "info"], board.Severities.Select(x => x.Value));
        Assert.Equal(["critical", "high", "medium", "info"], board.Bars.Select(x => x.Css));

        alerts.Clear();
        Assert.Equal(["critical", "high", "info"], Build().Severities.Select(x => x.Value));
    }

    [Fact]
    public void The_actions_follow_the_status_and_send_the_names_the_API_takes()
    {
        Alert("Incident", "Critical", "Open");
        Alert("Incident", "Critical", "Acknowledged");
        Alert("Incident", "Critical", "Snoozed");
        var resolved = Alert("Incident", "Critical", "Resolved");
        resolved.ResolvedAt = new DateTimeOffset(2026, 11, 15, 11, 45, 0, TimeSpan.Zero);

        var rows = Build().Rows;
        string Actions(int index) => string.Join(", ", rows[index].Actions.Select(x => $"{x.Label}={x.Status}{(x.Primary ? "*" : "")}"));

        Assert.Equal("Reši=Resolved*, Preuzmi=Acknowledged", Actions(0));
        Assert.Equal("Reši=Resolved*, Odloži 1 h=Snoozed, Odloži 4 h=Snoozed, Odloži 24 h=Snoozed", Actions(1));
        Assert.Equal("Reši=Resolved*, Ponovo otvori=Open", Actions(2));
        // A resolved alert can only be opened again (it used to offer "Odloži" too).
        Assert.Equal("Ponovo otvori=Open", Actions(3));
        Assert.Equal(("Rešeno", "15.11.2026. 12:45"), (rows[3].StatusLabel, rows[3].Resolved));
        Assert.Equal(["Preuzeto", "Odloženo"], rows.Skip(1).Take(2).Select(x => x.StatusLabel));
    }

    [Fact]
    public void An_empty_company_gets_zeros_and_no_rows()
    {
        var board = Build();

        Assert.Empty(board.Rows);
        Assert.Equal(new AlertBoardKpi(0, 0, 0, 0, 0), board.Kpi);
        Assert.All(board.Sources, x => Assert.Equal(0, x.Count));
        Assert.All(board.Bars, x => Assert.Equal((0, 0), (x.Count, x.Percent)));
    }

    [Fact]
    public void Snooze_has_a_length_and_the_list_says_until_when()
    {
        var snoozed = Alert("Delay", "Warning", "Snoozed");
        snoozed.SnoozedUntil = new DateTimeOffset(2030, 1, 2, 10, 0, 0, TimeSpan.Zero);

        var row = Build().Rows.Single();

        Assert.Equal("Odloženo do 02.01. 11:00", row.StatusLabel);
        Assert.Equal([1, 4, 24], AlertBoardBuilder.ActionsOf("acknowledged").Where(a => a.Status == "Snoozed").Select(a => a.Hours!.Value));
    }
}
