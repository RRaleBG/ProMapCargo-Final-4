using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Fleet;

// IVehicleService: Vehicles of the company: list, details, new vehicle, driver and trailer assignment.
public sealed class VehicleService(ProMapCargoDbContext context, ICurrentUserContext currentUser, AuditWriter auditWriter)
    : CompanyScopedService(context, currentUser, auditWriter), IVehicleService
{
    public Task<List<Vehicle>> VehiclesAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("vehicles.manage", "dispatch.manage", "trips.manage", "compliance.manage");

        return db.Vehicles
            .Where(x => x.CompanyId == companyId)
            .OrderBy(x => x.Registration)
            .ToListAsync(ct);
    }

    public async Task<VehicleBoard> VehicleBoardAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("vehicles.manage", "dispatch.manage", "trips.manage", "compliance.manage");

        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == companyId).OrderBy(x => x.Registration).ToListAsync(ct);
        var ids = vehicles.Select(x => x.Id).ToList();
        var drivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == companyId)
            .OrderBy(x => x.FullName)
            .Select(x => new { x.Id, x.FullName })
            .ToListAsync(ct);

        // The trip of each vehicle as it is now: Active or Paused, else the next Planned one.
        var openTrips = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.VehicleId != null && ids.Contains(x.VehicleId.Value) &&
                        (x.Status == TripStatus.Active || x.Status == TripStatus.Paused || x.Status == TripStatus.Planned))
            .Select(x => new { VehicleId = x.VehicleId!.Value, x.Id, x.TripNumber, x.DriverId, x.TransportOrderId, x.Status, x.ExecutionState, x.LastGpsAt, At = x.StartedAt ?? x.PlannedStartAt ?? x.CreatedAt })
            .ToListAsync(ct);
        var orderIds = openTrips.Select(x => x.TransportOrderId).Distinct().ToList();
        var stops = await db.TransportStops.AsNoTracking().Where(x => x.CompanyId == companyId && orderIds.Contains(x.TransportOrderId))
            .OrderBy(x => x.Sequence).ToListAsync(ct);

        // Vehicle has no last-GPS column: the newest position sent for it (phone or telematics).
        var since = DateTimeOffset.UtcNow.AddDays(-30);
        var lastFixes = await db.VehiclePositionEvents.AsNoTracking()
            .Where(x => x.CompanyId == companyId && ids.Contains(x.VehicleId) && x.Timestamp > since)
            .GroupBy(x => x.VehicleId)
            .Select(g => new { VehicleId = g.Key, At = g.Max(x => x.Timestamp) })
            .ToDictionaryAsync(x => x.VehicleId, x => x.At, ct);

        var today = DateOnly.FromDateTime(DisplayFormat.Local(DateTimeOffset.UtcNow).DateTime);
        var now = DateTimeOffset.UtcNow;
        var byId = vehicles.ToDictionary(x => x.Id);

        var rows = vehicles.Select(v =>
        {
            var isTrailer = v.Type == VehicleType.Trailer;
            var trip = openTrips.Where(x => x.VehicleId == v.Id)
                .OrderBy(x => x.Status == TripStatus.Planned ? 1 : 0)
                .ThenByDescending(x => x.At)
                .FirstOrDefault();
            var own = trip is null ? [] : stops.Where(s => s.TransportOrderId == trip.TransportOrderId).ToList();
            var driverId = v.CurrentDriverId ?? trip?.DriverId;
            var driver = driverId is Guid d ? drivers.FirstOrDefault(x => x.Id == d) : null;
            var trailer = v.TrailerId is Guid t ? byId.GetValueOrDefault(t) : null;
            var towing = isTrailer ? vehicles.FirstOrDefault(x => x.TrailerId == v.Id) : null;

            var fix = lastFixes.TryGetValue(v.Id, out var at) ? at : (DateTimeOffset?)null;
            if (trip?.LastGpsAt is { } tripFix && (fix is null || tripFix > fix)) fix = tripFix;
            var minutes = fix is { } seen ? (now - seen).TotalMinutes : (double?)null;
            var (gpsState, gpsLabel) = minutes switch
            {
                null => ("offline", isTrailer ? "—" : "Bez GPS-a"),
                <= 2 => ("online", "GPS online"),
                <= 15 => ("stale", $"GPS pre {minutes:0} min"),
                _ => ("offline", "GPS bez signala"),
            };
            var (statusLabel, statusCss) = VehicleLabels.Status(v.Status);

            return new VehicleRow(
                v.Id,
                v.Registration,
                Describe(v),
                v.VIN,
                v.Make,
                v.Model,
                v.Year,
                isTrailer,
                VehicleLabels.Type(v.Type),
                Tons(v.GrossWeightTons) + (v.EmptyWeightTons is { } empty ? $" (prazno {Tons(empty)})" : ""),
                v.Status.ToString(),
                statusLabel,
                statusCss,
                driver?.Id,
                driver?.FullName,
                trip?.Id,
                trip?.TripNumber,
                trip is null ? null : TripLabels.State(trip.ExecutionState.ToString()),
                own.Count == 0 ? null : $"{own[0].City ?? own[0].Name} → {own[^1].City ?? own[^1].Name}",
                gpsState,
                gpsLabel,
                fix,
                v.FleetNumber,
                VehicleLabels.Euro(v.EmissionClass),
                v.FuelCard,
                trailer?.Id,
                trailer is null ? null : $"{trailer.Registration} · {Describe(trailer)}",
                towing?.Registration,
                v.OdometerKm,
                $"{Meters(v.LengthMeters)} × {Meters(v.WidthMeters)} × {Meters(v.HeightMeters)} m",
                $"{v.Axles} / {Tons(v.AxleLoadTons)}",
                v.Notes,
                [
                    DriverDocument.Of("Registracija", null, v.RegistrationExpiry, true, today),
                    DriverDocument.Of("Tehnički pregled", null, v.TechnicalInspectionExpiry, true, today),
                    DriverDocument.Of("Tahograf", null, v.TachographCalibrationExpiry, !isTrailer, today),
                    DriverDocument.Of("TIR", null, v.TirExpiry, false, today),
                ]);
        }).ToList();

        var motor = rows.Where(x => !x.IsTrailer).ToList();
        return new VehicleBoard(
            new VehicleBoardKpi(
                motor.Count,
                motor.Count(x => x.Status == nameof(VehicleStatus.Active)),
                // Trailers too: a trailer with an expired registration stops the truck as well.
                rows.Count(x => x.DocumentsState is "expired" or "soon"),
                motor.Count(x => x.Status is nameof(VehicleStatus.Inactive) or nameof(VehicleStatus.OutOfService)),
                rows.Count - motor.Count,
                motor.Count(x => x.Status == nameof(VehicleStatus.Maintenance))),
            rows,
            drivers.Select(d =>
            {
                var on = vehicles.FirstOrDefault(x => x.CurrentDriverId == d.Id);
                return new VehicleAssignmentOption(d.Id, d.FullName, on?.Id, on?.Registration);
            }).ToList(),
            vehicles.Where(x => x.Type == VehicleType.Trailer).Select(t =>
            {
                var on = vehicles.FirstOrDefault(x => x.TrailerId == t.Id);
                return new VehicleAssignmentOption(t.Id, $"{t.Registration} · {Describe(t)}", on?.Id, on?.Registration);
            }).ToList());

        static string Tons(decimal value) => DisplayFormat.Number(value, value % 1 == 0 ? 0 : 1, "t");

        static string Meters(decimal value) => value.ToString("0.##", DisplayFormat.Culture);

        static string Describe(Vehicle v) => VehicleLabels.Describe(v.Registration, v.Make, v.Model, v.Name, v.Type);
    }

    public async Task<ServiceDue?> VehicleServiceDueAsync(Guid vehicleId, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("vehicles.manage", "dispatch.manage", "compliance.manage");
        return (await MaintenanceQueries.DueAsync(db, companyId, vehicleId, ct)).GetValueOrDefault(vehicleId);
    }

    public async Task<VehicleFuelOverview?> VehicleFuelAsync(Guid vehicleId, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("vehicles.manage", "dispatch.manage", "compliance.manage");
        var since = DateTimeOffset.UtcNow.AddDays(-30);
        var samples = await db.VehicleFuelSamples.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.VehicleId == vehicleId && x.At >= since)
            .OrderBy(x => x.At)
            .Select(x => new FuelPoint(x.At, x.FuelLiters, x.OdometerKm, x.SpeedKmh))
            .ToListAsync(ct);
        if (samples.Count == 0)
        {
            return null;
        }

        var weekStart = DateTimeOffset.UtcNow.AddDays(-7);
        return new VehicleFuelOverview(
            samples[^1].FuelLiters,
            samples[^1].At,
            FuelAnalysis.Analyze(samples.Where(x => x.At >= weekStart).ToList()),
            FuelAnalysis.Analyze(samples));
    }

    public async Task<VehicleDetails?> VehicleDetailsAsync(Guid vehicleId, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("vehicles.manage", "dispatch.manage", "compliance.manage");
        var vehicle = await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == vehicleId, ct);
        if (vehicle is null)
        {
            return null;
        }

        // The trip as it is now, the same rule as the Vozila board: Active or Paused, else the next Planned one.
        // (vehicles.current_trip_id is not kept up to date when a trip ends.)
        var trip = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.VehicleId == vehicle.Id &&
                        (x.Status == TripStatus.Active || x.Status == TripStatus.Paused || x.Status == TripStatus.Planned))
            .OrderBy(x => x.Status == TripStatus.Planned ? 1 : 0)
            .ThenByDescending(x => x.StartedAt ?? x.PlannedStartAt ?? x.CreatedAt)
            .FirstOrDefaultAsync(ct);
        var driverId = vehicle.CurrentDriverId ?? trip?.DriverId;
        var driver = driverId is Guid currentDriverId
            ? await db.Drivers.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == currentDriverId, ct)
            : null;
        var trailer = vehicle.TrailerId is Guid trailerId
            ? await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == trailerId, ct)
            : null;
        var documents = await db.ComplianceDocuments.AsNoTracking().Where(x => x.CompanyId == companyId && x.VehicleId == vehicle.Id).OrderBy(x => x.ExpiryDate).ToListAsync(ct);
        // Vehicle has no LastGpsAt column: the newest position the phone sent for it.
        var lastGpsAt = await db.VehiclePositionEvents.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.VehicleId == vehicle.Id)
            .MaxAsync(x => (DateTimeOffset?)x.Timestamp, ct);
        var logEntries = await db.VehicleLogEntries.AsNoTracking().Where(x => x.CompanyId == companyId && x.VehicleId == vehicle.Id).OrderByDescending(x => x.OccurredAt).Take(40).ToListAsync(ct);
        var trailerAssignments = await db.TrailerAssignments.AsNoTracking().Where(x => x.CompanyId == companyId && x.VehicleId == vehicle.Id).OrderByDescending(x => x.AssignedAt).Take(20).ToListAsync(ct);
        var historyTrips = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.VehicleId == vehicle.Id)
            .OrderByDescending(x => x.StartedAt ?? x.PlannedStartAt ?? x.CreatedAt)
            .Take(25)
            .ToListAsync(ct);
        var historyOrderIds = historyTrips.Select(x => x.TransportOrderId).Distinct().ToList();
        var historyOrders = historyOrderIds.Count == 0
            ? new Dictionary<Guid, TransportOrder>()
            : await db.TransportOrders.AsNoTracking().Where(x => x.CompanyId == companyId && historyOrderIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x, ct);
        var historyStops = historyOrderIds.Count == 0
            ? []
            : await db.TransportStops.AsNoTracking().Where(x => x.CompanyId == companyId && historyOrderIds.Contains(x.TransportOrderId)).OrderBy(x => x.Sequence).ToListAsync(ct);

        return new VehicleDetails(
            vehicle.Id,
            vehicle.Registration,
            vehicle.Name,
            vehicle.Make,
            vehicle.Model,
            vehicle.VIN,
            vehicle.Type.ToString(),
            vehicle.Status.ToString(),
            vehicle.FleetNumber,
            vehicle.EmissionClass,
            vehicle.RegistrationExpiry,
            vehicle.TechnicalInspectionExpiry,
            vehicle.TachographCalibrationExpiry,
            vehicle.TirExpiry,
            vehicle.FuelCard,
            vehicle.TrailerId,
            trailer?.Registration,
            vehicle.OdometerKm,
            vehicle.GrossWeightTons,
            vehicle.AxleLoadTons,
            vehicle.LengthMeters,
            vehicle.WidthMeters,
            vehicle.HeightMeters,
            vehicle.Axles,
            vehicle.MaxSpeedKmh,
            vehicle.Year,
            lastGpsAt,
            vehicle.Notes,
            driver is null ? null : new VehicleDriverSummary(driver.Id, driver.FullName, driver.Phone, driver.Email, driver.Status.ToString()),
            trip is null ? null : new VehicleTripSummary(trip.Id, trip.TripNumber, trip.Status.ToString(), trip.ExecutionState.ToString(), trip.RouteProgressPercent, trip.PlannedStartAt, trip.PlannedArrivalAt),
            documents.Select(x => new VehicleComplianceDocumentSummary(x.Id, x.DocumentType, x.Number, x.IssueDate, x.ExpiryDate, x.Issuer, x.Note, x.FileId)).ToList(),
            logEntries.Select(x => new VehicleLogSummary(x.Id, x.Kind.ToString(), x.Title, x.Description, x.OccurredAt, x.OdometerKm, x.Cost, x.Currency, x.Status.ToString(), x.Severity, x.Workshop, x.ResolvedAt, x.CreatedByName)).ToList(),
            trailerAssignments.Select(x => new VehicleTrailerAssignmentSummary(x.Id, x.TrailerId, x.AssignedAt)).ToList(),
            historyTrips.Select(x => TripService.MapHistoryTrip(x, historyOrders, historyStops)).ToList());
    }

    public async Task<Vehicle> CreateVehicleAsync(VehicleInput input, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("vehicles.manage", "dispatch.manage");

        var (registration, vin) = ValidateVehicle(input);
        var paymentCards = NormalizePaymentCards(input);
        if (await db.Vehicles.AnyAsync(x => x.CompanyId == companyId && x.Registration == registration, ct))
        {
            throw new ConflictException("Conflict", $"Vozilo sa registracijom '{registration}' već postoji.");
        }

        // Driver and trailer are assigned on /vehicles (AssignVehicleAsync), not here.
        var vehicle = new Vehicle
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Name = input.Name!.Trim(),
            Registration = registration,
            FleetNumber = Clean(input.FleetNumber),
            VIN = vin,
            Type = input.Type!.Value,
            Make = Clean(input.Make),
            Model = Clean(input.Model),
            Year = input.Year,
            RegistrationDate = input.RegistrationDate,
            RegistrationExpiry = input.RegistrationExpiry,
            RegistrationOffice = Clean(input.RegistrationOffice),
            RegistrationDocument = Clean(input.RegistrationDocument),
            Engine = Clean(input.Engine),
            EnginePowerKw = input.EnginePowerKw,
            EmissionClass = Clean(input.EmissionClass),
            Fuel = input.Fuel ?? FuelType.Diesel,
            GrossWeightTons = input.GrossWeightTons ?? 40,
            EmptyWeightTons = input.EmptyWeightTons,
            HeightMeters = input.HeightMeters ?? 4m,
            WidthMeters = input.WidthMeters ?? 2.55m,
            LengthMeters = input.LengthMeters ?? 16.5m,
            AxleLoadTons = input.AxleLoadTons ?? 10,
            Axles = input.Axles ?? 5,
            MaxSpeedKmh = input.MaxSpeedKmh ?? 90,
            Status = input.Status ?? VehicleStatus.Active,
            Department = Clean(input.Department),
            FuelCard = paymentCards.FirstOrDefault(),
            PaymentCards = paymentCards,
            Notes = Clean(input.Notes),
            TechnicalInspectionExpiry = input.TechnicalInspectionExpiry,
            TirExpiry = input.TirExpiry,
            EuroConfirmationExpiry = input.EuroConfirmationExpiry,
            TachographCalibrationExpiry = input.TachographCalibrationExpiry,
            OdometerKm = input.OdometerKm,
            ServiceIntervalKm = input.ServiceIntervalKm,
            ServiceIntervalMonths = input.ServiceIntervalMonths,
            Commercial = true,
            Hazmat = input.Hazmat,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Vehicles.Add(vehicle);

        audit.Add("Vehicle.Create", nameof(Vehicle), vehicle.Id, new { vehicle.Registration, vehicle.Name, vehicle.Type });
        await db.SaveChangesAsync(ct);
        return vehicle;
    }

    /// <summary>
    /// Changes the vehicle's data (the same form as a new vehicle). Driver and trailer stay
    /// as assigned on /vehicles; a vehicle is retired by its status, not deleted, so its
    /// trips and costs keep their vehicle.
    /// </summary>
    public async Task<Vehicle> UpdateVehicleAsync(Guid vehicleId, VehicleInput input, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("vehicles.manage", "dispatch.manage");
        if (IsDriverOnly)
        {
            throw new PermissionDeniedException("Vozač ne može menjati podatke vozila.");
        }

        var vehicle = await db.Vehicles.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == vehicleId, ct)
                      ?? throw new KeyNotFoundException("Vozilo nije pronađeno.");
        var (registration, vin) = ValidateVehicle(input);
        var paymentCards = NormalizePaymentCards(input);
        if (registration != vehicle.Registration &&
            await db.Vehicles.AnyAsync(x => x.CompanyId == companyId && x.Registration == registration && x.Id != vehicleId, ct))
        {
            throw new ConflictException("Conflict", $"Vozilo sa registracijom '{registration}' već postoji.");
        }

        if (input.Type == VehicleType.Trailer && vehicle.Type != VehicleType.Trailer && vehicle.CurrentDriverId is not null)
        {
            throw new ArgumentException("Vozilo ima vozača: prvo ga skinite na strani Vozila, pa promenite tip u prikolicu.");
        }

        var old = new { vehicle.Registration, vehicle.Name, vehicle.Type, vehicle.Status };
        vehicle.Name = input.Name!.Trim();
        vehicle.Registration = registration;
        vehicle.FleetNumber = Clean(input.FleetNumber);
        vehicle.VIN = vin;
        vehicle.Type = input.Type!.Value;
        vehicle.Make = Clean(input.Make);
        vehicle.Model = Clean(input.Model);
        vehicle.Year = input.Year;
        vehicle.RegistrationDate = input.RegistrationDate;
        vehicle.RegistrationExpiry = input.RegistrationExpiry;
        vehicle.RegistrationOffice = Clean(input.RegistrationOffice);
        vehicle.RegistrationDocument = Clean(input.RegistrationDocument);
        vehicle.Engine = Clean(input.Engine);
        vehicle.EnginePowerKw = input.EnginePowerKw;
        vehicle.EmissionClass = Clean(input.EmissionClass);
        vehicle.Fuel = input.Fuel ?? vehicle.Fuel;
        vehicle.GrossWeightTons = input.GrossWeightTons ?? vehicle.GrossWeightTons;
        vehicle.EmptyWeightTons = input.EmptyWeightTons;
        vehicle.HeightMeters = input.HeightMeters ?? vehicle.HeightMeters;
        vehicle.WidthMeters = input.WidthMeters ?? vehicle.WidthMeters;
        vehicle.LengthMeters = input.LengthMeters ?? vehicle.LengthMeters;
        vehicle.AxleLoadTons = input.AxleLoadTons ?? vehicle.AxleLoadTons;
        vehicle.Axles = input.Axles ?? vehicle.Axles;
        vehicle.MaxSpeedKmh = input.MaxSpeedKmh ?? vehicle.MaxSpeedKmh;
        vehicle.Status = input.Status ?? vehicle.Status;
        vehicle.Department = Clean(input.Department);
        vehicle.FuelCard = paymentCards.FirstOrDefault();
        vehicle.PaymentCards = paymentCards;
        vehicle.Notes = Clean(input.Notes);
        vehicle.TechnicalInspectionExpiry = input.TechnicalInspectionExpiry;
        vehicle.TirExpiry = input.TirExpiry;
        vehicle.EuroConfirmationExpiry = input.EuroConfirmationExpiry;
        vehicle.TachographCalibrationExpiry = input.TachographCalibrationExpiry;
        // The odometer only grows (telematics and fuel entries raise it too).
        if (input.OdometerKm is { } km && (vehicle.OdometerKm is null || km > vehicle.OdometerKm)) vehicle.OdometerKm = km;
        vehicle.Hazmat = input.Hazmat;
        vehicle.ServiceIntervalKm = input.ServiceIntervalKm;
        vehicle.ServiceIntervalMonths = input.ServiceIntervalMonths;

        audit.Add("Vehicle.Update", nameof(Vehicle), vehicle.Id, new { vehicle.Registration, vehicle.Name, vehicle.Type, vehicle.Status }, old);
        await db.SaveChangesAsync(ct);
        return vehicle;
    }

    /// <summary>
    /// The rules of the vehicle form (new and edit): required fields, VIN, and figures a truck
    /// can have, so a typo (40 m high, -5 t) does not reach routing and the restriction checks.
    /// </summary>
    private static (string Registration, string Vin) ValidateVehicle(VehicleInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) throw new ArgumentException("Naziv vozila je obavezan.");
        if (string.IsNullOrWhiteSpace(input.Registration)) throw new ArgumentException("Registarski broj je obavezan.");
        var registration = input.Registration.Trim().ToUpperInvariant();
        if (registration.Length > 20) throw new ArgumentException("Registarski broj može imati najviše 20 karaktera.");
        var vin = (input.Vin ?? "").Trim().ToUpperInvariant();
        if (vin.Length != 17) throw new ArgumentException("VIN mora sadržati tačno 17 karaktera.");
        if (vin.Any(c => c is 'I' or 'O' or 'Q' || !char.IsAsciiLetterOrDigit(c))) throw new ArgumentException("VIN sadrži samo slova i cifre, bez I, O i Q.");
        if (input.Type is null) throw new ArgumentException("Tip vozila je obavezan.");
        if (input.RegistrationExpiry is null) throw new ArgumentException("Datum isteka registracije je obavezan.");
        if (input.RegistrationDate is { } registered && registered > input.RegistrationExpiry) throw new ArgumentException("Datum registracije ne može biti posle isteka registracije.");
        if (input.Year is < 1950 or > 2100) throw new ArgumentException("Godina proizvodnje nije ispravna.");

        Range(input.GrossWeightTons, 0.5m, 80m, "Ukupna masa (t)");
        Range(input.EmptyWeightTons, 0.3m, 60m, "Masa praznog vozila (t)");
        Range(input.HeightMeters, 1m, 5m, "Visina (m)");
        Range(input.WidthMeters, 1m, 3.5m, "Širina (m)");
        Range(input.LengthMeters, 2m, 30m, "Dužina (m)");
        Range(input.AxleLoadTons, 0.5m, 20m, "Osovinsko opterećenje (t)");
        Range(input.MaxSpeedKmh, 10m, 160m, "Najveća brzina (km/h)");
        if (input.Axles is < 1 or > 12) throw new ArgumentException("Broj osovina mora biti između 1 i 12.");
        if (input.EnginePowerKw is < 1 or > 2000) throw new ArgumentException("Snaga motora mora biti između 1 i 2000 kW.");
        if (input.OdometerKm is < 0) throw new ArgumentException("Kilometraža ne može biti negativna.");
        if (input.ServiceIntervalKm is < 1000 or > 500_000) throw new ArgumentException("Servisni interval mora biti između 1.000 i 500.000 km.");
        if (input.ServiceIntervalMonths is < 1 or > 60) throw new ArgumentException("Servisni interval mora biti između 1 i 60 meseci.");
        if (input.EmptyWeightTons is { } empty && input.GrossWeightTons is { } gross && empty > gross)
            throw new ArgumentException("Masa praznog vozila ne može biti veća od ukupne mase.");

        return (registration, vin);

        static void Range(decimal? value, decimal min, decimal max, string label)
        {
            if (value is { } v && (v < min || v > max))
                throw new ArgumentException($"{label} mora biti između {min:0.##} i {max:0.##}.");
        }
    }
    // ---- Vehicle assignment: the only place where a driver and a trailer are paired with a vehicle ----

    /// <summary>
    /// Puts the driver and the trailer on the vehicle (null takes them off). A driver or trailer
    /// that was on another vehicle is moved; trips not yet finished follow the driver.
    /// </summary>
    public async Task<Vehicle> AssignVehicleAsync(Guid vehicleId, VehicleAssignmentInput input, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("vehicles.manage", "dispatch.manage");
        if (IsDriverOnly)
        {
            throw new PermissionDeniedException("Vozač ne može menjati dodelu vozila.");
        }

        var vehicle = await db.Vehicles.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == vehicleId, ct)
                      ?? throw new KeyNotFoundException("Vozilo nije pronađeno.");
        if (vehicle.Type == VehicleType.Trailer)
        {
            throw new ArgumentException("Prikolici se ne dodeljuje vozač: dodelite je kamionu.");
        }

        var driver = input.DriverId is Guid driverId
            ? await db.Drivers.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == driverId, ct) ?? throw new ArgumentException("Izabrani vozač ne postoji.")
            : null;
        var trailer = input.TrailerId is Guid trailerId
            ? await db.Vehicles.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == trailerId && x.Type == VehicleType.Trailer, ct) ?? throw new ArgumentException("Izabrana prikolica ne postoji.")
            : null;

        var old = new { vehicle.CurrentDriverId, vehicle.TrailerId };

        // Driver: off the vehicle he drove until now, and the vehicle's previous driver loses it.
        if (vehicle.CurrentDriverId != driver?.Id)
        {
            if (vehicle.CurrentDriverId is Guid previousDriverId)
            {
                var previousDriver = await db.Drivers.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == previousDriverId, ct);
                if (previousDriver is not null && previousDriver.CurrentVehicleId == vehicle.Id)
                {
                    previousDriver.CurrentVehicleId = null;
                }
            }

            if (driver is not null)
            {
                var otherVehicles = await db.Vehicles
                    .Where(x => x.CompanyId == companyId && x.Id != vehicle.Id && x.CurrentDriverId == driver.Id)
                    .ToListAsync(ct);
                foreach (var other in otherVehicles)
                {
                    other.CurrentDriverId = null;
                }

                driver.CurrentVehicleId = vehicle.Id;
            }

            vehicle.CurrentDriverId = driver?.Id;
        }

        // Trailer: one trailer hangs on one vehicle at a time.
        if (vehicle.TrailerId != trailer?.Id)
        {
            if (trailer is not null)
            {
                var towing = await db.Vehicles.Where(x => x.CompanyId == companyId && x.Id != vehicle.Id && x.TrailerId == trailer.Id).ToListAsync(ct);
                foreach (var other in towing)
                {
                    other.TrailerId = null;
                    db.TrailerAssignments.Add(new TrailerAssignment
                    {
                        Id = Guid.NewGuid(), CompanyId = companyId, VehicleId = other.Id, TrailerId = null,
                        AssignedAt = DateTimeOffset.UtcNow, AssignedByUserId = current.UserId,
                    });
                }
            }

            vehicle.TrailerId = trailer?.Id;
            db.TrailerAssignments.Add(new TrailerAssignment
            {
                Id = Guid.NewGuid(), CompanyId = companyId, VehicleId = vehicle.Id, TrailerId = trailer?.Id,
                AssignedAt = DateTimeOffset.UtcNow, AssignedByUserId = current.UserId,
            });
        }

        // Trips and orders not yet finished move with the driver to the vehicle he now drives.
        if (driver is not null)
        {
            var openTrips = await db.Trips
                .Where(x => x.CompanyId == companyId && x.DriverId == driver.Id && x.Status != TripStatus.Completed && x.Status != TripStatus.Cancelled)
                .ToListAsync(ct);
            var openOrderIds = openTrips.Select(x => x.TransportOrderId).ToList();
            var openOrders = await db.TransportOrders.Where(x => x.CompanyId == companyId && openOrderIds.Contains(x.Id)).ToListAsync(ct);
            foreach (var trip in openTrips)
            {
                trip.VehicleId = vehicle.Id;
            }

            foreach (var order in openOrders)
            {
                order.VehicleId = vehicle.Id;
                order.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }

        audit.Add("Vehicle.Assign", nameof(Vehicle), vehicle.Id, new { vehicle.Registration, vehicle.CurrentDriverId, vehicle.TrailerId }, old);
        await db.SaveChangesAsync(ct);
        return vehicle;
    }

    private static List<string> NormalizePaymentCards(VehicleInput input)
    {
        var cards = input.PaymentCards ?? (Clean(input.FuelCard) is { } legacy ? [legacy] : []);
        var normalized = cards.Select(Clean).Where(x => x is not null).Select(x => x!)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (normalized.Count > 20 || normalized.Any(x => x.Length > 100))
        {
            throw new ValidationException("Unesite najviše 20 naziva kartica, do 100 znakova po kartici.");
        }

        return normalized;
    }

    // ---- Drivers ("Novi vozač") ----
}
