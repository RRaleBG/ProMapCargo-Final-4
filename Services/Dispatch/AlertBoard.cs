using System.Globalization;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Dispatch;

/// <summary>
/// The Upozorenja page, built on the server: counters, one row per alert with everything the
/// list and the details panel show (Serbian labels, colour classes, Belgrade dates, the actions
/// its status allows) and the choices of the filters.
/// </summary>
public sealed record AlertBoard(
    AlertBoardKpi Kpi,
    // Newest first, as they were given.
    IReadOnlyList<AlertRow> Rows,
    IReadOnlyList<AlertChoice> Severities,
    IReadOnlyList<AlertChoice> Categories,
    IReadOnlyList<AlertChoice> Statuses,
    // Open alerts by the part of the system they come from.
    IReadOnlyList<AlertCount> Sources,
    // Open alerts by severity, with their share of all open alerts.
    IReadOnlyList<AlertCount> Bars,
    // "15:24": when the page was built, Europe/Belgrade.
    string AsOf);

/// <summary>Critical and High count open alerts only; Today is every alert created today (Europe/Belgrade).</summary>
public sealed record AlertBoardKpi(int Open, int Critical, int High, int Today, int Resolved);

public sealed record AlertChoice(string Value, string Label);

public sealed record AlertCount(string Css, string Label, int Count, int Percent = 0);

/// <summary>A button of the details panel: the status it asks POST /api/alerts/{id}/status for.</summary>
/// <summary>A status button; Hours only for "Snoozed" (the alert opens again after them).</summary>
public sealed record AlertAction(string Status, string Label, bool Primary = false, int? Hours = null);

public sealed record AlertRow(
    Guid Id,
    // "Kašnjenje ture": what kind of alert it is.
    string Title,
    string Message,
    // "critical", "high", "medium" or "info": the value of the filter and the colour class.
    string Severity,
    string SeverityLabel,
    // "navigation", "gps", "compliance" ...: the value of the filter.
    string Category,
    string CategoryLabel,
    // Lucide icon name.
    string Icon,
    // "open", "acknowledged", "snoozed" or "resolved": the value of the filter and the colour class.
    string Status,
    string StatusLabel,
    DateTimeOffset CreatedAt,
    // "14.11.2026. 15:24", Europe/Belgrade.
    string Created,
    // Null while not resolved.
    string? Resolved,
    string? Vehicle,
    string? Driver,
    string? Trip,
    // "44.0165, 21.0059": where the alert's trip is now.
    string? Position,
    string SourceLabel,
    // The third column of the list: the vehicle (or driver, trip, position), then the others.
    string ContextMain,
    string ContextSub,
    // What to do about it, and the page to do it on.
    string Advice,
    string? ModuleUrl,
    IReadOnlyList<AlertAction> Actions,
    // Lower-case text the search box looks in.
    string Search);

/// <summary>What the board is made of: the company's alerts (newest first) and the names they refer to.</summary>
public sealed record AlertBoardData(
    List<OperationalAlert> Alerts,
    Dictionary<Guid, string> Vehicles,
    Dictionary<Guid, string> Drivers,
    Dictionary<Guid, AlertTrip> Trips);

public sealed record AlertTrip(string? TripNumber, double? CurrentLatitude, double? CurrentLongitude);

public static class AlertBoardBuilder
{
    private sealed record Kind(string Category, string Title, string Advice, string? Url);

