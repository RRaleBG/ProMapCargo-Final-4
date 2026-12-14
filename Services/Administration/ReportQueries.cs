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
        ("profit-customer", "Zarada po klijentu"),
        ("profit-vehicle", "Zarada po vozilu"),
        ("profit-driver", "Zarada po vozaču"),
        ("profit-month", "Zarada po mesecu"),
        ("behaviour", "Ponašanje u vožnji"),
        ("co2", "Emisija CO₂ po turi (ISO 14083)"),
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
            "behaviour" => await BehaviourAsync(c, start, end, ct),
            "co2" => await EmissionsAsync(c, start, end, ct),
            "profit-customer" or "profit-vehicle" or "profit-driver" or "profit-month" => await ProfitAsync(c, type["profit-".Length..], start, end, ct),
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

    /// <summary>
    /// The report as an Excel workbook (W8): title and period on top, a bold header row, numbers
    /// written as numbers ("1.234,50" read with the Serbian culture) so Excel can add them up.
    /// </summary>
    public static byte[] Xlsx(ReportResult report)
    {
        using var stream = new MemoryStream();
        using (var document = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Create(stream, DocumentFormat.OpenXml.SpreadsheetDocumentType.Workbook))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new DocumentFormat.OpenXml.Spreadsheet.Workbook();
            var styles = workbook.AddNewPart<DocumentFormat.OpenXml.Packaging.WorkbookStylesPart>();
            styles.Stylesheet = new DocumentFormat.OpenXml.Spreadsheet.Stylesheet(
                new DocumentFormat.OpenXml.Spreadsheet.Fonts(
                    new DocumentFormat.OpenXml.Spreadsheet.Font(),
                    new DocumentFormat.OpenXml.Spreadsheet.Font(new DocumentFormat.OpenXml.Spreadsheet.Bold())),
                new DocumentFormat.OpenXml.Spreadsheet.Fills(
                    new DocumentFormat.OpenXml.Spreadsheet.Fill(new DocumentFormat.OpenXml.Spreadsheet.PatternFill { PatternType = DocumentFormat.OpenXml.Spreadsheet.PatternValues.None }),
                    new DocumentFormat.OpenXml.Spreadsheet.Fill(new DocumentFormat.OpenXml.Spreadsheet.PatternFill { PatternType = DocumentFormat.OpenXml.Spreadsheet.PatternValues.Gray125 })),
                new DocumentFormat.OpenXml.Spreadsheet.Borders(new DocumentFormat.OpenXml.Spreadsheet.Border()),
                new DocumentFormat.OpenXml.Spreadsheet.CellFormats(
                    new DocumentFormat.OpenXml.Spreadsheet.CellFormat(),
                    new DocumentFormat.OpenXml.Spreadsheet.CellFormat { FontId = 1, ApplyFont = true },
                    new DocumentFormat.OpenXml.Spreadsheet.CellFormat { NumberFormatId = 4, ApplyNumberFormat = true }));

            var sheetPart = workbook.AddNewPart<DocumentFormat.OpenXml.Packaging.WorksheetPart>();
            var data = new DocumentFormat.OpenXml.Spreadsheet.SheetData();
            void Add(IEnumerable<string> values, uint style, bool numbers)
            {
                var row = new DocumentFormat.OpenXml.Spreadsheet.Row();
                foreach (var value in values)
                {
                    var text = value ?? string.Empty;
                    var cell = numbers && decimal.TryParse(text, System.Globalization.NumberStyles.Number, DisplayFormat.Culture, out var number) && text.Length > 0 && !text.StartsWith('0')
                        ? new DocumentFormat.OpenXml.Spreadsheet.Cell { DataType = DocumentFormat.OpenXml.Spreadsheet.CellValues.Number, CellValue = new DocumentFormat.OpenXml.Spreadsheet.CellValue(number), StyleIndex = 2 }
                        : new DocumentFormat.OpenXml.Spreadsheet.Cell { DataType = DocumentFormat.OpenXml.Spreadsheet.CellValues.InlineString, InlineString = new DocumentFormat.OpenXml.Spreadsheet.InlineString(new DocumentFormat.OpenXml.Spreadsheet.Text(text)), StyleIndex = style };
                    row.Append(cell);
                }

                data.Append(row);
            }

            Add([report.Title], 1, false);
            Add([$"Period: {DisplayFormat.Local(report.From):dd.MM.yyyy.} – {DisplayFormat.Local(report.To):dd.MM.yyyy.}"], 0, false);
            Add([], 0, false);
            Add(report.Columns, 1, false);
            foreach (var line in report.Rows)
            {
                Add(line, 0, true);
            }

            sheetPart.Worksheet = new DocumentFormat.OpenXml.Spreadsheet.Worksheet(
                new DocumentFormat.OpenXml.Spreadsheet.Columns(new DocumentFormat.OpenXml.Spreadsheet.Column { Min = 1, Max = (uint)Math.Max(1, report.Columns.Length), Width = 20, CustomWidth = true }),
                data);
            var sheets = workbook.Workbook.AppendChild(new DocumentFormat.OpenXml.Spreadsheet.Sheets());
            sheets.Append(new DocumentFormat.OpenXml.Spreadsheet.Sheet { Id = workbook.GetIdOfPart(sheetPart), SheetId = 1, Name = "Izveštaj" });
            workbook.Workbook.Save();
        }

        return stream.ToArray();
    }

    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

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

    /// <summary>
    /// Profit of the orders delivered in the period (W8), grouped by client, vehicle, driver or
    /// month and per currency (never added across currencies): agreed price, costs of the order
    /// and its trips (not rejected; driver payments left out, the driver's share is its own
    /// column), the driver's share of the price, profit and margin.
    /// </summary>
    private async Task<(string, string[], List<string[]>)> ProfitAsync(Guid c, string by, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var trips = await db.Trips.AsNoTracking().Where(x => x.CompanyId == c).Select(x => new { x.Id, x.TransportOrderId, x.CompletedAt, x.VehicleId, x.DriverId }).ToListAsync(ct);
        var orders = (await db.TransportOrders.AsNoTracking()
                .Where(x => x.CompanyId == c && (x.Status == TransportOrderStatus.Delivered || x.Status == TransportOrderStatus.Closed))
                .ToListAsync(ct))
            .Select(o =>
            {
                var trip = trips.Where(t => t.TransportOrderId == o.Id).OrderByDescending(t => t.CompletedAt).FirstOrDefault();
                return (Order: o, DoneAt: trip?.CompletedAt ?? o.UpdatedAt, VehicleId: trip?.VehicleId ?? o.VehicleId, DriverId: trip?.DriverId ?? o.DriverId, TripIds: trips.Where(t => t.TransportOrderId == o.Id).Select(t => t.Id).ToList());
            })
            .Where(x => x.DoneAt >= start && x.DoneAt <= end)
            .ToList();

        var orderIds = orders.Select(x => x.Order.Id).ToList();
        var tripIds = orders.SelectMany(x => x.TripIds).ToList();
        var costs = await db.TransportCosts.AsNoTracking()
            .Where(x => x.CompanyId == c && x.Status != TransportCostStatus.Rejected && x.Category != TransportCostCategory.Payment
                        && ((x.TransportOrderId != null && orderIds.Contains(x.TransportOrderId.Value)) || (x.TripId != null && tripIds.Contains(x.TripId.Value))))
            .ToListAsync(ct);
        var customers = await db.Customers.AsNoTracking().Where(x => x.CompanyId == c).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == c).ToDictionaryAsync(x => x.Id, x => x.Registration, ct);
        var drivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == c).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);

        string Group((TransportOrder Order, DateTimeOffset DoneAt, Guid? VehicleId, Guid? DriverId, List<Guid> TripIds) x) => by switch
        {
            "customer" => x.Order.CustomerId is { } id && customers.TryGetValue(id, out var name) ? name : x.Order.CustomerName,
            "vehicle" => x.VehicleId is { } v && vehicles.TryGetValue(v, out var reg) ? reg : "bez vozila",
            "driver" => x.DriverId is { } d && drivers.TryGetValue(d, out var full) ? full : "bez vozača",
            _ => DisplayFormat.Local(x.DoneAt).ToString("yyyy-MM"),
        };

        var (title, first) = by switch
        {
            "customer" => ("Zarada po klijentu", "Klijent"),
            "vehicle" => ("Zarada po vozilu", "Vozilo"),
            "driver" => ("Zarada po vozaču", "Vozač"),
            _ => ("Zarada po mesecu", "Mesec"),
        };

        var rows = orders
            .GroupBy(x => (Group: Group(x), Currency: x.Order.Currency))
            .Select(g =>
            {
                var revenue = g.Sum(x => x.Order.TransportPrice ?? 0);
                var ids = g.Select(x => x.Order.Id).ToHashSet();
                var trip = g.SelectMany(x => x.TripIds).ToHashSet();
                var spent = costs.Where(x => x.Currency == g.Key.Currency && ((x.TransportOrderId is { } o && ids.Contains(o)) || (x.TripId is { } t && trip.Contains(t)))).Sum(x => x.Amount);
                var driverShare = g.Sum(x => (x.Order.TransportPrice ?? 0) * (x.Order.DriverEarningPercent ?? 0) / 100m);
                var profit = revenue - spent - driverShare;
                var otherCurrencies = costs.Where(x => x.Currency != g.Key.Currency && ((x.TransportOrderId is { } o && ids.Contains(o)) || (x.TripId is { } t && trip.Contains(t)))).ToList();
                return (g.Key.Group, Profit: profit, Row: new[]
                {
                    g.Key.Group, g.Key.Currency, g.Count().ToString(),
                    DisplayFormat.Number(revenue, 2), DisplayFormat.Number(spent, 2), DisplayFormat.Number(driverShare, 2), DisplayFormat.Number(profit, 2),
                    revenue > 0 ? DisplayFormat.Number((double)(profit / revenue * 100m), 1, "%") : "—",
                    otherCurrencies.Count == 0 ? "" : PerCurrency(otherCurrencies),
                });
            })
            .OrderBy(x => by == "month" ? x.Group : "").ThenByDescending(x => x.Profit)
            .Select(x => x.Row)
            .ToList();

        return (title, [first, "Valuta", "Nalozi", "Prihod", "Troškovi", "Vozač (udeo)", "Zarada", "Marža", "Troškovi u drugoj valuti"], rows);
    }

    /// <summary>
    /// Driving behaviour (W9): speeding episodes per vehicle from its positions (phone and iTrack)
    /// against the vehicle's own limit + 5 km/h for a minute or more (SpeedingAnalysis).
    /// Engine idling needs the engine speed sensor, which the iTrack links do not send now.
    /// </summary>
    /// <summary>
    /// CO2e of the trips finished in the period (<see cref="Emissions"/>): fuel measured by iTrack
    /// over the trip when the vehicle has fuel samples, else km x the vehicle's average, else the
    /// default; the last row adds them up.
    /// </summary>
    private async Task<(string, string[], List<string[]>)> EmissionsAsync(Guid c, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var trips = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == c && x.Status == TripStatus.Completed && x.CompletedAt >= start && x.CompletedAt <= end)
            .OrderBy(x => x.CompletedAt).ToListAsync(ct);
        var orderIds = trips.Select(x => x.TransportOrderId).Distinct().ToList();
        var orders = await db.TransportOrders.AsNoTracking().Where(x => x.CompanyId == c && orderIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var vehicleIds = trips.Where(x => x.VehicleId != null).Select(x => x.VehicleId!.Value).Distinct().ToList();
        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == c && vehicleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var first = trips.Select(x => x.StartedAt ?? x.CreatedAt).DefaultIfEmpty(start).Min();
        var samples = (await db.VehicleFuelSamples.AsNoTracking()
                .Where(x => x.CompanyId == c && vehicleIds.Contains(x.VehicleId) && x.At >= first.AddDays(-30) && x.At <= end)
                .OrderBy(x => x.At)
                .Select(x => new { x.VehicleId, Point = new FuelPoint(x.At, x.FuelLiters, x.OdometerKm, x.SpeedKmh) })
                .ToListAsync(ct))
            .GroupBy(x => x.VehicleId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Point).ToList());
        // The vehicle's own consumption over the samples loaded (up to 30 days before the first trip).
        var averages = samples.ToDictionary(x => x.Key, x => FuelAnalysis.Analyze(x.Value).LitersPer100Km);

        decimal liters = 0, wtw = 0, ttw = 0, tonneKm = 0;
        var rows = new List<string[]>();
        foreach (var t in trips)
        {
            orders.TryGetValue(t.TransportOrderId, out var order);
            var vehicle = t.VehicleId is Guid vid ? vehicles.GetValueOrDefault(vid) : null;
            var from = t.StartedAt ?? t.CreatedAt;
            var to = t.CompletedAt ?? end;
            decimal? measured = vehicle is not null && samples.TryGetValue(vehicle.Id, out var points)
                ? FuelAnalysis.Analyze(points.Where(x => x.At >= from && x.At <= to).ToList()).UsedLiters
                : null;
            var distance = t.RouteCoveredMeters > 0 ? t.RouteCoveredMeters : t.PlannedDistanceMeters;
            var e = Emissions.ForTrip(vehicle?.Fuel ?? FuelType.Diesel, distance, measured,
                vehicle is null ? null : averages.GetValueOrDefault(vehicle.Id), order?.CargoWeightTons);
            liters += e.FuelLiters;
            wtw += e.WellToWheelKg ?? 0;
            ttw += e.TankToWheelKg ?? 0;
            tonneKm += e.TonneKm ?? 0;
            rows.Add(
            [
                t.TripNumber ?? t.Id.ToString()[..8], order?.OrderNumber ?? "", order?.CustomerName ?? "", vehicle?.Registration ?? "",
                Km(distance), DisplayFormat.Number(e.FuelLiters, 1), Emissions.BasisLabel(e.Basis),
                DisplayFormat.Number(e.WellToWheelKg, 1), DisplayFormat.Number(e.TankToWheelKg, 1),
                DisplayFormat.Number(e.TonneKm, 0), DisplayFormat.Number(e.GramsPerTonneKm, 1),
            ]);
        }

        if (rows.Count > 0)
        {
            rows.Add(
            [
                "Ukupno", "", "", "", Km(trips.Sum(t => t.RouteCoveredMeters > 0 ? t.RouteCoveredMeters : t.PlannedDistanceMeters)),
                DisplayFormat.Number(liters, 1), "", DisplayFormat.Number(wtw, 1), DisplayFormat.Number(ttw, 1), DisplayFormat.Number(tonneKm, 0),
                tonneKm > 0 ? DisplayFormat.Number(Math.Round(wtw * 1000m / tonneKm, 1), 1) : "—",
            ]);
        }

        return ("Emisija CO₂e po turi (ISO 14083, faktori EN 16258)",
            ["Tura", "Nalog", "Klijent", "Vozilo", "Km", "Gorivo (l)", "Izvor goriva", "CO₂e WTW (kg)", "CO₂e TTW (kg)", "t·km", "g CO₂e/t·km"],
            rows);
    }

    private async Task<(string, string[], List<string[]>)> BehaviourAsync(Guid c, DateTimeOffset start, DateTimeOffset end, CancellationToken ct)
    {
        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == c && x.Type != VehicleType.Trailer).OrderBy(x => x.Registration).ToListAsync(ct);
        var drivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == c).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        var rows = new List<string[]>();
        foreach (var vehicle in vehicles)
        {
            var points = await db.VehiclePositionEvents.AsNoTracking()
                .Where(x => x.CompanyId == c && x.VehicleId == vehicle.Id && x.Timestamp >= start && x.Timestamp <= end)
                .OrderBy(x => x.Timestamp)
                .Select(x => new { x.Timestamp, x.SpeedKmh, x.Latitude, x.Longitude, x.DriverId })
                .ToListAsync(ct);
            if (points.Count == 0) continue;

            var limit = (double)(vehicle.MaxSpeedKmh > 0 ? vehicle.MaxSpeedKmh : 90);
            var episodes = SpeedingAnalysis.Episodes(points.Select(p => new SpeedPoint(p.Timestamp, p.SpeedKmh, p.Latitude, p.Longitude)), limit);
            var driverIds = points.Where(p => p.DriverId != null).Select(p => p.DriverId!.Value).Distinct().ToList();
            var driverNames = driverIds.Count > 0
                ? string.Join(", ", driverIds.Select(id => drivers.GetValueOrDefault(id, "?")))
                : vehicle.CurrentDriverId is { } current && drivers.TryGetValue(current, out var name) ? name : "";
            rows.Add([
                vehicle.Registration,
                driverNames,
                DisplayFormat.Number(limit, 0, "km/h"),
                episodes.Count.ToString(),
                DisplayFormat.Number(episodes.Sum(e => e.Duration.TotalMinutes), 0),
                episodes.Count == 0 ? "—" : DisplayFormat.Number(episodes.Max(e => e.MaxKmh), 0, "km/h"),
                episodes.Count == 0 ? "—" : DisplayFormat.Number(episodes.Max(e => e.Duration.TotalMinutes), 1, "min"),
                episodes.Count == 0 ? "—" : DisplayFormat.DateTime(episodes[^1].Start),
                points.Count.ToString(),
            ]);
        }

        return ("Ponašanje u vožnji (prekoračenje brzine)", ["Vozilo", "Vozač", "Ograničenje vozila", "Prekoračenja", "Minuta preko", "Najveća brzina", "Najduže", "Poslednje", "Pozicija u periodu"], rows);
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
