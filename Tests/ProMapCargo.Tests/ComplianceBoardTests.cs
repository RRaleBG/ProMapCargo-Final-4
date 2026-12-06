using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Fleet;

namespace ProMapCargo.Tests;

/// <summary>The Usklađenost board: vehicle states, Serbian labels, Belgrade dates and costs in their own currency.</summary>
public class ComplianceBoardTests
{
    // 15.11.2026. 13:00 in Belgrade (UTC+1).
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 15);

    private readonly List<Vehicle> vehicles = [];
    private readonly List<ComplianceDocument> documents = [];
    private readonly List<VehicleLogEntry> log = [];
    private readonly List<TrailerAssignment> assignments = [];
    private readonly List<AuditLog> history = [];
    private readonly Guid user = Guid.NewGuid();

    // A truck whose own dates are all valid for a year.
    private Vehicle Truck(string registration)
    {
        var vehicle = new Vehicle
        {
            Id = Guid.NewGuid(), Registration = registration, Type = VehicleType.Tractor, Make = "Volvo", Model = "FH",
            RegistrationExpiry = Today.AddDays(365), TechnicalInspectionExpiry = Today.AddDays(365),
            EuroConfirmationExpiry = Today.AddDays(365), TachographCalibrationExpiry = Today.AddDays(365),
        };
        vehicles.Add(vehicle);
        return vehicle;
    }

    private Vehicle Trailer(string registration)
    {
        var vehicle = new Vehicle
        {
            Id = Guid.NewGuid(), Registration = registration, Type = VehicleType.Trailer, Make = "Schmitz",
            RegistrationExpiry = Today.AddDays(365), TechnicalInspectionExpiry = Today.AddDays(365), EuroConfirmationExpiry = Today.AddDays(365),
        };
        vehicles.Add(vehicle);
        return vehicle;
    }

    private ComplianceDocument Document(Vehicle vehicle, string type, DateOnly expiry, string? number = null)
    {
        var document = new ComplianceDocument { Id = Guid.NewGuid(), VehicleId = vehicle.Id, DocumentType = type, ExpiryDate = expiry, Number = number };
        documents.Add(document);
        return document;
    }

    private VehicleLogEntry Entry(Vehicle vehicle, VehicleLogKind kind, string title, DateTimeOffset at, VehicleLogStatus status = VehicleLogStatus.Completed)
    {
        var entry = new VehicleLogEntry { Id = Guid.NewGuid(), VehicleId = vehicle.Id, Kind = kind, Title = title, OccurredAt = at, Status = status };
        log.Add(entry);
        return entry;
    }

    private void Audit(Vehicle vehicle, string action, string json, DateTimeOffset at)
        => history.Add(new AuditLog { Id = Guid.NewGuid(), UserId = user, Action = action, EntityType = nameof(Vehicle), EntityId = vehicle.Id.ToString(), NewValueJson = json, CreatedAt = at });

    private ComplianceBoard Build(DateTimeOffset? now = null) => ComplianceBoardBuilder.Build(
        new ComplianceBoardData(vehicles, documents, log, assignments, history, new() { [user] = "Mira Dispečer" }), now ?? Now);

    [Fact]
    public void A_vehicle_is_blocked_expiring_or_compliant_and_trailers_are_counted_apart()
    {
        Truck("BG 100-AA");
        var expiring = Truck("BG 200-BB");
        expiring.TechnicalInspectionExpiry = Today.AddDays(30);
        var blocked = Truck("BG 300-CC");
        blocked.RegistrationExpiry = Today.AddDays(-1);
        blocked.TachographCalibrationExpiry = null;
        var outOfService = Truck("BG 400-DD");
        outOfService.Status = VehicleStatus.OutOfService;
        var trailer = Trailer("AA 001-BG");
        trailer.EuroConfirmationExpiry = null;

        var board = Build();

        // Blocked counts the trailer too, the same number the filter shows (AB-490-PŽ was blocked while the counter said 0).
        Assert.Equal(new ComplianceBoardKpi(Total: 4, Compliant: 1, Expiring: 1, Blocked: 3, Trailers: 1, Documents: 0), board.Kpi);
        Assert.Equal(board.Kpi.Blocked, board.CountOf("blocked"));

        var ok = board.Vehicles[0];
        Assert.Equal(("compliant", "ISPRAVNO", "status-success"), (ok.Status, ok.StatusLabel, ok.StatusCss));
        Assert.Null(ok.Warning);
        Assert.Equal(["Registracija", "Tehnički pregled", "Euro", "TIR", "Tahograf"], ok.Checks.Select(x => x.Label));
        Assert.Equal(["365 dana", "Validno", "Validno", "—", "Validno"], ok.Checks.Select(x => x.Text));

        var soon = board.Vehicles[1];
        Assert.Equal(("expiring", "ISTIČE"), (soon.Status, soon.StatusLabel));
        Assert.Equal("1 dokument ističe u 30 dana", soon.Warning);
        Assert.Empty(soon.Issues);

        var bad = board.Vehicles[2];
        Assert.Equal(("blocked", "BLOKIRANO", "status-danger"), (bad.Status, bad.StatusLabel, bad.StatusCss));
        Assert.Equal("2 kritična dokumenta", bad.Warning);
        Assert.Equal(["registration: Isteklo 14.11.2026.", "tachograph: Nedostaje"], bad.Issues.Select(x => $"{x.Type}: {x.Text}"));
        Assert.Equal(("isteklo pre 1 d", "status-danger-text"), (bad.Checks[0].Text, bad.Checks[0].Css));

        // Out of service blocks a vehicle whose documents are all valid.
        Assert.Equal("blocked", board.Vehicles[3].Status);
        Assert.True(board.Vehicles[3].OutOfService);
        Assert.Empty(board.Vehicles[3].Issues);

        // A trailer has no tachograph and no TIR check.
        var towed = board.Vehicles[4];
        Assert.True(towed.IsTrailer);
        Assert.Equal(["Registracija", "Tehnički pregled", "Euro"], towed.Checks.Select(x => x.Label));
        Assert.Equal(["Euro potvrda · prikolica"], towed.Issues.Select(x => x.Title));
    }

    [Fact]
    public void The_newest_entered_document_counts_and_TIR_only_when_the_vehicle_carries_one()
    {
        var truck = Truck("BG 100-AA");
        truck.RegistrationExpiry = Today.AddDays(-40);
        Document(truck, "registration", Today.AddDays(-10), "stara");
        var current = Document(truck, "registration", Today.AddDays(200), "nova");

        var board = Build();
        var row = board.Vehicles[0];
        Assert.Equal("compliant", row.Status);
        Assert.Equal("200 dana", row.Checks[0].Text);
        // Both entered documents are listed, the replaced one as expired.
        Assert.Equal(["ISTEKLO", "VALIDNO"], row.Documents.Select(x => x.StatusLabel));
        Assert.Equal(("05.11.2026.", null), (row.Documents[0].Until, row.Documents[0].Remaining));
        Assert.Equal(("Saobraćajna dozvola", "nova", "200 dana"), (row.Documents[1].Title, row.Documents[1].Meta, row.Documents[1].Remaining));
        Assert.Equal(2, board.Kpi.Documents);

        // An expired TIR blocks the vehicle; the issue points to the entered document to correct.
        var tir = Document(truck, "tir", Today.AddDays(-2));
        current.ExpiryDate = Today.AddDays(5);
        row = Build().Vehicles[0];
        Assert.Equal("blocked", row.Status);
        Assert.Equal(("tir", "TIR sertifikat", tir.Id), (row.Issues[0].Type, row.Issues[0].Title, row.Issues[0].DocumentId!.Value));
        Assert.Equal("1 kritičan dokument", row.Warning);
        Assert.Equal(("Isteklo", "status-danger-text"), (row.Checks[3].Text, row.Checks[3].Css));
        Assert.Equal(("ISTIČE", "5 dana"), (row.Documents[2].StatusLabel, row.Documents[2].Remaining));
    }

    [Fact]
    public void Today_is_the_day_in_Belgrade()
    {
        var truck = Truck("BG 100-AA");
        truck.RegistrationExpiry = Today;

        Assert.Equal("0 dana", Build().Vehicles[0].Checks[0].Text);
        // 23:30 UTC on the 15th is already the 16th in Belgrade: the registration ran out yesterday.
        var late = Build(new DateTimeOffset(2026, 11, 15, 23, 30, 0, TimeSpan.Zero));
        Assert.Equal("isteklo pre 1 d", late.Vehicles[0].Checks[0].Text);
        Assert.Equal("blocked", late.Vehicles[0].Status);
        Assert.Equal("2026-11-16T00:30", late.NowInput);
    }

    [Fact]
    public void Log_entries_have_Serbian_labels_Belgrade_times_and_costs_in_their_own_currency()
    {
        var truck = Truck("BG 100-AA");
        truck.OdometerKm = 1043590;
        var minor = Entry(truck, VehicleLogKind.ServiceMinor, "Zamena ulja", new DateTimeOffset(2026, 11, 10, 23, 30, 0, TimeSpan.Zero));
        (minor.OdometerKm, minor.Cost, minor.Currency, minor.Workshop) = (1040000, 18500.5m, "rsd", "Servis Petrović");
        var major = Entry(truck, VehicleLogKind.ServiceMajor, "Veliki servis", Now.AddDays(-60));
        major.Cost = 950m;
        var repair = Entry(truck, VehicleLogKind.Repair, "Kočnice", Now.AddDays(-1), VehicleLogStatus.Open);
        var critical = Entry(truck, VehicleLogKind.Fault, "Curi ulje", Now.AddHours(-2), VehicleLogStatus.Open);
        critical.Severity = "Critical";
        var solved = Entry(truck, VehicleLogKind.Fault, "Sijalica", Now.AddDays(-3));
        solved.ResolvedAt = Now.AddDays(-2);
        var note = Entry(truck, VehicleLogKind.Note, "Pozvati servis", Now);
        (note.CreatedByName, note.Description) = ("Mira", "do petka");

        var row = Build().Vehicles[0];

        // Newest first; the amount keeps its currency and is never shown as euros.
        Assert.Equal(["Zamena ulja", "Veliki servis"], row.Service.Select(x => x.Title));
        var service = row.Service[0];
        Assert.Equal(("service", "ServiceMinor", "M", "service-small"), (service.Form, service.Kind, service.Badge, service.Css));
        Assert.Equal("11.11.2026. · 1.040.000 km · Servis Petrović", service.Line);
        Assert.Equal("18.500,50 RSD", service.Cost!.Text);
        Assert.Equal(("2026-11-11T00:30", "18500.5", "RSD"), (service.OccurredInput, service.CostInput, service.Currency));
        Assert.Equal("950,00 EUR", row.Service[1].Cost!.Text);
        Assert.Equal(["Mali servis: 11.11.2026. (1.040.000 km)", "Veliki servis: 16.09.2026. (bez kilometraže)", "Trenutna km: 1.043.590 km (poslednje očitavanje)"],
            row.ServiceSummary.Select(x => $"{x.Label}: {x.Text} ({x.Meta})"));

        Assert.Equal(("repair-open", "OTVORENO", "14.11.2026. · otvoreno"), (row.Repairs[0].Css, row.Repairs[0].Badge, row.Repairs[0].Line));
        Assert.Null(row.Repairs[0].Cost);

        Assert.Equal(1, row.OpenFaults);
        Assert.Equal(("fault-critical", "KRITIČNO", "15.11.2026. · 11:00", "Critical"), (row.Faults[0].Css, row.Faults[0].Badge, row.Faults[0].Line, row.Faults[0].Severity));
        Assert.Equal(("fault-resolved", "REŠENO", "12.11.2026. · 13:00 · rešeno 13.11.2026."), (row.Faults[1].Css, row.Faults[1].Badge, row.Faults[1].Line));

        Assert.Equal(("note", "Unos: Mira · do petka"), (row.Notes[0].Form, row.Notes[0].Line));
    }

    [Fact]
    public void The_trailer_tab_and_the_history_are_written_in_Serbian()
    {
        var truck = Truck("BG 100-AA");
        var trailer = Trailer("AA 001-BG");
        trailer.RegistrationExpiry = Today.AddDays(12);
        var free = Trailer("AA 002-BG");
        truck.TrailerId = trailer.Id;
        Document(trailer, "euro-trailer", Today.AddDays(90));
        Document(trailer, "technical", Today.AddDays(-5));
        assignments.Add(new TrailerAssignment { VehicleId = truck.Id, TrailerId = null, AssignedAt = Now.AddDays(-9) });
        assignments.Add(new TrailerAssignment { VehicleId = truck.Id, TrailerId = trailer.Id, AssignedAt = Now.AddDays(-2) });
        Audit(truck, "Compliance.Document", """{"DocumentType":"tir","Number":"T-7","ExpiryDate":"2027-11-14"}""", Now.AddHours(-1));
        Audit(truck, "Compliance.Trailer", $$"""{"TrailerId":"{{trailer.Id}}"}""", Now.AddHours(-2));
        Audit(truck, "Compliance.Fault", """{"Title":"Curi ulje","Cost":null,"Status":"Open"}""", Now.AddHours(-3));
        Audit(truck, "Vehicle.Assign", $$"""{"Registration":"BG 100-AA","CurrentDriverId":null,"TrailerId":"{{trailer.Id}}"}""", Now.AddHours(-4));
        Audit(truck, "Vehicle.Something", "not json", Now.AddHours(-5));

        var board = Build();
        var row = board.Vehicles[0];

        Assert.Equal("AA 001-BG · Schmitz", row.TrailerLine);
        Assert.Equal(("AA 001-BG", "Schmitz"), (row.Link!.TrailerRegistration, row.Link.TrailerDescription));
        Assert.Equal(["Euro potvrda: VALIDNO (13.02.2027.)", "Registracija: ISTIČE (12 dana)", "Dokumentacija: 1 / 2 (važećih dokumenata)"],
            row.Link.Cards.Select(x => $"{x.Label}: {x.Text} ({x.Meta})"));
        Assert.Equal(["13.11.2026.: BG 100-AA → AA 001-BG", "06.11.2026.: BG 100-AA → bez prikolice"], row.TrailerHistory.Select(x => $"{x.Label}: {x.Text}"));
        Assert.Contains("aa 001-bg", row.Search);

        Assert.Equal(
        [
            "Dokument unet | 15.11.2026. 12:00 · Mira Dispečer | TIR sertifikat · br. T-7 · važi do 14.11.2027.",
            "Promena prikolice | 15.11.2026. 11:00 · Mira Dispečer | prikolica AA 001-BG",
            "Prijavljena greška | 15.11.2026. 10:00 · Mira Dispečer | Curi ulje · otvoreno",
            "Dodela vozača i prikolice | 15.11.2026. 09:00 · Mira Dispečer | bez vozača · prikolica AA 001-BG",
            "Izmena podataka | 15.11.2026. 08:00 · Mira Dispečer | ",
        ], row.History.Select(x => $"{x.Title} | {x.Meta} | {x.Details}"));

        // A trailer shows who tows it, and the form's choices say which trailer is taken.
        Assert.Null(board.Vehicles[1].Link);
        Assert.Equal("BG 100-AA", board.Vehicles[1].TowedBy);
        Assert.Null(board.Vehicles[2].TowedBy);
        Assert.Equal(["AA 001-BG · Schmitz (sada na BG 100-AA)", "AA 002-BG · Schmitz"], board.Trailers.Select(x => x.Label));
        Assert.Equal(free.Id.ToString(), board.Trailers[1].Value);
    }
}