    // OperationalAlert.Type → category, title, what to do, the page to do it on.
    private static readonly Dictionary<string, Kind> Kinds = new()
    {
        [PendingExpenseAlerts.AlertType] = new("finance", "Trošak na čekanju", "Pregledajte račun i podatke ture, pa odobrite ili odbijte trošak u Zahtevima za proveru.", "/moderation"),
        ["Delay"] = new("orders", "Kašnjenje ture", "Proverite turu i obavestite klijenta o novom vremenu dolaska.", "/trips"),
        ["OffRoute"] = new("navigation", "Vozilo je van planirane rute", "Otvorite dispečing i proverite poziciju vozila.", "/dispatch"),
        ["GpsLost"] = new("gps", "GPS signal izgubljen", "Proverite poziciju vozila u dispečingu.", "/dispatch"),
        ["TripNotClosed"] = new("orders", "Tura nije završena posle istovara", "Pozovite vozača da završi stanicu i pošalje dokaz isporuke.", "/trips"),
        ["VehicleDefect"] = new("maintenance", "Kvar pri proveri pre polaska", "Pogledajte prijavu vozača i odlučite da li vozilo sme na put.", "/compliance"),
        ["ServiceDue"] = new("maintenance", "Redovni servis", "Zakažite servis; kada je urađen, unesite ga u Usklađenost (Servis i popravke).", "/compliance"),
        ["Maintenance"] = new("maintenance", "Vozilo na servisu", "Proverite servis i raspoloživost vozila.", "/compliance"),
        ["Compliance"] = new("compliance", "Problem sa dokumentacijom", "Otvorite Usklađenost i unesite važeći dokument.", "/compliance"),
        ["Incident"] = new("driver", "Incident prijavljen od vozača", "Kontaktirajte vozača i evidentirajte rešenje.", "/dispatch"),
        ["Border"] = new("border", "Granični prelaz", "Pratite čekanje na granici u dispečerskom centru.", "/dispatch"),
        [Sent.SentAutomationService.AlertType] = new("border", "SENT je odbio prijavu", "Otvorite SENT, ispravite podatke iz poruke (vozilo, lokator, CMR, prelaz), sistem šalje prijavu ponovo.", "/sent"),
        [Rmpd.RmpdAutomationService.RejectedAlert] = new("border", "RMPD je odbio prijavu prevoza", "Otvorite RMPD prijavu na strani SENT, ispravite podatke iz poruke; sistem šalje prijavu ponovo.", "/sent"),
        [Rmpd.RmpdAutomationService.MissingAlert] = new("border", "Vozilo ide u Poljsku bez RMPD broja", "Prijava prevoza mora biti registrovana pre ulaska u Poljsku. Otvorite RMPD prijavu i dopunite podatke ili je pošaljite.", "/sent"),
        ["Fuel"] = new("fuel", "Gorivo / kartica", "Proverite transakcije u finansijama.", "/finance"),
        ["FuelDrop"] = new("fuel", "Gorivo nestalo dok vozilo stoji", "Pozovite vozača i proverite vozilo (istakanje ili curenje goriva).", "/vehicles"),
        ["Finance"] = new("finance", "Finansijsko upozorenje", "Proverite troškove u finansijama.", "/finance"),
    };

    private static readonly Kind Other = new("system", "Upozorenje", "Proverite detalje upozorenja.", null);

    // Category → label, icon and the group of the "Izvori upozorenja" card.
    private static readonly (string Value, string Label, string Icon, string Group)[] CategoryList =
    [
        ("navigation", "Navigacija", "navigation", "navigation"),
        ("gps", "GPS", "locate-fixed", "gps"),
        ("compliance", "Usklađenost", "shield-alert", "compliance"),
        ("border", "Granica", "flag", "operations"),
        ("maintenance", "Servis", "wrench", "fleet"),
        ("fuel", "Gorivo i kartice", "fuel", "finance"),
        ("orders", "Transportni nalozi", "clipboard-list", "operations"),
        ("driver", "Vozači", "user-round", "driver"),
        ("finance", "Finansije", "wallet", "finance"),
        ("system", "Sistem", "triangle-alert", "operations"),
    ];

    private static readonly (string Css, string Label)[] Groups =
    [
        ("navigation", "Navigacija"),
        ("compliance", "Usklađenost"),
        ("gps", "GPS i praćenje"),
        ("fleet", "Vozni park"),
        ("driver", "Vozači"),
        ("finance", "Finansije"),
        ("operations", "Operativa"),
    ];

    // "medium" is a severity the system does not know (only Critical, Warning and Info are written today).
    private static readonly (string Value, string Label)[] SeverityList =
    [
        ("critical", "Kritično"),
        ("high", "Visoko"),
        ("medium", "Srednje"),
        ("info", "Info"),
    ];

    private static readonly (string Value, string Label, string Filter)[] StatusList =
    [
        ("open", "Otvoreno", "Otvorena"),
        ("acknowledged", "Preuzeto", "Preuzeta"),
        ("snoozed", "Odloženo", "Odložena"),
        ("resolved", "Rešeno", "Rešena"),
    ];

