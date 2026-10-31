using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services;

// IDriverService: Driver profiles: list, details, accounts without a profile, new driver.
public sealed partial class BusinessService
{
    public Task<List<Driver>> DriversAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("drivers.manage", "dispatch.manage", "trips.manage", "compliance.manage");

        return db.Drivers
            .Where(x => x.CompanyId == companyId)
            .OrderBy(x => x.FullName)
            .ToListAsync(ct);
    }

    public async Task<DriverDetails?> DriverDetailsAsync(Guid driverId, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("drivers.manage", "dispatch.manage");
        var driver = await db.Drivers.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == driverId, ct);
        if (driver is null)
        {
            return null;
        }

        var vehicle = driver.CurrentVehicleId is Guid currentVehicleId
            ? await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == currentVehicleId, ct)
            : null;
        var trips = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.DriverId == driver.Id)
            .OrderByDescending(x => x.StartedAt ?? x.PlannedStartAt ?? x.CreatedAt)
            .Take(25)
            .ToListAsync(ct);
        var orderIds = trips.Select(x => x.TransportOrderId).Distinct().ToList();
        var orders = orderIds.Count == 0
            ? new Dictionary<Guid, TransportOrder>()
            : await db.TransportOrders.AsNoTracking().Where(x => x.CompanyId == companyId && orderIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x, ct);
        var stops = orderIds.Count == 0
            ? []
            : await db.TransportStops.AsNoTracking().Where(x => x.CompanyId == companyId && orderIds.Contains(x.TransportOrderId)).OrderBy(x => x.Sequence).ToListAsync(ct);
        var tripIds = trips.Select(x => x.Id).ToList();
        var costs = tripIds.Count == 0
            ? []
            : await db.TransportCosts.AsNoTracking().Where(x => x.CompanyId == companyId && x.TripId != null && tripIds.Contains(x.TripId.Value)).OrderByDescending(x => x.IncurredAt ?? x.CreatedAt).ToListAsync(ct);

        return new DriverDetails(
            driver.Id,
            driver.FullName,
            driver.EmployeeNumber,
            driver.Phone,
            driver.Email,
            driver.Status.ToString(),
            driver.LicenseNumber,
            driver.LicenseCategories,
            driver.LicenseExpiry,
            driver.Code95Expiry,
            driver.AdrExpiry,
            driver.TachographCardNumber,
            driver.TachographCardExpiry,
            driver.MedicalExpiry,
            driver.HireDate,
            driver.Address,
            driver.Notes,
            driver.CurrentCountryCode,
            driver.LastGpsAt,
            vehicle is null ? null : new DriverVehicleSummary(vehicle.Id, vehicle.Registration, vehicle.Name, vehicle.Make, vehicle.Model, vehicle.Status.ToString(), vehicle.FleetNumber, vehicle.FuelCard, vehicle.OdometerKm),
            trips.Select(trip => new DriverTripSummary(
                trip.Id,
                trip.TripNumber,
                trip.Status.ToString(),
                trip.ExecutionState.ToString(),
                orders.TryGetValue(trip.TransportOrderId, out var order) ? order.OrderNumber : null,
                orders.TryGetValue(trip.TransportOrderId, out order) ? order.CustomerName : null,
                string.Join(" → ", stops.Where(x => x.TransportOrderId == trip.TransportOrderId).Select(x => x.City ?? x.Name)),
                trip.PlannedStartAt,
                trip.PlannedArrivalAt,
                trip.StartedAt,
                trip.CompletedAt,
                trip.RouteProgressPercent,
                trip.BudgetAmount,
                trip.Currency,
                costs.Where(x => x.TripId == trip.Id && x.Status != TransportCostStatus.Rejected && x.Category is not (TransportCostCategory.Allowance or TransportCostCategory.Payment)).Sum(x => x.Amount),
                costs.Where(x => x.TripId == trip.Id && x.Status == TransportCostStatus.Pending).Sum(x => x.Amount),
                costs.Where(x => x.TripId == trip.Id).Select(MapCost).ToList())).ToList());
    }

    /// <summary>Accounts of the company with the Driver role that have no driver profile yet.</summary>
    public async Task<List<DriverAccountOption>> DriverAccountsWithoutProfileAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("drivers.manage", "dispatch.manage");

        var driverRoleIds = db.Roles.Where(x => x.NormalizedName == "DRIVER").Select(x => x.Id);
        var driverUserIds = db.UserRoles.Where(x => driverRoleIds.Contains(x.RoleId)).Select(x => x.UserId);
        var linkedUserIds = db.Drivers.Where(x => x.UserId != null).Select(x => x.UserId!.Value);

        return await db.Users.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.IsActive && driverUserIds.Contains(x.Id) && !linkedUserIds.Contains(x.Id))
            .OrderBy(x => x.DisplayName)
            .Select(x => new DriverAccountOption(x.Id, x.DisplayName, x.Email, x.PhoneNumber))
            .ToListAsync(ct);
    }

    public async Task<Driver> CreateDriverAsync(DriverInput input, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("drivers.manage", "dispatch.manage");

        // The phone and the driver portal find the driver by his account: the chosen account,
        // or the one with the same e-mail. A linked profile takes name and e-mail from the
        // account, so an account cannot be given someone else's name.
        ApplicationUser? user = null;
        if (input.UserId is Guid accountId)
        {
            user = await db.Users.SingleOrDefaultAsync(x => x.Id == accountId && (x.CompanyId == companyId || x.CompanyId == null), ct)
                   ?? throw new ArgumentException("Izabrani nalog ne postoji.");
            if (await db.Drivers.AnyAsync(x => x.UserId == user.Id, ct))
            {
                throw new InvalidOperationException($"Nalog {user.Email} već ima profil vozača.");
            }
        }
        else if (Clean(input.Email) is { } typedEmail)
        {
            var normalized = typedEmail.ToUpperInvariant();
            user = await db.Users.SingleOrDefaultAsync(x => x.NormalizedEmail == normalized && (x.CompanyId == companyId || x.CompanyId == null), ct);
            if (user is not null && await db.Drivers.AnyAsync(x => x.UserId == user.Id, ct))
            {
                throw new InvalidOperationException($"Nalog {user.Email} već ima profil vozača.");
            }
        }

        var fullName = user?.DisplayName ?? input.FullName?.Trim();
        var email = (user?.Email ?? Clean(input.Email))?.ToLowerInvariant();
        var phone = Clean(input.Phone) ?? Clean(user?.PhoneNumber);

        if (string.IsNullOrWhiteSpace(fullName)) throw new ArgumentException("Ime i prezime vozača je obavezno.");
        if (phone is null) throw new ArgumentException("Telefon vozača je obavezan.");
        if (string.IsNullOrWhiteSpace(input.LicenseNumber)) throw new ArgumentException("Broj vozačke dozvole je obavezan.");
        if (input.LicenseExpiry is null) throw new ArgumentException("Datum isteka vozačke dozvole je obavezan.");

        var employeeNumber = Clean(input.EmployeeNumber);
        if (employeeNumber is not null && await db.Drivers.AnyAsync(x => x.CompanyId == companyId && x.EmployeeNumber == employeeNumber, ct))
        {
            throw new InvalidOperationException($"Vozač sa brojem '{employeeNumber}' već postoji.");
        }

        if (user is not null)
        {
            user.CompanyId ??= companyId;
        }

        // The vehicle is assigned on /vehicles (AssignVehicleAsync), not here.
        var driver = new Driver
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            UserId = user?.Id,
            FullName = fullName,
            EmployeeNumber = employeeNumber,
            Phone = phone,
            Email = email,
            Address = Clean(input.Address),
            LicenseNumber = input.LicenseNumber.Trim().ToUpperInvariant(),
            LicenseCategories = Clean(input.LicenseCategories)?.ToUpperInvariant(),
            LicenseExpiry = input.LicenseExpiry,
            Code95Expiry = input.Code95Expiry,
            AdrExpiry = input.AdrExpiry,
            TachographCardNumber = Clean(input.TachographCardNumber)?.ToUpperInvariant(),
            TachographCardExpiry = input.TachographCardExpiry,
            MedicalExpiry = input.MedicalExpiry,
            HireDate = input.HireDate,
            Status = input.Status ?? DriverStatus.Active,
            Notes = Clean(input.Notes),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.Drivers.Add(driver);

        audit.Add("Driver.Create", nameof(Driver), driver.Id, new { driver.FullName, driver.EmployeeNumber, LinkedAccount = user is not null });
        await db.SaveChangesAsync(ct);
        return driver;
    }
}
