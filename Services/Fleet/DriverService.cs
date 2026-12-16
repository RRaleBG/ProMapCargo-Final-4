using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Fleet;

// IDriverService: Driver profiles: list, details, accounts without a profile, new driver.
public sealed class DriverService(ProMapCargoDbContext context, ICurrentUserContext currentUser, AuditWriter auditWriter)
    : CompanyScopedService(context, currentUser, auditWriter), IDriverService
{
    public async Task<List<Driver>> DriversAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("drivers.manage", "dispatch.manage", "trips.manage", "compliance.manage");

        var drivers = await db.Drivers.AsNoTracking()
            .Where(x => x.CompanyId == companyId)
            .OrderBy(x => x.FullName)
            .ToListAsync(ct);
        await ApplyLiveStateAsync(companyId, drivers, ct);
        return drivers;
    }

    public async Task<DriverBoard> DriverBoardAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        var drivers = await DriversAsync(ct);
        var vehicleIds = drivers.Where(x => x.CurrentVehicleId != null).Select(x => x.CurrentVehicleId!.Value).Distinct().ToList();
        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == companyId && vehicleIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);
        var tripIds = drivers.Where(x => x.CurrentTripId != null).Select(x => x.CurrentTripId!.Value).ToList();
        var trips = await db.Trips.AsNoTracking().Where(x => x.CompanyId == companyId && tripIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);
        var orderIds = trips.Values.Select(x => x.TransportOrderId).ToList();
        var stops = await db.TransportStops.AsNoTracking().Where(x => x.CompanyId == companyId && orderIds.Contains(x.TransportOrderId))
            .OrderBy(x => x.Sequence).ToListAsync(ct);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var now = DateTimeOffset.UtcNow;

        var rows = drivers.Select(d =>
        {
            var vehicle = d.CurrentVehicleId is Guid v ? vehicles.GetValueOrDefault(v) : null;
            var trip = d.CurrentTripId is Guid t ? trips.GetValueOrDefault(t) : null;
            var own = trip is null ? [] : stops.Where(s => s.TransportOrderId == trip.TransportOrderId).ToList();
            var minutes = d.LastGpsAt is { } at ? (now - at).TotalMinutes : (double?)null;
            var (phoneState, phoneLabel) = minutes switch
            {
                null => ("offline", "Telefon se nije javio"),
                <= 2 => ("online", "Telefon online"),
                <= 15 => ("stale", $"Telefon pre {minutes:0} min"),
                _ => ("offline", "Telefon bez signala"),
            };
            var (statusLabel, statusCss) = d.Status switch
            {
                DriverStatus.Active => ("Aktivan", "active"),
                DriverStatus.OnLeave => ("Na odmoru", "leave"),
                DriverStatus.Suspended => ("Suspendovan", "suspended"),
                _ => ("Neaktivan", "inactive"),
            };

            return new DriverRow(
                d.Id,
                d.FullName,
                Initials(d.FullName),
                d.EmployeeNumber,
                d.Phone,
                d.Email,
                d.Address,
                d.Notes,
                d.HireDate,
                d.UserId is not null,
                d.Status.ToString(),
                statusLabel,
                statusCss,
                d.LicenseNumber,
                d.LicenseCategories,
                vehicle?.Id,
                vehicle?.Registration,
                vehicle is null ? null : string.Join(" ", new[] { vehicle.Make, vehicle.Model }.Where(x => !string.IsNullOrWhiteSpace(x))),
                trip?.Id,
                trip?.TripNumber,
                trip is null ? null : TripLabels.State(trip.ExecutionState.ToString()),
                own.Count == 0 ? null : $"{own[0].City ?? own[0].Name} → {own[^1].City ?? own[^1].Name}",
                phoneState,
                phoneLabel,
                d.LastGpsAt,
                d.CurrentCountryCode,
                [
                    DriverDocument.Of("Vozačka dozvola", d.LicenseNumber, d.LicenseExpiry, true, today),
                    DriverDocument.Of("Kod 95", null, d.Code95Expiry, true, today),
                    DriverDocument.Of("Tahograf kartica", d.TachographCardNumber, d.TachographCardExpiry, true, today),
                    DriverDocument.Of("Lekarski pregled", null, d.MedicalExpiry, true, today),
                    DriverDocument.Of("ADR", null, d.AdrExpiry, false, today),
                ]);
        }).ToList();

        return new DriverBoard(
            new DriverBoardKpi(
                rows.Count,
                rows.Count(x => x.Status == nameof(DriverStatus.Active)),
                rows.Count(x => x.TripId is not null),
                rows.Count(x => x.PhoneState == "online"),
                rows.Count(x => x.Status is nameof(DriverStatus.OnLeave) or nameof(DriverStatus.Suspended)),
                rows.Count(x => x.DocumentsState is "expired" or "soon")),
            rows);
    }

    private static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "?",
            1 => parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant(),
            _ => $"{parts[0][0]}{parts[^1][0]}".ToUpperInvariant(),
        };
    }

    /// <summary>
    /// Trip, vehicle and last GPS of each driver as they are now: the open trip of the driver
    /// (Active, Paused, else the next Planned one), its vehicle when none is assigned, and the
    /// newest position sent for him. The stored columns are only a fallback, nothing kept
    /// them in step (a driver on a trip showed "Nema aktivne ture" and GPS offline).
    /// </summary>
    private async Task ApplyLiveStateAsync(Guid companyId, IReadOnlyList<Driver> drivers, CancellationToken ct)
    {
        if (drivers.Count == 0) return;
        var ids = drivers.Select(x => x.Id).ToList();

        var openTrips = await db.Trips.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.DriverId != null && ids.Contains(x.DriverId.Value) &&
                        (x.Status == TripStatus.Active || x.Status == TripStatus.Paused || x.Status == TripStatus.Planned))
            .Select(x => new { DriverId = x.DriverId!.Value, x.Id, x.VehicleId, x.Status, x.LastGpsAt, At = x.StartedAt ?? x.PlannedStartAt ?? x.CreatedAt })
            .ToListAsync(ct);

        var since = DateTimeOffset.UtcNow.AddDays(-30);
        var lastFixes = await db.VehiclePositionEvents.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.DriverId != null && ids.Contains(x.DriverId.Value) && x.Timestamp > since)
            .GroupBy(x => x.DriverId!.Value)
            .Select(g => new { DriverId = g.Key, At = g.Max(x => x.Timestamp) })
            .ToDictionaryAsync(x => x.DriverId, x => x.At, ct);

        foreach (var driver in drivers)
        {
            var trip = openTrips.Where(x => x.DriverId == driver.Id)
                .OrderBy(x => x.Status == TripStatus.Planned ? 1 : 0)
                .ThenByDescending(x => x.At)
                .FirstOrDefault();
            if (trip is not null)
            {
                driver.CurrentTripId = trip.Id;
                driver.CurrentVehicleId ??= trip.VehicleId;
            }
            else
            {
                driver.CurrentTripId = null;
            }

            var fix = lastFixes.TryGetValue(driver.Id, out var at) ? at : (DateTimeOffset?)null;
            if (trip?.LastGpsAt is { } tripFix && (fix is null || tripFix > fix)) fix = tripFix;
            if (fix is { } newest && (driver.LastGpsAt is null || newest > driver.LastGpsAt)) driver.LastGpsAt = newest;
        }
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

        await ApplyLiveStateAsync(companyId, [driver], ct);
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
                costs.Where(x => x.TripId == trip.Id).Select(TripService.MapCost).ToList())).ToList());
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

    public async Task<List<DispatcherAccountOption>> DispatchersAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("drivers.manage", "dispatch.manage");
        var dispatcherRoleIds = db.Roles.Where(x => x.NormalizedName == "DISPATCHER").Select(x => x.Id);
        var dispatcherUserIds = db.UserRoles.Where(x => dispatcherRoleIds.Contains(x.RoleId)).Select(x => x.UserId);

        return await db.Users.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.IsActive && dispatcherUserIds.Contains(x.Id))
            .OrderBy(x => x.DisplayName)
            .Select(x => new DispatcherAccountOption(x.Id, x.DisplayName))
            .ToListAsync(ct);
    }

    public async Task<Driver> CreateDriverAsync(DriverInput input, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("drivers.manage", "dispatch.manage");
        var dispatcherUserId = await ValidateDispatcherAsync(companyId, input.DispatcherUserId, ct);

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
                throw new ConflictException("Conflict", $"Nalog {user.Email} već ima profil vozača.");
            }
        }
        else if (Clean(input.Email) is { } typedEmail)
        {
            var normalized = typedEmail.ToUpperInvariant();
            user = await db.Users.SingleOrDefaultAsync(x => x.NormalizedEmail == normalized && (x.CompanyId == companyId || x.CompanyId == null), ct);
            if (user is not null && await db.Drivers.AnyAsync(x => x.UserId == user.Id, ct))
            {
                throw new ConflictException("Conflict", $"Nalog {user.Email} već ima profil vozača.");
            }
        }

        var fullName = user?.DisplayName ?? input.FullName?.Trim();
        var email = (user?.Email ?? Clean(input.Email))?.ToLowerInvariant();
        var phone = Clean(input.Phone) ?? Clean(user?.PhoneNumber);

        ValidateDriver(fullName, email, phone, input);

        var employeeNumber = Clean(input.EmployeeNumber);
        if (employeeNumber is not null && await db.Drivers.AnyAsync(x => x.CompanyId == companyId && x.EmployeeNumber == employeeNumber, ct))
        {
            throw new ConflictException("Conflict", $"Vozač sa brojem '{employeeNumber}' već postoji.");
        }

        // The same driver must not get a second profile (DriverDuplicates): an existing one gets
        // its account on "Izmena vozača" instead.
        var companyDrivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == companyId).ToListAsync(ct);
        if (DriverDuplicates.Find(companyDrivers, fullName, phone, input.LicenseNumber, email) is { } existing)
        {
            throw new ConflictException("Conflict", existing.UserId is null && user is not null
                ? $"Vozač „{existing.FullName}“ ({existing.EmployeeNumber ?? "bez broja"}) već postoji bez naloga. Otvorite njegovu izmenu i tamo izaberite nalog."
                : $"Vozač „{existing.FullName}“ ({existing.EmployeeNumber ?? "bez broja"}) već postoji (isto ime, telefon, e-mail ili broj dozvole). Otvorite njegov profil umesto novog.");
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
            DispatcherUserId = dispatcherUserId,
            FullName = fullName!,
            EmployeeNumber = employeeNumber,
            Phone = phone,
            Email = email,
            Address = Clean(input.Address),
            LicenseNumber = input.LicenseNumber!.Trim().ToUpperInvariant(),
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

    /// <summary>
    /// Changes the driver's record (the same form as a new driver). A profile linked to an
    /// account keeps the account's name and e-mail (changed on the account); the vehicle is
    /// assigned on /vehicles. A driver leaves by status, so his trips keep him.
    /// </summary>
    public async Task<Driver> UpdateDriverAsync(Guid driverId, DriverInput input, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("drivers.manage", "dispatch.manage");
        if (IsDriverOnly)
        {
            throw new PermissionDeniedException("Vozač ne može menjati profil vozača.");
        }

        var driver = await db.Drivers.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == driverId, ct)
                     ?? throw new KeyNotFoundException("Vozač nije pronađen.");
        var dispatcherUserId = await ValidateDispatcherAsync(companyId, input.DispatcherUserId, ct);

        // A profile without an account gets one here (before 2026-12-06 only "Novi vozač" could
        // take an account, which made a second profile of the same driver).
        if (driver.UserId is null && input.UserId is Guid accountId)
        {
            var account = await db.Users.SingleOrDefaultAsync(x => x.Id == accountId && (x.CompanyId == companyId || x.CompanyId == null), ct)
                          ?? throw new ArgumentException("Izabrani nalog ne postoji.");
            if (await db.Drivers.AnyAsync(x => x.UserId == account.Id && x.Id != driver.Id, ct))
            {
                throw new ConflictException("Conflict", $"Nalog {account.Email} već ima profil vozača.");
            }

            account.CompanyId ??= companyId;
            driver.UserId = account.Id;
            audit.Add("Driver.LinkAccount", nameof(Driver), driver.Id, new { driver.FullName, account.Email });
        }

        var linked = driver.UserId is Guid userId ? await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == userId, ct) : null;

        var fullName = linked?.DisplayName ?? input.FullName?.Trim();
        var email = (linked?.Email ?? Clean(input.Email))?.ToLowerInvariant();
        var phone = Clean(input.Phone);
        ValidateDriver(fullName, email, phone, input);

        var others = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == companyId && x.Id != driver.Id).ToListAsync(ct);
        if (DriverDuplicates.Find(others, null, phone, input.LicenseNumber, email, driver.Id) is { } same)
        {
            throw new ConflictException("Conflict", $"Isti telefon, e-mail ili broj dozvole ima vozač „{same.FullName}“ ({same.EmployeeNumber ?? "bez broja"}).");
        }

        var employeeNumber = Clean(input.EmployeeNumber);
        if (employeeNumber is not null && employeeNumber != driver.EmployeeNumber &&
            await db.Drivers.AnyAsync(x => x.CompanyId == companyId && x.EmployeeNumber == employeeNumber && x.Id != driverId, ct))
        {
            throw new ConflictException("Conflict", $"Vozač sa brojem '{employeeNumber}' već postoji.");
        }

        var old = new { driver.FullName, driver.EmployeeNumber, driver.Status };
        driver.FullName = fullName!;
        driver.EmployeeNumber = employeeNumber;
        driver.Phone = phone!;
        driver.Email = email;
        driver.DispatcherUserId = dispatcherUserId;
        driver.Address = Clean(input.Address);
        driver.LicenseNumber = input.LicenseNumber!.Trim().ToUpperInvariant();
        driver.LicenseCategories = Clean(input.LicenseCategories)?.ToUpperInvariant();
        driver.LicenseExpiry = input.LicenseExpiry;
        driver.Code95Expiry = input.Code95Expiry;
        driver.AdrExpiry = input.AdrExpiry;
        driver.TachographCardNumber = Clean(input.TachographCardNumber)?.ToUpperInvariant();
        driver.TachographCardExpiry = input.TachographCardExpiry;
        driver.MedicalExpiry = input.MedicalExpiry;
        driver.HireDate = input.HireDate;
        driver.Status = input.Status ?? driver.Status;
        driver.Notes = Clean(input.Notes);

        audit.Add("Driver.Update", nameof(Driver), driver.Id, new { driver.FullName, driver.EmployeeNumber, driver.Status, driver.DispatcherUserId }, old);
        await db.SaveChangesAsync(ct);
        return driver;
    }

    private async Task<Guid?> ValidateDispatcherAsync(Guid companyId, Guid? dispatcherUserId, CancellationToken ct)
    {
        if (dispatcherUserId is not Guid id) return null;
        var dispatcherRoleIds = db.Roles.Where(x => x.NormalizedName == "DISPATCHER").Select(x => x.Id);
        var isDispatcher = await db.Users.AnyAsync(x => x.Id == id && x.CompanyId == companyId && x.IsActive &&
            db.UserRoles.Any(ur => ur.UserId == x.Id && dispatcherRoleIds.Contains(ur.RoleId)), ct);
        if (!isDispatcher) throw new ArgumentException("Izabrani dispečer nije aktivan korisnik vaše kompanije sa ulogom Dispečer.");
        return id;
    }

    /// <summary>The rules of the driver form (new and edit).</summary>
    private static void ValidateDriver(string? fullName, string? email, string? phone, DriverInput input)
    {
        if (string.IsNullOrWhiteSpace(fullName)) throw new ArgumentException("Ime i prezime vozača je obavezno.");
        if (phone is null) throw new ArgumentException("Telefon vozača je obavezan.");
        // Digits with an optional leading + and the usual separators (+381 64 123 4567).
        if (!System.Text.RegularExpressions.Regex.IsMatch(phone, @"^\+?[0-9][0-9 ()/.-]{5,24}$"))
            throw new ArgumentException("Telefon nije ispravan (npr. +381 64 123 4567).");
        if (email is not null && !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email))
            throw new ArgumentException("E-pošta nije ispravna.");
        if (string.IsNullOrWhiteSpace(input.LicenseNumber)) throw new ArgumentException("Broj vozačke dozvole je obavezan.");
        if (input.LicenseExpiry is null) throw new ArgumentException("Datum isteka vozačke dozvole je obavezan.");
        if (input.HireDate is { } hired && hired > DateOnly.FromDateTime(DateTime.Today.AddYears(1)))
            throw new ArgumentException("Datum zaposlenja nije ispravan.");
    }
}