    // OperationalAlert.Source, as the code writes it.
    private static readonly Dictionary<string, string> SourceLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Trip"] = "Tura",
        ["Fleet"] = "Vozni park",
        ["Compliance"] = "Usklađenost",
        ["Driver"] = "Vozač",
        ["Border"] = "Granica",
        ["Dispatch"] = "Dispečing",
        ["Navigation"] = "Navigacija",
        ["Finance"] = "Finansije",
        ["System"] = "Sistem",
    };

    public static string SeverityOf(string? severity) => severity switch
    {
        "Critical" => "critical",
        "Warning" => "high",
        "Info" => "info",
        _ => "medium",
    };

    /// <summary>A status the system does not know counts as open, so the alert is not lost from sight.</summary>
    public static string StatusOf(string? status) => status switch
    {
        "Acknowledged" => "acknowledged",
        "Snoozed" => "snoozed",
        "Resolved" => "resolved",
        _ => "open",
    };

    /// <summary>The buttons of an alert in the given state; Status is what the API takes.</summary>
    public static IReadOnlyList<AlertAction> ActionsOf(string status) => status switch
    {
        "open" => [new("Resolved", "Reši", true), new("Acknowledged", "Preuzmi")],
        "acknowledged" => [new("Resolved", "Reši", true), new("Snoozed", "Odloži 1 h", Hours: 1), new("Snoozed", "Odloži 4 h", Hours: 4), new("Snoozed", "Odloži 24 h", Hours: 24)],
        "snoozed" => [new("Resolved", "Reši", true), new("Open", "Ponovo otvori")],
        _ => [new("Open", "Ponovo otvori")],
    };

    public static AlertBoard Build(AlertBoardData data, DateTimeOffset now)
    {
        var today = DisplayFormat.Local(now).Date;
        var rows = data.Alerts.Select(x => Row(x, data)).ToList();
        var open = rows.Where(x => x.Status == "open").ToList();

        AlertCount Bar(string severity, string label)
        {
            var count = open.Count(r => r.Severity == severity);
            return new AlertCount(severity, label, count, open.Count == 0 ? 0 : (int)Math.Round(100.0 * count / open.Count));
        }
        string GroupOf(string category) => CategoryList.First(c => c.Value == category).Group;

        var kpi = new AlertBoardKpi(
            Open: open.Count,
            Critical: open.Count(x => x.Severity == "critical"),
            High: open.Count(x => x.Severity == "high"),
            Today: data.Alerts.Count(x => DisplayFormat.Local(x.CreatedAt).Date == today),
            Resolved: rows.Count(x => x.Status == "resolved"));

        // "Srednje" is offered only when such an alert exists.
        var severities = SeverityList.Where(s => s.Value != "medium" || rows.Any(r => r.Severity == "medium")).ToList();

        return new AlertBoard(
            kpi,
            rows,
            severities.Select(s => new AlertChoice(s.Value, s.Label)).ToList(),
            CategoryList.Select(c => new AlertChoice(c.Value, c.Label)).ToList(),
            StatusList.Select(s => new AlertChoice(s.Value, s.Filter)).ToList(),
            Groups.Select(g => new AlertCount(g.Css, g.Label, open.Count(r => GroupOf(r.Category) == g.Css))).ToList(),
            severities.Select(s => Bar(s.Value, s.Label)).ToList(),
            DisplayFormat.Local(now).ToString("HH:mm", DisplayFormat.Culture));
    }

    private static AlertRow Row(OperationalAlert x, AlertBoardData data)
    {
        var kind = Kinds.GetValueOrDefault(x.Type ?? "", Other);
        var category = CategoryList.First(c => c.Value == kind.Category);
        var severity = SeverityOf(x.Severity);
        var status = StatusOf(x.Status);

        var vehicle = x.VehicleId is { } v ? data.Vehicles.GetValueOrDefault(v) : null;
        var driver = x.DriverId is { } d ? data.Drivers.GetValueOrDefault(d) : null;
        var trip = x.TripId is { } t ? data.Trips.GetValueOrDefault(t) : null;
        var position = trip is { CurrentLatitude: { } latitude, CurrentLongitude: { } longitude }
            ? string.Create(CultureInfo.InvariantCulture, $"{latitude:0.0000}, {longitude:0.0000}")
            : null;
        var context = new[] { vehicle, driver, trip?.TripNumber }.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        var source = string.IsNullOrWhiteSpace(x.Source) ? "—" : SourceLabels.GetValueOrDefault(x.Source.Trim(), x.Source.Trim());
        var severityLabel = SeverityList.First(s => s.Value == severity).Label;
        var statusLabel = StatusList.First(s => s.Value == status).Label;
        if (status == "snoozed" && x.SnoozedUntil is { } until)
        {
            var local = DisplayFormat.Local(until);
            statusLabel = local.Date == DisplayFormat.Local(DateTimeOffset.UtcNow).Date
                ? $"Odloženo do {local:HH:mm}"
                : $"Odloženo do {local.ToString("dd.MM. HH:mm", DisplayFormat.Culture)}";
        }

        return new AlertRow(
            x.Id,
            kind.Title,
            x.Message ?? "",
            severity,
            severityLabel,
            category.Value,
            category.Label,
            category.Icon,
            status,
            statusLabel,
            x.CreatedAt,
            DisplayFormat.DateTime(x.CreatedAt),
            x.ResolvedAt is null ? null : DisplayFormat.DateTime(x.ResolvedAt),
            vehicle,
            driver,
            trip?.TripNumber,
            position,
            source,
            ContextMain: context.FirstOrDefault() ?? position ?? "Sistem",
            ContextSub: string.Join(" · ", context.Skip(1)),
            kind.Advice,
            x.Type == PendingExpenseAlerts.AlertType ? $"/moderation?cost={x.Id}#cost-{x.Id}" : kind.Url,
            x.Type == PendingExpenseAlerts.AlertType ? [] : ActionsOf(status),
            Search: string.Join(' ', new[] { kind.Title, x.Message, vehicle, driver, trip?.TripNumber, source, category.Label, severityLabel, statusLabel }
                .Where(s => !string.IsNullOrWhiteSpace(s))).ToLower(DisplayFormat.Culture));
    }
}
