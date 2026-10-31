using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services;

// IVehicleService: Vehicles of the company: list, details, new vehicle, driver and trailer assignment.
public sealed partial class BusinessService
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

    public async Task<VehicleDetails?> VehicleDetailsAsync(Guid vehicleId, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("vehicles.manage", "dispatch.manage", "compliance.manage");
        var vehicle = await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == vehicleId, ct);
        if (vehicle is null)
        {
            return null;
        }

        var driver = vehicle.CurrentDriverId is Guid currentDriverId
            ? await db.Drivers.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == currentDriverId, ct)
            : null;
        var trip = vehicle.CurrentTripId is Guid currentTripId
            ? await db.Trips.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == currentTripId, ct)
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
            historyTrips.Select(x => MapHistoryTrip(x, historyOrders, historyStops)).ToList());
    }

    public async Task<Vehicle> CreateVehicleAsync(VehicleInput input, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("vehicles.manage", "dispatch.manage");

        if (string.IsNullOrWhiteSpace(input.Name)) throw new ArgumentException("Naziv vozila je obavezan.");
        if (string.IsNullOrWhiteSpace(input.Registration)) throw new ArgumentException("Registarski broj je obavezan.");
        var vin = (input.Vin ?? "").Trim().ToUpperInvariant();
        if (vin.Length != 17) throw new ArgumentException("VIN mora sadržati tačno 17 karaktera.");
        if (input.Type is null) throw new ArgumentException("Tip vozila je obavezan.");
        if (input.RegistrationExpiry is null) throw new ArgumentException("Datum isteka registracije je obavezan.");
        if (input.Year is < 1950 or > 2100) throw new ArgumentException("Godina proizvodnje nije ispravna.");

        var registration = input.Registration.Trim().ToUpperInvariant();
        if (await db.Vehicles.AnyAsync(x => x.CompanyId == companyId && x.Registration == registration, ct))
        {
            throw new InvalidOperationException($"Vozilo sa registracijom '{registration}' već postoji.");
        }

        // Driver and trailer are assigned on /vehicles (AssignVehicleAsync), not here.
        var vehicle = new Vehicle
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Name = input.Name.Trim(),
            Registration = registration,
            FleetNumber = Clean(input.FleetNumber),
            VIN = vin,
            Type = input.Type.Value,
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
            FuelCard = Clean(input.FuelCard),
            Notes = Clean(input.Notes),
            TechnicalInspectionExpiry = input.TechnicalInspectionExpiry,
            TirExpiry = input.TirExpiry,
            EuroConfirmationExpiry = input.EuroConfirmationExpiry,
            TachographCalibrationExpiry = input.TachographCalibrationExpiry,
            OdometerKm = input.OdometerKm,
            Commercial = true,
            Hazmat = input.Hazmat,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Vehicles.Add(vehicle);

        audit.Add("Vehicle.Create", nameof(Vehicle), vehicle.Id, new { vehicle.Registration, vehicle.Name, vehicle.Type });
        await db.SaveChangesAsync(ct);
        return vehicle;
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
            throw new InvalidOperationException("Vozač ne može menjati dodelu vozila.");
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

    // ---- Drivers ("Novi vozač") ----
}
