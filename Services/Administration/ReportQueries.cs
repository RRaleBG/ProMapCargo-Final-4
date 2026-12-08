using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Fleet;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Api.Services.Administration;

/// <summary>Key figures of /reports (percentages; null when there is nothing to measure yet).</summary>
public sealed record ReportKpi(double FleetUtilization, double? OnTimeDeliveries, double? RouteDeviation);

/// <summary>A generated report: title, period, columns and rows as text (table, CSV).</summary>
public sealed record ReportResult(string Title, DateTimeOffset From, DateTimeOffset To, string[] Columns, List<string[]> Rows);

/// <summary>
/// /reports: key figures and the four report types (fleet, trips, drivers, routing), used by the
/// page (rendered by .NET) and by api/reports (JSON and CSV).
/// </summary>
public sealed class ReportQueries(ProMapCargoDbContext db, ICurrentUserContext current)
{
    public static readonly IReadOnlyList<(string Type, string Label)> Types =
    [
        ("fleet", "Performanse flote"),
        ("trips", "Profitabilnost ture"),
        ("drivers", "Usklađenost vozača"),
        ("routing", "Izuzeci na ruti"),
    ];

    /// <summary>Null when the request has no company context.</summary>
    public async Task<ReportKpi?> KpiAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid c) return null;

        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == c && x.Type != VehicleType.Trailer && x.Status == VehicleStatus.Active).CountAsync(ct);
        var busy = await db.Trips.AsNoTracking().Where(x => x.CompanyId == c && (x.Status == TripStatus.Active || x.Status == TripStatus.Paused)).Select(x => x.VehicleId).Distinct().CountAsync(ct);
        var unloads = await db.TransportStops.AsNoTracking()
            .Where(x => x.CompanyId == c && x.Type == TransportStopType.Unloading && x.Status == TransportStopStatus.Completed && x.PlannedAt != null && x.ArrivedAt != null)
            .Select(x => new { x.PlannedAt, x.ArrivedAt })
            .ToListAsync(ct);
        var completed = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == c && x.Status == TripStatus.Completed && x.PlannedDistanceMeters > 0)
            .Select(x => new { x.PlannedDistanceMeters, x.RouteCoveredMeters })
            .ToListAsync(ct);

        return new ReportKpi(
            FleetUtilization: vehicles == 0 ? 0 : Math.Round(100.0 * busy / vehicles, 1),
            OnTimeDeliveries: unloads.Count == 0 ? (double?)null : Math.Round(100.0 * unloads.Count(x => x.ArrivedAt <= x.PlannedAt!.Value.AddMinutes(30)) / unloads.Count, 1),
            RouteDeviation: completed.Count == 0 ? (double?)null : Math.Round(completed.Average(x => Math.Abs(x.RouteCoveredMeters - x.PlannedDistanceMeters) / x.PlannedDistanceMeters) * 100, 1));
    }

    /// <summary>
    /// The report of a type for a period (default: the last 30 days up to today). Unknown type:
    /// <see cref="NotFoundException"/>; "to" before "from": <see cref="ValidationException"/>.
    /// </summary>
    public async Task<ReportResult> GenerateAsync(string type, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        if (current.CompanyId is not Guid c) throw new UnauthorizedAccessException();

        var start = new DateTimeOffset((from ?? DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30))).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var end = new DateTimeOffset((to ?? DateOnly.FromDateTime(DateTime.UtcNow)).ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero);
        if (end < start) throw new ValidationException("Datum \"do\" ne može biti pre datuma \"od\".");

        var (title, columns, rows) = type switch
        {
            "fleet" => await FleetAsync(c, start, end, ct),
            "trips" => await TripsAsync(c, start, end, ct),
            "drivers" => await DriversAsync(c, ct),
            "routing" => await RoutingAsync(c, start, end, ct),
            _ => throw new NotFoundException("NotFound", "Nepoznat tip izveštaja."),
        };

        return new ReportResult(title, start, end, columns, rows);
    }

    /// <summary>The report as CSV (UTF-8 with BOM, ";" separated, every value quoted).</summary>
    public static byte[] Csv(ReportResult report)
    {
        var csv = new System.Text.StringBuilder();
        foreach (var line in report.Rows.Prepend(report.Columns))
        {
            csv.AppendLine(string.Join(';', line.Select(v => "\"" + (v ?? "").Replace("\"", "\"\"") + "\"")));
        }

        return System.Text.Encoding.UTF8.GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
    }

    private async Task<(string, string[], List<string[]>)> FleetAsync(Guid c, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == c).OrderBy(x => x.Registration).ToListAsync(ct);
        var trips = await db.Trips.AsNoTracking().Where(x => x.CompanyId == c && x.CreatedAt <= end && (x.CompletedAt == null || x.CompletedAt >= start)).ToListAsync(ct);
        var costs = await db.TransportCosts.AsNoTracking().Where(x => x.CompanyId == c && x.Status != TransportCostStatus.Rejected && (x.IncurredAt ?? x.CreatedAt) >= start && (x.IncurredAt ?? x.CreatedAt) <= end).ToListAsync(ct);

        return ("Performanse flote", ["Registracija", "Vozilo", "Tip", "Status", "Ture", "Planirano km", "Pređeno km", "Troškovi", "Kilometraža"],
            vehicles.Select(v =>
            {
                var own = trips.Where(t => t.VehicleId == v.Id).ToList();
                return new[]
                {
                    v.Registration, $"{v.Make} {v.Model}".Trim(), VehicleLabels.Type(v.Type), VehicleLabels.Status(v.Status).Label, own.Count.ToString(),
                    Km(own.Sum(t => t.PlannedDistanceMeters)), Km(own.Sum(t => t.RouteCoveredMeters)),
                    PerCurrency(costs.Where(x => x.VehicleId == v.Id)), v.OdometerKm is { } km ? DisplayFormat.Number((double)km, 0, "km") : "",
                };
            }).ToList());
    }

    private async Task<(string, string[], List<string[]>)> TripsAsync(Guid c, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var trips = await db.Trips.AsNoTracking().Where(x => x.CompanyId == c && x.CreatedAt <= end && (x.CompletedAt == null || x.CompletedAt >= start)).OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        var orders = await db.TransportOrders.AsNoTracking().Where(x => x.CompanyId == c).ToDictionaryAsync(x => x.Id, ct);
        var costs = await db.TransportCosts.AsNoTracking().Where(x => x.CompanyId == c && x.TripId != null && x.Status != TransportCostStatus.Rejected
                                                                     && x.Category != TransportCostCategory.Payment && x.Category != TransportCostCategory.Allowance).ToListAsync(ct);

        return ("Profitabilnost ture (budžet i troškovi)", ["Tura", "Nalog", "Klijent", "Status", "Budžet", "Troškovi", "Razlika", "Km planirano"],
            trips.Select(t =>
            {
                var own = costs.Where(x => x.TripId == t.Id).ToList();
                // Budget and the difference only in the trip's currency; other currencies are listed apart, never added.
                var spent = own.Where(x => x.Currency == t.Currency).Sum(x => x.Amount);
                orders.TryGetValue(t.TransportOrderId, out var order);
                return new[]
                {
                    t.TripNumber ?? t.Id.ToString()[..8], order?.OrderNumber ?? "", order?.CustomerName ?? "", TripLabels.Status(t.Status.ToString()),
                    t.BudgetAmount is { } budget ? DisplayFormat.Number(budget, 2, t.Currency) : "—", PerCurrency(own),
                    t.BudgetAmount is { } b ? DisplayFormat.Number(b - spent, 2, t.Currency) : "—",
                    Km(t.PlannedDistanceMeters),
                };
            }).ToList());
    }

    private async Task<(string, string[], List<string[]>)> DriversAsync(Guid c, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DisplayFormat.Local(DateTimeOffset.UtcNow).DateTime);
        string State(DateOnly? d) => d is null ? "nema" : d < today ? $"ISTEKLO {d:dd.MM.yyyy.}" : d <= today.AddDays(30) ? $"ističe {d:dd.MM.yyyy.}" : $"{d:dd.MM.yyyy.}";
        var drivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == c).OrderBy(x => x.FullName).ToListAsync(ct);

        return ("Usklađenost vozača", ["Vozač", "Broj", "Status", "Vozačka dozvola", "Kategorije", "Kod 95", "ADR", "Tahograf kartica", "Lekarski"],
            drivers.Select(d => new[]
            {
                d.FullName, d.EmployeeNumber ?? "", DriverStatusLabel(d.Status), State(d.LicenseExpiry), d.LicenseCategories ?? "",
                State(d.Code95Expiry), State(d.AdrExpiry), State(d.TachographCardExpiry), State(d.MedicalExpiry),
            }).ToList());
    }

    private async Task<(string, string[], List<string[]>)> RoutingAsync(Guid c, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var requests = await db.ModerationRequests.AsNoTracking()
            .Where(x => x.CompanyId == c && x.CreatedAt >= start && x.CreatedAt <= end && (x.Domain == "routing" || x.Domain == "eta"))
            .OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
        var alerts = await db.OperationalAlerts.AsNoTracking()
            .Where(x => x.CompanyId == c && x.CreatedAt >= start && x.CreatedAt <= end && (x.Type == "OffRoute" || x.Type == "Delay" || x.Type == "Border"))
            .OrderByDescending(x => x.CreatedAt).ToListAsync(ct);

        return ("Izuzeci na ruti", ["Vreme", "Izvor", "Vrsta", "Opis", "Status"],
            requests.Select(x => (x.CreatedAt, Row: new[] { DisplayFormat.DateTime(x.CreatedAt), "Moderacija " + x.Number, x.Title, x.Description ?? "", RequestStatusLabel(x.Status) }))
                .Concat(alerts.Select(x => (x.CreatedAt, Row: new[] { DisplayFormat.DateTime(x.CreatedAt), "Upozorenje", AlertTypeLabel(x.Type), x.Message, AlertStatusLabel(x.Status) })))
                .OrderByDescending(x => x.CreatedAt)
                .Select(x => x.Row)
                .ToList());
    }

    private static string Km(double meters) => DisplayFormat.Number(meters / 1000, 0);

    // "120,00 EUR · 5.000,00 RSD": amounts in different currencies are never added together.
    private static string PerCurrency(IEnumerable<TransportCost> costs)
    {
        var parts = costs.GroupBy(x => string.IsNullOrWhiteSpace(x.Currency) ? "EUR" : x.Currency.ToUpperInvariant())
            .OrderBy(g => g.Key == "EUR" ? 0 : 1).ThenBy(g => g.Key)
            .Select(g => DisplayFormat.Number(g.Sum(x => x.Amount), 2, g.Key))
            .ToList();
        return parts.Count == 0 ? DisplayFormat.Number(0m, 2, "EUR") : string.Join(" · ", parts);
    }

    private static string DriverStatusLabel(DriverStatus status) => status switch
    {
        DriverStatus.Active => "Aktivan",
        DriverStatus.OnLeave => "Na odmoru",
        DriverStatus.Suspended => "Suspendovan",
        _ => "Neaktivan",
    };

    private static string RequestStatusLabel(string status) => status switch
    {
        "pending" => "Čeka odluku",
        "approved" => "Odobreno",
        "rejected" => "Odbijeno",
        _ => status,
    };

    private static string AlertTypeLabel(string type) => type switch
    {
        "OffRoute" => "Van rute",
        "Delay" => "Kašnjenje",
        "Border" => "Granica",
        _ => type,
    };

    private static string AlertStatusLabel(string status) => status switch
    {
        "Acknowledged" => "Preuzeto",
        "Snoozed" => "Odloženo",
        "Resolved" => "Rešeno",
        _ => "Otvoreno",
    };
}
