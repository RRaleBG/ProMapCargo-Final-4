using System.Globalization;
using System.Text.Json;
using ProMapCargo.Api.Models;
using Money = ProMapCargo.Api.Services.Finance.CurrencyAmount;

namespace ProMapCargo.Api.Services.Fleet;

/// <summary>
/// The Usklađenost page, built on the server: counters, one entry per vehicle or trailer with
/// everything its card and its panel show (states, Serbian labels, Belgrade dates, costs in
/// their own currency) and the choices of the document and trailer forms.
/// </summary>
public sealed record ComplianceBoard(
    ComplianceBoardKpi Kpi,
    // Trucks first, then trailers (the order the vehicles were given in).
    IReadOnlyList<ComplianceVehicle> Vehicles,
    IReadOnlyList<ComplianceChoice> DocumentTypes,
    IReadOnlyList<ComplianceChoice> Trailers,
    // "Now" for the date field of a new log entry, Europe/Belgrade ("2026-11-15T13:00").
    string NowInput)
{
    /// <summary>Vehicles and trailers together, as the list and its filters show them.</summary>
    public int CountOf(string status) => Vehicles.Count(x => x.Status == status);
}

/// <summary>Total and Compliant are the motor vehicles (trailers counted apart); Expiring and Blocked count trailers too, the same as the filters.</summary>
public sealed record ComplianceBoardKpi(int Total, int Compliant, int Expiring, int Blocked, int Trailers, int Documents);

public sealed record ComplianceChoice(string Value, string Label);

/// <summary>A labelled value with its colour class: a document check on the card, a summary box.</summary>
public sealed record ComplianceCheck(string Label, string Text, string Css, string? Meta = null);

/// <summary>A mandatory document that is missing or expired; DocumentId is the entered document to correct.</summary>
public sealed record ComplianceIssue(string Type, string Title, string Text, Guid? DocumentId);

public sealed record ComplianceDocumentRow(
    Guid Id,
    string Type,
    string Title,
    string? Number,
    DateOnly? IssueDate,
    DateOnly ExpiryDate,
    string? Issuer,
    string? Note,
    Guid? FileId,
    // "ok", "soon" (within 30 days) or "expired": DriverDocument.Of.
    string State,
    string StatusLabel,
    string StatusCss,
    string Icon,
    string IconCss,
    // "12 · MUP Pančevo".
    string Meta,
    string Until,
    // "38 dana"; null when expired.
    string? Remaining)
{
    public bool Expired => State == "expired";
}

/// <summary>A service, repair, fault or note, with the raw values its edit form is filled from.</summary>
public sealed record ComplianceLogRow(
    Guid Id,
    // VehicleLogKind by name: the value the API takes.
    string Kind,
    // Which form edits it: "service", "repair", "fault" or "note".
    string Form,
    string Title,
    string? Description,
    string Date,
    // The line under the title: date, mileage, workshop, state.
    string Line,
    bool Open,
    string Css,
    // "M" / "V" for a service, the level of a fault.
    string Badge,
    Money? Cost,
    // "2026-11-15T13:00", Europe/Belgrade.
    string OccurredInput,
    int? OdometerKm,
    string? CostInput,
    string Currency,
    string Severity,
    string? Workshop);

public sealed record ComplianceHistoryRow(string Title, string Meta, string Details, string Css);

/// <summary>The trailer tab of a truck: the pair and the state of the trailer's documents.</summary>
public sealed record ComplianceLink(string TrailerRegistration, string TrailerDescription, IReadOnlyList<ComplianceCheck> Cards);

public sealed record ComplianceVehicle(
    Guid Id,
    string Registration,
    // "Mercedes Actros", or the vehicle's name when make and model are not entered.
    string Description,
    // "Mercedes Actros · VIN WDB…".
    string Subtitle,
    bool IsTrailer,
    // "blocked", "expiring" or "compliant": the value of the status filter.
    string Status,
    string StatusLabel,
    string StatusCss,
    bool OutOfService,
    IReadOnlyList<ComplianceCheck> Checks,
    Guid? TrailerId,
    // "AB-490-PŽ · Schmitz".
    string? TrailerLine,
    // "3 kritična dokumenta" / "1 dokument ističe u 30 dana".
    string? Warning,
    IReadOnlyList<ComplianceIssue> Issues,
    IReadOnlyList<ComplianceDocumentRow> Documents,
    // Null for a trailer.
    ComplianceLink? Link,
    // For a trailer: the vehicle that tows it now.
    string? TowedBy,
    IReadOnlyList<ComplianceCheck> TrailerHistory,
    IReadOnlyList<ComplianceCheck> ServiceSummary,
    IReadOnlyList<ComplianceLogRow> Service,
    IReadOnlyList<ComplianceLogRow> Repairs,
    IReadOnlyList<ComplianceLogRow> Faults,
    IReadOnlyList<ComplianceLogRow> Notes,
    IReadOnlyList<ComplianceHistoryRow> History,
    int? OdometerKm,
    // Lower-case text the search box looks in.
    string Search)
{
    public int OpenFaults => Faults.Count(x => x.Open);
}

/// <summary>What the board is made of: the company's vehicles (trucks first) and what belongs to them.</summary>
public sealed record ComplianceBoardData(
    List<Vehicle> Vehicles,
    List<ComplianceDocument> Documents,
    List<VehicleLogEntry> Log,
    List<TrailerAssignment> Assignments,
    // Audit entries of the vehicles, newest first.
    List<AuditLog> History,
    Dictionary<Guid, string> Users);

public static class ComplianceBoardBuilder
{
    private static readonly string[] MandatoryTruck = ["registration", "technical", "euro-truck", "tachograph"];
    private static readonly string[] MandatoryTrailer = ["registration", "technical", "euro-trailer"];

    private static readonly Dictionary<string, (string Css, string Icon)> Icons = new()
    {
        ["registration"] = ("document-icon-green", "▣"),
        ["euro-truck"] = ("document-icon-green", "E6"),
        ["euro-trailer"] = ("document-icon-green", "EU"),
        ["technical"] = ("document-icon-purple", "TP"),
        ["tir"] = ("document-icon-red", "TIR"),
        ["license"] = ("document-icon-blue", "LIC"),
        ["tachograph"] = ("document-icon-cyan", "TH"),
        ["fire"] = ("document-icon-orange", "PP"),
    };

    private static readonly Dictionary<string, string> Actions = new()
    {
        ["Compliance.Document"] = "Dokument unet",
        ["Compliance.Document.Update"] = "Dokument izmenjen",
        ["Compliance.ServiceMinor"] = "Mali servis",
        ["Compliance.ServiceMajor"] = "Veliki servis",
        ["Compliance.Repair"] = "Popravka",
        ["Compliance.Fault"] = "Prijavljena greška",
        ["Compliance.Note"] = "Napomena",
        ["Compliance.Log.Update"] = "Izmenjen unos",
        ["Compliance.Resolve"] = "Označeno kao završeno",
        ["Compliance.Trailer"] = "Promena prikolice",
        ["Vehicle.Create"] = "Vozilo uneto",
        ["Vehicle.Update"] = "Podaci vozila izmenjeni",
        ["Vehicle.Assign"] = "Dodela vozača i prikolice",
    };

    /// <summary>Documents a vehicle must have valid; a missing or expired one blocks it.</summary>
    public static IReadOnlyList<string> Mandatory(Vehicle vehicle) => vehicle.Type == VehicleType.Trailer ? MandatoryTrailer : MandatoryTruck;

    /// <summary>Until when a document type is valid: the entered document with the latest date; the vehicle record's own dates fill the gaps.</summary>
    public static DateOnly? Expiry(Vehicle vehicle, string type, IEnumerable<ComplianceDocument> documents)
    {
        var document = Newest(vehicle, type, documents);
        return document?.ExpiryDate ?? type switch
        {
            "registration" => vehicle.RegistrationExpiry,
            "technical" => vehicle.TechnicalInspectionExpiry,
            "tir" => vehicle.TirExpiry,
            "euro-truck" or "euro-trailer" => vehicle.EuroConfirmationExpiry,
            "tachograph" => vehicle.TachographCalibrationExpiry,
            _ => null,
        };
    }

    /// <summary>TIR counts only for vehicles that carry one.</summary>
    public static bool CarriesTir(Vehicle vehicle, IEnumerable<ComplianceDocument> documents)
        => vehicle.TirExpiry is not null || documents.Any(d => d.VehicleId == vehicle.Id && d.DocumentType == "tir");

    public static ComplianceBoard Build(ComplianceBoardData data, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(DisplayFormat.Local(now).DateTime);
        var byId = data.Vehicles.ToDictionary(x => x.Id);
        var documents = data.Documents.ToLookup(x => x.VehicleId);
        var log = data.Log.OrderByDescending(x => x.OccurredAt).ToLookup(x => x.VehicleId);
        var assignments = data.Assignments.OrderByDescending(x => x.AssignedAt).ToLookup(x => x.VehicleId);
        var history = data.History.ToLookup(x => x.EntityId);
        var towedBy = data.Vehicles.Where(x => x.TrailerId is not null).GroupBy(x => x.TrailerId!.Value).ToDictionary(g => g.Key, g => g.First());

        // The state of one document type of a vehicle, by the shared rule (valid, within 30 days, expired, missing).
        DriverDocument Check(Vehicle v, string type) =>
            DriverDocument.Of(ComplianceQueries.DocumentTypes[type], null, Expiry(v, type, documents[v.Id]), true, today);

        ComplianceVehicle Entry(Vehicle v)
        {
            var isTrailer = v.Type == VehicleType.Trailer;
            var own = documents[v.Id].ToList();
            var carriesTir = CarriesTir(v, own);
            var required = Mandatory(v).Concat(carriesTir ? new[] { "tir" } : []).Select(type => (Type: type, Check: Check(v, type))).ToList();
            var critical = required.Count(x => x.Check.State is "expired" or "missing");
            var expiring = required.Count(x => x.Check.State == "soon");
            var outOfService = v.Status == VehicleStatus.OutOfService;
            var (status, statusLabel, statusCss) = critical > 0 || outOfService ? ("blocked", "BLOKIRANO", "status-danger")
                : expiring > 0 ? ("expiring", "ISTIČE", "status-warning")
                : ("compliant", "ISPRAVNO", "status-success");

            var registration = Check(v, "registration");
            var checks = new List<ComplianceCheck>
            {
                new("Registracija", registration.ValidUntil is { } until ? DaysText(until.DayNumber - today.DayNumber) : Word(registration.State), StateCss(registration.State)),
                StateCheck("Tehnički pregled", Check(v, "technical")),
                StateCheck(EuroLabel(v), Check(v, isTrailer ? "euro-trailer" : "euro-truck")),
            };
            if (!isTrailer)
            {
                checks.Add(carriesTir ? StateCheck("TIR", Check(v, "tir")) : new("TIR", "—", "status-good-text"));
                checks.Add(StateCheck("Tahograf", Check(v, "tachograph")));
            }

            var trailer = v.TrailerId is { } trailerId ? byId.GetValueOrDefault(trailerId) : null;
            var entries = log[v.Id].ToList();
            var service = entries.Where(x => x.Kind is VehicleLogKind.ServiceMinor or VehicleLogKind.ServiceMajor).ToList();

            return new ComplianceVehicle(
                v.Id,
                v.Registration,
                Describe(v),
                string.Join(" · ", new[] { MakeModel(v), Clean(v.VIN) is { } vin ? $"VIN {vin}" : null }.Where(x => !string.IsNullOrEmpty(x))),
                isTrailer,
                status,
                statusLabel,
                statusCss,
                outOfService,
                checks,
                trailer?.Id,
                trailer is null ? null : string.Join(" · ", new[] { trailer.Registration, MakeModel(trailer) }.Where(x => !string.IsNullOrEmpty(x))),
                critical > 0 ? Count(critical, "kritičan dokument", "kritična dokumenta", "kritičnih dokumenata")
                    : expiring > 0 ? Count(expiring, "dokument ističe", "dokumenta ističu", "dokumenata ističe") + " u 30 dana"
                    : null,
                required.Where(x => x.Check.State is "expired" or "missing").Select(x => new ComplianceIssue(
                    x.Type,
                    x.Check.Name,
                    x.Check.ValidUntil is { } expired ? $"Isteklo {Date(expired)}" : "Nedostaje",
                    Newest(v, x.Type, own)?.Id)).ToList(),
                own.OrderBy(x => x.ExpiryDate).Select(x => Document(x, today)).ToList(),
                isTrailer ? null : Link(trailer),
                isTrailer ? towedBy.GetValueOrDefault(v.Id)?.Registration : null,
                assignments[v.Id].Select(x => new ComplianceCheck(
                    Date(x.AssignedAt),
                    $"{v.Registration} → {(x.TrailerId is { } id && byId.TryGetValue(id, out var assigned) ? assigned.Registration : "bez prikolice")}",
                    "")).ToList(),
                [
                    ServiceBox("Mali servis", service.FirstOrDefault(x => x.Kind == VehicleLogKind.ServiceMinor)),
                    ServiceBox("Veliki servis", service.FirstOrDefault(x => x.Kind == VehicleLogKind.ServiceMajor)),
                    new("Trenutna km", v.OdometerKm is { } km ? Km(km) : "—", "", "poslednje očitavanje"),
                ],
                service.Select(Log).ToList(),
                entries.Where(x => x.Kind == VehicleLogKind.Repair).Select(Log).ToList(),
                entries.Where(x => x.Kind == VehicleLogKind.Fault).Select(Log).ToList(),
                entries.Where(x => x.Kind == VehicleLogKind.Note).Select(Log).ToList(),
                history[v.Id.ToString()].Select(x => History(x, data.Users, byId)).ToList(),
                v.OdometerKm,
                string.Join(' ', new[] { v.Registration, v.Make, v.Model, v.VIN, v.Name, trailer?.Registration }.Where(x => !string.IsNullOrWhiteSpace(x))).ToLowerInvariant());
        }

        // The trailer tab of a truck: the trailer's own registration, Euro confirmation and documents.
        ComplianceLink Link(Vehicle? trailer)
        {
            if (trailer is null)
            {
                return new ComplianceLink("—", "bez prikolice",
                [
                    new("Euro potvrda", "—", "status-good-text", "—"),
                    new("Registracija", "—", "status-good-text", "—"),
                    new("Dokumentacija", "—", "status-good-text", "—"),
                ]);
            }

            var euro = Check(trailer, "euro-trailer");
            var registration = Check(trailer, "registration");
            var entered = documents[trailer.Id].ToList();
            return new ComplianceLink(trailer.Registration, MakeModel(trailer),
            [
                new("Euro potvrda", Word(euro.State).ToUpper(DisplayFormat.Culture), StateCss(euro.State), euro.ValidUntil is { } until ? Date(until) : "—"),
                new("Registracija", Word(registration.State).ToUpper(DisplayFormat.Culture), StateCss(registration.State),
                    registration.ValidUntil is { } valid ? DaysText(valid.DayNumber - today.DayNumber) : "—"),
                new("Dokumentacija", $"{entered.Count(x => x.ExpiryDate >= today)} / {entered.Count}", "status-good-text", "važećih dokumenata"),
            ]);
        }

        var vehicles = data.Vehicles.Select(Entry).ToList();
        var motor = vehicles.Where(x => !x.IsTrailer).ToList();
        return new ComplianceBoard(
            new ComplianceBoardKpi(
                motor.Count,
                motor.Count(x => x.Status == "compliant"),
                vehicles.Count(x => x.Status == "expiring"),
                vehicles.Count(x => x.Status == "blocked"),
                vehicles.Count - motor.Count,
                data.Documents.Count),
            vehicles,
            ComplianceQueries.DocumentTypes.Select(x => new ComplianceChoice(x.Key, x.Value)).ToList(),
            data.Vehicles.Where(x => x.Type == VehicleType.Trailer).Select(x => new ComplianceChoice(
                x.Id.ToString(),
                string.Join(" · ", new[] { x.Registration, MakeModel(x) }.Where(part => !string.IsNullOrEmpty(part)))
                    + (towedBy.TryGetValue(x.Id, out var tractor) ? $" (sada na {tractor.Registration})" : ""))).ToList(),
            DisplayFormat.Local(now).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture));
    }

    private static ComplianceDocument? Newest(Vehicle vehicle, string type, IEnumerable<ComplianceDocument> documents)
        => documents.Where(d => d.VehicleId == vehicle.Id && d.DocumentType == type).MaxBy(d => d.ExpiryDate);

    private static ComplianceDocumentRow Document(ComplianceDocument d, DateOnly today)
    {
        var title = ComplianceQueries.DocumentTypes.GetValueOrDefault(d.DocumentType, d.DocumentType);
        var state = DriverDocument.Of(title, d.Number, d.ExpiryDate, true, today).State;
        var (iconCss, icon) = Icons.GetValueOrDefault(d.DocumentType, ("document-icon-blue", "DOC"));
        var (statusLabel, statusCss) = state switch
        {
            "expired" => ("ISTEKLO", "status-danger"),
            "soon" => ("ISTIČE", "status-warning"),
            _ => ("VALIDNO", "status-success"),
        };
        return new ComplianceDocumentRow(
            d.Id, d.DocumentType, title, Clean(d.Number), d.IssueDate, d.ExpiryDate, Clean(d.Issuer), Clean(d.Note), d.FileId,
            state, statusLabel, statusCss, icon, state == "expired" ? "document-icon-red" : iconCss,
            string.Join(" · ", new[] { Clean(d.Number), Clean(d.Issuer) }.Where(x => x is not null)),
            Date(d.ExpiryDate),
            state == "expired" ? null : DaysText(d.ExpiryDate.DayNumber - today.DayNumber));
    }

    private static ComplianceLogRow Log(VehicleLogEntry l)
    {
        var open = l.Status == VehicleLogStatus.Open;
        var date = Date(l.OccurredAt);
        var workshop = Clean(l.Workshop);
        var description = Clean(l.Description);
        var (form, css, badge, line) = l.Kind switch
        {
            VehicleLogKind.ServiceMinor => ("service", "service-small", "M", Line(date, l.OdometerKm is { } km ? Km(km) : null, workshop)),
            VehicleLogKind.ServiceMajor => ("service", "service-large", "V", Line(date, l.OdometerKm is { } km ? Km(km) : null, workshop)),
            VehicleLogKind.Repair => ("repair", open ? "repair-open" : "repair-completed", open ? "OTVORENO" : "ZAVRŠENO", Line(date, open ? "otvoreno" : "završeno", workshop)),
            VehicleLogKind.Fault => ("fault",
                open ? l.Severity == "Critical" ? "fault-critical" : "fault-warning" : "fault-resolved",
                open ? l.Severity == "Critical" ? "KRITIČNO" : "UPOZORENJE" : "REŠENO",
                Line(date, DisplayFormat.Local(l.OccurredAt).ToString("HH:mm", DisplayFormat.Culture), !open && l.ResolvedAt is { } resolved ? $"rešeno {Date(resolved)}" : null)),
            _ => ("note", "", "", Line($"Unos: {Clean(l.CreatedByName) ?? "—"}", description)),
        };
        return new ComplianceLogRow(
            l.Id, l.Kind.ToString(), form, l.Title, description, date, line, open, css, badge,
            l.Cost is { } cost ? new Money(Code(l.Currency), cost) : null,
            DisplayFormat.Local(l.OccurredAt).ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture),
            l.OdometerKm,
            l.Cost?.ToString(CultureInfo.InvariantCulture),
            Code(l.Currency),
            l.Severity == "Critical" ? "Critical" : "Warning",
            workshop);
    }

    private static ComplianceCheck ServiceBox(string label, VehicleLogEntry? last) => last is null
        ? new(label, "—", "", "nema zapisa")
        : new(label, Date(last.OccurredAt), "", last.OdometerKm is { } km ? Km(km) : "bez kilometraže");

    private static ComplianceHistoryRow History(AuditLog h, Dictionary<Guid, string> users, Dictionary<Guid, Vehicle> vehicles)
    {
        var css = h.Action.Contains("Document") || h.Action.Contains("Create") ? "audit-green"
            : h.Action.Contains("Fault") || h.Action.Contains("Resolve") ? "audit-red"
            : "audit-blue";
        return new ComplianceHistoryRow(
            Actions.GetValueOrDefault(h.Action, "Izmena podataka"),
            $"{DisplayFormat.DateTime(h.CreatedAt)} · {(h.UserId is { } user && users.TryGetValue(user, out var name) ? name : "sistem")}",
            Details(h, vehicles),
            css);
    }

    // What was written, in words: the audit entry keeps the new values as JSON.
    private static string Details(AuditLog h, Dictionary<Guid, Vehicle> vehicles)
    {
        if (string.IsNullOrWhiteSpace(h.NewValueJson)) return "";
        try
        {
            using var json = JsonDocument.Parse(h.NewValueJson);
            var value = json.RootElement;
            if (value.ValueKind != JsonValueKind.Object) return "";

            string? Text(string name) => value.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? Clean(p.GetString()) : null;
            string? Trailer() => !value.TryGetProperty("TrailerId", out var p) ? null
                : p.ValueKind == JsonValueKind.String && Guid.TryParse(p.GetString(), out var id) && vehicles.TryGetValue(id, out var trailer) ? $"prikolica {trailer.Registration}"
                : "bez prikolice";

            var parts = h.Action switch
            {
                "Compliance.Document" or "Compliance.Document.Update" =>
                [
                    Text("DocumentType") is { } type ? ComplianceQueries.DocumentTypes.GetValueOrDefault(type, type) : null,
                    Text("Number") is { } number ? $"br. {number}" : null,
                    DateOnly.TryParse(Text("ExpiryDate"), CultureInfo.InvariantCulture, out var expiry) ? $"važi do {Date(expiry)}" : null,
                ],
                "Compliance.Trailer" => [Trailer()],
                "Vehicle.Assign" =>
                [
                    value.TryGetProperty("CurrentDriverId", out var driver) ? driver.ValueKind == JsonValueKind.String ? "vozač dodeljen" : "bez vozača" : null,
                    Trailer(),
                ],
                "Vehicle.Create" or "Vehicle.Update" => [Text("Registration"), Text("Name") is { } name && name != Text("Registration") ? name : null],
                _ => new[]
                {
                    Text("Title"),
                    Text("Status") switch { "Open" => "otvoreno", "Completed" => "završeno", _ => null },
                },
            };
            return string.Join(" · ", parts.Where(x => x is not null));
        }
        catch (JsonException)
        {
            return "";
        }
    }

    private static ComplianceCheck StateCheck(string label, DriverDocument check) => new(label, Word(check.State), StateCss(check.State));

    private static string Word(string state) => state switch
    {
        "ok" => "Validno",
        "soon" => "Ističe",
        "expired" => "Isteklo",
        _ => "Nedostaje",
    };

    private static string StateCss(string state) => state switch
    {
        "ok" => "status-good-text",
        "soon" => "status-warning-text",
        _ => "status-danger-text",
    };

    // "Euro 6" from the vehicle's emission class, "Euro" when it is not entered.
    private static string EuroLabel(Vehicle v) => Clean(v.EmissionClass) is { } euro
        ? euro.Replace("euro", "Euro ", StringComparison.OrdinalIgnoreCase).Replace("  ", " ")
        : "Euro";

    private static string MakeModel(Vehicle v) => string.Join(" ", new[] { Clean(v.Make), Clean(v.Model) }.Where(x => x is not null));

    // A vehicle made from an iTrack link has only its registration as the name.
    private static string Describe(Vehicle v) => MakeModel(v) is { Length: > 0 } makeModel ? makeModel
        : Clean(v.Name) is { } name && !name.Equals(v.Registration, StringComparison.OrdinalIgnoreCase) ? name
        : "";

    private static string Line(params string?[] parts) => string.Join(" · ", parts.Where(x => !string.IsNullOrEmpty(x)));

    private static string Date(DateOnly value) => value.ToString("dd.MM.yyyy.", DisplayFormat.Culture);

    private static string Date(DateTimeOffset value) => DisplayFormat.Local(value).ToString("dd.MM.yyyy.", DisplayFormat.Culture);

    private static string Km(int value) => DisplayFormat.Number((decimal)value, 0, "km");

    // "isteklo pre 3 d", "1 dan", "38 dana".
    private static string DaysText(int days) => days < 0 ? $"isteklo pre {-days} d" : Count(days, "dan", "dana", "dana");

    // 1 dokument, 2 dokumenta, 5 dokumenata, 21 dokument.
    private static string Count(int n, string one, string few, string many)
        => $"{n} {(n % 100 is >= 11 and <= 14 ? many : (n % 10) switch { 1 => one, >= 2 and <= 4 => few, _ => many })}";

    // Stored as written; an empty currency was entered in EUR.
    private static string Code(string? currency) => string.IsNullOrWhiteSpace(currency) ? "EUR" : currency.Trim().ToUpperInvariant();

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
