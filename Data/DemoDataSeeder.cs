using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Models;
using System.Text.Json;

namespace ProMapCargo.Api.Data;

/// <summary>
/// Demo company with everything the web pages show and the forms enter: roles and
/// permissions, vehicles and trailers, drivers, orders with stops, trips with budgets,
/// costs, compliance documents and the maintenance log, moderation requests, alerts and
/// border waits. Each part is written once (when its table is empty for the company);
/// rows the seed wrote earlier only get their empty columns filled. Nothing else is
/// changed or deleted, and nothing from the import or the road data is touched (no
/// routing graph, road restrictions, trip routes or GPS tracks).
/// </summary>
public static class DemoDataSeeder
{
    public static readonly Guid CompanyId = Guid.Parse("5e3d0c1a-0000-4000-8000-000000000001");

    // Roles the code checks besides Administrator, with the permissions they get.
    private static readonly Dictionary<string, string[]> Roles = new()
    {
        ["Dispatcher"] = ["dispatch.manage", "trips.manage", "drivers.manage", "vehicles.manage", "orders.manage", "navigation.live", "alerts.manage", "finance.manage", "mail.use"],
        ["Moderator"] = ["users.read", "alerts.manage", "compliance.manage", "audit.read", "mail.use"],
        ["Accountant"] = ["finance.manage", "mail.use"],
        // A driver sees only his own trip, costs and messages (no company-wide permissions).
        ["Driver"] = ["navigation.live", "mail.use"],
    };

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    public static async Task SeedAsync(IServiceProvider services, string[] companyUserEmails, string driverUserEmail, CancellationToken ct = default)
    {
        var db = services.GetRequiredService<ProMapCargoDbContext>();
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = services.GetRequiredService<RoleManager<ApplicationRole>>();
        var c = CompanyId;

        // ---- Company ----
        var company = await db.Companies.SingleOrDefaultAsync(x => x.Id == c, ct);
        if (company is null)
        {
            db.Companies.Add(new Company
            {
                Id = c,
                Name = "ProMap Cargo",
                LegalName = "ProMap Cargo d.o.o. Beograd",
                TaxNumber = "112233445",
                CountryCode = "RS",
                Address = "Bulevar Mihajla Pupina 10",
                City = "Beograd",
                PostalCode = "11070",
                DispatchPhone = "+381 11 123 4567",
                IsActive = true,
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }
        else
        {
            company.DispatchPhone ??= "+381 11 123 4567";
        }

        await db.SaveChangesAsync(ct);

        // ---- Roles and permissions ----
        foreach (var (roleName, permissions) in Roles)
        {
            var role = await roleManager.FindByNameAsync(roleName);
            if (role is null)
            {
                role = new ApplicationRole { Name = roleName };
                var result = await roleManager.CreateAsync(role);
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException($"Failed to seed role '{roleName}': {string.Join("; ", result.Errors.Select(x => x.Description))}");
                }
            }

            var assigned = await db.RolePermissions.Where(x => x.RoleId == role.Id).Select(x => x.Permission).ToListAsync(ct);
            db.RolePermissions.AddRange(permissions.Except(assigned).Select(p => new RolePermission { RoleId = role.Id, Permission = p }));
        }

        await db.SaveChangesAsync(ct);

        // ---- Accounts: without a company the business pages are empty (company_id claim) ----
        foreach (var email in companyUserEmails.Append(driverUserEmail))
        {
            if (await userManager.FindByEmailAsync(email) is { CompanyId: null } user)
            {
                user.CompanyId = c;
                await userManager.UpdateAsync(user);
            }
        }

        var driverUser = await userManager.FindByEmailAsync(driverUserEmail);
        if (driverUser is not null && !await userManager.IsInRoleAsync(driverUser, "Driver"))
        {
            await userManager.AddToRoleAsync(driverUser, "Driver");
        }

        var adminId = await db.Users.Where(x => x.CompanyId == c && x.Email == companyUserEmails[0]).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        var now = DateTimeOffset.UtcNow;

        var vehicles = await SeedVehiclesAsync(db, c, adminId, now, ct);
        var drivers = await SeedDriversAsync(db, c, vehicles, driverUser?.Id, now, ct);
        var orders = await SeedOrdersAsync(db, c, drivers, vehicles, now, ct);
        var trips = await SeedTripsAsync(db, c, orders, now, ct);
        await SeedCostsAsync(db, c, orders, trips, vehicles, adminId, now, ct);
        await SeedComplianceAsync(db, c, vehicles, adminId, now, ct);
        await SeedOperationsAsync(db, c, trips, vehicles, drivers, adminId, now, ct);
    }

    // ---- Vehicles and trailers ("Novo vozilo") ----

    private sealed record VehicleSeed(string Registration, string Name, string Fleet, string Vin, string Make, string Model, int Year, VehicleType Type,
        VehicleStatus Status, decimal Gross, decimal Empty, decimal AxleLoad, decimal Length, decimal Height, int Axles, bool Hazmat,
        string Engine, int Kw, string Euro, string? Card, int Odometer, int RegistrationDays, int InspectionDays, int? TirDays, int TachoDays);

    private static readonly VehicleSeed[] VehicleSeeds =
    [
        new("BG-1234-AB", "Actros 01 - međunarodni", "T-01", "WDB9634031L123456", "Mercedes-Benz", "Actros 1845", 2021, VehicleType.Tractor, VehicleStatus.Active, 40, 7.8m, 11.5m, 16.5m, 4m, 5, false, "OM 471 12,8 l", 330, "euro6", "UTA •••• 4821", 684220, 160, 95, 210, 220),
        new("KG-567-CD", "Scania R450 - ADR", "T-02", "YS2R4X20005123457", "Scania", "R 450", 2020, VehicleType.Tractor, VehicleStatus.Active, 40, 7.5m, 11.5m, 16.5m, 4m, 5, true, "DC13 12,7 l", 331, "euro6", "DKV •••• 1937", 512800, 24, 140, 18, 300),
        new("NS-890-EF", "DAF XF - regionalni", "T-03", "XLRTE47MS0E123458", "DAF", "XF 480", 2019, VehicleType.Truck, VehicleStatus.Active, 26, 9.2m, 10m, 12m, 3.9m, 3, false, "MX-13 12,9 l", 355, "euro6", "UTA •••• 5532", 701450, 230, -12, null, 190),
        new("NI-321-GH", "MAN TGX - rezerva", "T-04", "WMA06XZZ0LM123459", "MAN", "TGX 18.470", 2018, VehicleType.Tractor, VehicleStatus.Maintenance, 40, 7.6m, 11.5m, 16.5m, 4m, 5, false, "D2676 12,4 l", 346, "euro6", null, 803300, 75, 60, 120, 45),
        new("BG-555-VN", "Crafter - kurirski", "V-01", "WV1ZZZ7HZLH123460", "Volkswagen", "Crafter", 2022, VehicleType.Van, VehicleStatus.Active, 3.5m, 2.1m, 2m, 6.8m, 2.6m, 2, false, "2.0 TDI", 130, "euro6", "Company VISA •••• 9234", 98200, 300, 200, null, 330),
        new("BG-TR-001", "Schmitz Cargobull S.CS", "P-01", "WSM00000003123461", "Schmitz Cargobull", "S.CS", 2020, VehicleType.Trailer, VehicleStatus.Active, 39, 6.9m, 9m, 13.6m, 4m, 3, false, "", 0, "", null, 0, 87, 130, null, 0),
        new("BG-TR-002", "Krone Profi Liner", "P-02", "WKESD000000123462", "Krone", "Profi Liner", 2019, VehicleType.Trailer, VehicleStatus.Active, 39, 6.7m, 9m, 13.6m, 4m, 3, false, "", 0, "", null, 0, 18, 70, null, 0),
        new("BG-TR-003", "Kögel Cargo", "P-03", "WK0S0002400123463", "Kögel", "Cargo", 2021, VehicleType.Trailer, VehicleStatus.Active, 39, 6.5m, 9m, 13.6m, 4m, 3, false, "", 0, "", null, 0, 260, 160, null, 0),
    ];

    private static async Task<List<Vehicle>> SeedVehiclesAsync(ProMapCargoDbContext db, Guid c, Guid? adminId, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.Vehicles.Where(x => x.CompanyId == c).ToListAsync(ct);
        var fresh = existing.Count == 0;
        // Trailers are added to a fleet that has none yet (the first seed had no trailers).
        var noTrailers = existing.All(x => x.Type != VehicleType.Trailer);

        foreach (var s in VehicleSeeds)
        {
            var v = existing.FirstOrDefault(x => x.Registration == s.Registration);
            if (v is null)
            {
                if (!fresh && !(s.Type == VehicleType.Trailer && noTrailers)) continue;

                v = new Vehicle
                {
                    Id = Guid.NewGuid(),
                    CompanyId = c,
                    Registration = s.Registration,
                    VIN = s.Vin,
                    Make = s.Make,
                    Model = s.Model,
                    Year = s.Year,
                    Type = s.Type,
                    Fuel = FuelType.Diesel,
                    Status = s.Status,
                    GrossWeightTons = s.Gross,
                    AxleLoadTons = s.AxleLoad,
                    LengthMeters = s.Length,
                    WidthMeters = 2.55m,
                    HeightMeters = s.Height,
                    Axles = s.Axles,
                    MaxSpeedKmh = s.Type == VehicleType.Van ? 130 : s.Type == VehicleType.Trailer ? 80 : 90,
                    Commercial = true,
                    Hazmat = s.Hazmat,
                    CreatedAt = now,
                };
                db.Vehicles.Add(v);
                existing.Add(v);
            }

            // Columns of the vehicle form: filled only where empty.
            v.Name ??= s.Name;
            v.FleetNumber ??= s.Fleet;
            v.RegistrationDate ??= Today.AddDays(s.RegistrationDays - 365);
            v.RegistrationExpiry ??= Today.AddDays(s.RegistrationDays);
            v.RegistrationOffice ??= s.Registration.StartsWith("KG") ? "PU Kragujevac" : s.Registration.StartsWith("NS") ? "PU Novi Sad" : s.Registration.StartsWith("NI") ? "PU Niš" : "PU za grad Beograd";
            v.RegistrationDocument ??= "SD-" + s.Vin[^6..];
            v.Engine ??= s.Engine.Length > 0 ? s.Engine : null;
            v.EnginePowerKw ??= s.Kw > 0 ? s.Kw : null;
            v.EmissionClass ??= s.Euro.Length > 0 ? s.Euro : null;
            v.EmptyWeightTons ??= s.Empty;
            v.Department ??= s.Type == VehicleType.Van ? "Domaći transport" : "Međunarodni transport";
            v.FuelCard ??= s.Card;
            v.Notes ??= s.Status == VehicleStatus.Maintenance ? "Na redovnom servisu, povratak u saobraćaj za 3 dana." : "Bez napomena.";
            v.TechnicalInspectionExpiry ??= Today.AddDays(s.InspectionDays);
            v.TirExpiry ??= s.TirDays is { } tir ? Today.AddDays(tir) : null;
            v.EuroConfirmationExpiry ??= Today.AddDays(s.RegistrationDays);
            v.TachographCalibrationExpiry ??= s.TachoDays > 0 ? Today.AddDays(s.TachoDays) : null;
            v.OdometerKm ??= s.Odometer > 0 ? s.Odometer : null;
        }

        await db.SaveChangesAsync(ct);

        // Tractors pull the seeded trailers (with an earlier trailer in the history).
        if (!await db.TrailerAssignments.AnyAsync(x => x.CompanyId == c, ct))
        {
            var spare = existing.FirstOrDefault(x => x.Registration == "BG-TR-003");
            foreach (var (tractor, trailer) in new[] { ("BG-1234-AB", "BG-TR-001"), ("KG-567-CD", "BG-TR-002") })
            {
                var v = existing.FirstOrDefault(x => x.Registration == tractor);
                var t = existing.FirstOrDefault(x => x.Registration == trailer && x.Type == VehicleType.Trailer);
                if (v is null || t is null || v.TrailerId is not null) continue;

                v.TrailerId = t.Id;
                if (spare is not null)
                {
                    db.TrailerAssignments.Add(new TrailerAssignment { Id = Guid.NewGuid(), CompanyId = c, VehicleId = v.Id, TrailerId = spare.Id, AssignedAt = now.AddDays(-45), AssignedByUserId = adminId });
                }

                db.TrailerAssignments.Add(new TrailerAssignment { Id = Guid.NewGuid(), CompanyId = c, VehicleId = v.Id, TrailerId = t.Id, AssignedAt = now.AddDays(-12), AssignedByUserId = adminId });
            }

            await db.SaveChangesAsync(ct);
        }

        return existing;
    }

    // ---- Drivers ("Novi vozač") ----

    private sealed record DriverSeed(string Name, string Number, string Phone, string Email, string License, string Categories, DriverStatus Status,
        string? Vehicle, int LicenseDays, int Code95Days, int? AdrDays, int TachoDays, int MedicalDays, int HiredYearsAgo, string Address);

    private static readonly DriverSeed[] DriverSeeds =
    [
        new("Marko Petrović", "DRV-0048", "+381 64 111 2233", "user@user.com", "SRB-C-004512", "B, C, CE", DriverStatus.Active, "BG-1234-AB", 1200, 400, null, 700, 200, 6, "Cara Dušana 14, Zemun"),
        new("Nikola Jovanović", "DRV-0052", "+381 63 222 3344", "nikola.jovanovic@promapcargo.rs", "SRB-CE-007731", "B, C, CE", DriverStatus.Active, "KG-567-CD", 900, 25, 300, 500, 90, 4, "Kralja Petra I 22, Kragujevac"),
        new("Stefan Ilić", "DRV-0061", "+381 65 333 4455", "stefan.ilic@promapcargo.rs", "SRB-C-009124", "B, C", DriverStatus.Active, "NS-890-EF", 1500, 600, null, -5, 300, 2, "Bulevar oslobođenja 80, Novi Sad"),
        new("Milan Đorđević", "DRV-0035", "+381 62 444 5566", "milan.djordjevic@promapcargo.rs", "SRB-CE-002208", "B, C, CE", DriverStatus.OnLeave, null, 400, 800, 150, 900, 20, 9, "Obrenovićeva 5, Niš"),
    ];

    private static async Task<List<Driver>> SeedDriversAsync(ProMapCargoDbContext db, Guid c, List<Vehicle> vehicles, Guid? driverUserId, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.Drivers.Where(x => x.CompanyId == c).ToListAsync(ct);
        var fresh = existing.Count == 0;

        foreach (var s in DriverSeeds)
        {
            var d = existing.FirstOrDefault(x => x.FullName == s.Name);
            if (d is null)
            {
                if (!fresh) continue;
                var vehicle = vehicles.FirstOrDefault(v => v.Registration == s.Vehicle);
                d = new Driver
                {
                    Id = Guid.NewGuid(),
                    CompanyId = c,
                    UserId = s.Email == "user@user.com" ? driverUserId : null,
                    FullName = s.Name,
                    Phone = s.Phone,
                    LicenseNumber = s.License,
                    Status = s.Status,
                    CurrentVehicleId = vehicle?.Id,
                    CreatedAt = now,
                };
                db.Drivers.Add(d);
                existing.Add(d);
                if (vehicle is not null) vehicle.CurrentDriverId = d.Id;
            }

            d.EmployeeNumber ??= s.Number;
            d.Email ??= (driverUserId is not null && s.Email == "user@user.com") ? "vozac@vozac.com" : s.Email;
            d.LicenseCategories ??= s.Categories;
            d.LicenseExpiry ??= Today.AddDays(s.LicenseDays);
            d.Code95Expiry ??= Today.AddDays(s.Code95Days);
            d.AdrExpiry ??= s.AdrDays is { } adr ? Today.AddDays(adr) : null;
            d.TachographCardNumber ??= "RS" + s.License[^6..] + "0001";
            d.TachographCardExpiry ??= Today.AddDays(s.TachoDays);
            d.MedicalExpiry ??= Today.AddDays(s.MedicalDays);
            d.HireDate ??= Today.AddYears(-s.HiredYearsAgo);
            d.Address ??= s.Address;
            d.Notes ??= s.Status == DriverStatus.OnLeave ? "Godišnji odmor do kraja meseca." : "Iskustvo u međunarodnom transportu.";
        }

        await db.SaveChangesAsync(ct);
        return existing;
    }

    // ---- Orders with stops ("Novi nalog") ----

    private sealed record Place(string Name, string Address, string City, string Country, double Lat, double Lon);

    private static readonly Place Kragujevac = new("Fiat Srbija - utovarna rampa", "Kosovska 4", "Kragujevac", "RS", 44.0128, 20.9202);
    private static readonly Place Beograd = new("Logistički centar Dobanovci", "Autoput za Zagreb 1", "Beograd", "RS", 44.8178, 20.4569);
    private static readonly Place Zagreb = new("Skladište Zagreb Jankomir", "Ljubljanska avenija 2", "Zagreb", "HR", 45.8150, 15.9819);
    private static readonly Place NoviSad = new("Luka Novi Sad", "Lučka 1", "Novi Sad", "RS", 45.2551, 19.8451);
    private static readonly Place Skopje = new("Distributivni centar Skopje", "Bulevar Boris Trajkovski 50", "Skoplje", "MK", 41.9981, 21.4254);
    private static readonly Place Nis = new("Industrijska zona Niš", "Bulevar 12. februara 80", "Niš", "RS", 43.3209, 21.8958);

    private sealed record OrderSeed(string Number, string Customer, TransportOrderStatus Status, TransportOrderPriority Priority, string Cargo,
        decimal Tons, decimal M3, int Pallets, bool Hazmat, string Driver, string Vehicle, int DaysAgo, (Place Place, TransportStopType Type, double Hours, string Notes)[] Stops);

    private static readonly OrderSeed[] OrderSeeds =
    [
        new("PMC-2026-0001", "Fiat Srbija d.o.o.", TransportOrderStatus.InTransit, TransportOrderPriority.High, "Auto delovi na paletama", 18.4m, 62m, 26, false, "Marko Petrović", "BG-1234-AB", 1,
            [(Kragujevac, TransportStopType.Loading, -3, "Rampa 3, najava 30 min ranije"), (Beograd, TransportStopType.Unloading, 2, "Prijem robe do 16h")]),
        new("PMC-2026-0002", "Hemofarm a.d.", TransportOrderStatus.Assigned, TransportOrderPriority.Normal, "Farmaceutski proizvodi (ADR 3)", 12.0m, 48m, 20, true, "Nikola Jovanović", "KG-567-CD", 0,
            [(Beograd, TransportStopType.Loading, 24, "ADR dokumentacija obavezna"), (Zagreb, TransportStopType.Unloading, 30, "Carinsko skladište")]),
        new("PMC-2026-0003", "Tetra Pak Skopje", TransportOrderStatus.Planned, TransportOrderPriority.Low, "Ambalaža", 9.5m, 70m, 30, false, "Stefan Ilić", "NS-890-EF", 2,
            [(NoviSad, TransportStopType.Loading, 48, "Utovar viljuškarom"), (Skopje, TransportStopType.Unloading, 56, "Istovar uz najavu dan ranije")]),
        new("PMC-2026-0004", "Yura Corporation", TransportOrderStatus.Delivered, TransportOrderPriority.Normal, "Kablovski setovi", 14.2m, 55m, 22, false, "Marko Petrović", "BG-1234-AB", 8,
            [(Nis, TransportStopType.Loading, -170, "Utovar na rampi 2"), (Beograd, TransportStopType.Unloading, -165, "Isporučeno bez primedbi")]),
    ];

    private static async Task<List<TransportOrder>> SeedOrdersAsync(ProMapCargoDbContext db, Guid c, List<Driver> drivers, List<Vehicle> vehicles, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.TransportOrders.Where(x => x.CompanyId == c).ToListAsync(ct);
        var fresh = existing.Count == 0;
        var hadTrips = await db.Trips.AnyAsync(x => x.CompanyId == c, ct);

        foreach (var s in OrderSeeds)
        {
            if (existing.Any(x => x.OrderNumber == s.Number)) continue;
            // Into an empty list; the delivered order also joins the first seed's orders (trip history).
            if (!fresh && !(s.Number == "PMC-2026-0004" && !hadTrips)) continue;

            var order = new TransportOrder
            {
                Id = Guid.NewGuid(),
                CompanyId = c,
                OrderNumber = s.Number,
                CustomerName = s.Customer,
                Status = s.Status,
                Priority = s.Priority,
                CargoDescription = s.Cargo,
                CargoWeightTons = s.Tons,
                CargoVolumeM3 = s.M3,
                Pallets = s.Pallets,
                Hazmat = s.Hazmat,
                DriverId = drivers.FirstOrDefault(x => x.FullName == s.Driver)?.Id,
                VehicleId = vehicles.FirstOrDefault(x => x.Registration == s.Vehicle)?.Id,
                CreatedAt = now.AddDays(-s.DaysAgo),
                UpdatedAt = now.AddHours(-1),
            };
            db.TransportOrders.Add(order);
            existing.Add(order);

            var sequence = 0;
            foreach (var (place, type, hours, notes) in s.Stops)
            {
                var planned = now.AddHours(hours);
                var done = planned < now;
                db.TransportStops.Add(new TransportStop
                {
                    Id = Guid.NewGuid(),
                    CompanyId = c,
                    TransportOrderId = order.Id,
                    Sequence = ++sequence,
                    Type = type,
                    Status = done ? TransportStopStatus.Completed : TransportStopStatus.Planned,
                    Name = place.Name,
                    Address = place.Address,
                    City = place.City,
                    CountryCode = place.Country,
                    Latitude = place.Lat,
                    Longitude = place.Lon,
                    PlannedAt = planned,
                    ArrivedAt = done ? planned.AddMinutes(10) : null,
                    CompletedAt = done ? planned.AddMinutes(55) : null,
                    WaitingMinutes = done ? 10 : 0,
                    ServiceMinutes = 45,
                    Notes = notes,
                });
            }
        }

        await db.SaveChangesAsync(ct);

        // Before its trip is seeded, the first order is put on the road: loading done.
        if (!hadTrips && existing.FirstOrDefault(x => x.OrderNumber == "PMC-2026-0001") is { } first && first.Status is TransportOrderStatus.Assigned or TransportOrderStatus.InTransit)
        {
            first.Status = TransportOrderStatus.InTransit;
            if (await db.TransportStops.SingleOrDefaultAsync(x => x.TransportOrderId == first.Id && x.Sequence == 1 && x.Status == TransportStopStatus.Planned, ct) is { } loading)
            {
                loading.PlannedAt = now.AddHours(-3);
                loading.Status = TransportStopStatus.Completed;
                loading.ArrivedAt = now.AddHours(-3);
                loading.CompletedAt = now.AddHours(-2.2);
                loading.WaitingMinutes = 15;
            }

            await db.SaveChangesAsync(ct);
        }

        return existing;
    }

    // ---- Trips (number, budget, progress, position for the dispatch map) ----

    private static async Task<List<Trip>> SeedTripsAsync(ProMapCargoDbContext db, Guid c, List<TransportOrder> orders, DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.Trips.Where(x => x.CompanyId == c).ToListAsync(ct);
        if (existing.Count > 0) return existing;

        Trip? NewTrip(string orderNumber, string number, TripStatus status, TripExecutionState state, double km, double hours, double progress,
            double lat, double lon, double speed, decimal budget, DateTimeOffset plannedStart, DateTimeOffset? started, DateTimeOffset? completed)
        {
            var order = orders.FirstOrDefault(x => x.OrderNumber == orderNumber);
            if (order is null) return null;
            return new Trip
            {
                Id = Guid.NewGuid(),
                CompanyId = c,
                TransportOrderId = order.Id,
                DriverId = order.DriverId,
                VehicleId = order.VehicleId,
                Status = status,
                ExecutionState = state,
                TripNumber = number,
                BudgetAmount = budget,
                Currency = "EUR",
                PlannedStartAt = plannedStart,
                PlannedArrivalAt = plannedStart.AddHours(hours),
                StartedAt = started,
                CompletedAt = completed,
                PlannedDistanceMeters = km * 1000,
                PlannedDurationSeconds = hours * 3600,
                RouteCoveredMeters = km * 1000 * progress / 100,
                RouteRemainingMeters = km * 1000 * (100 - progress) / 100,
                RouteProgressPercent = progress,
                DistanceToRouteMeters = status == TripStatus.Active ? 4 : 0,
                IsOffRoute = false,
                CurrentLatitude = lat,
                CurrentLongitude = lon,
                CurrentSpeedKmh = speed,
                CurrentBearing = status == TripStatus.Active ? 330 : 0,
                LastGpsAt = status == TripStatus.Active ? now.AddMinutes(-1) : completed ?? plannedStart,
                CreatedAt = plannedStart.AddDays(-1),
            };
        }

        var trips = new[]
        {
            NewTrip("PMC-2026-0001", "TR-2026-00941", TripStatus.Active, TripExecutionState.InTransit, 114, 1.8, 55, 44.4300, 20.6800, 84, 450, now.AddHours(-2.2), now.AddHours(-2.2), null),
            NewTrip("PMC-2026-0002", "TR-2026-00952", TripStatus.Planned, TripExecutionState.Assigned, 395, 5.5, 0, Beograd.Lat, Beograd.Lon, 0, 900, now.AddDays(1), null, null),
            NewTrip("PMC-2026-0003", "TR-2026-00957", TripStatus.Planned, TripExecutionState.Planned, 490, 6.5, 0, NoviSad.Lat, NoviSad.Lon, 0, 1100, now.AddDays(2), null, null),
            NewTrip("PMC-2026-0004", "TR-2026-00887", TripStatus.Completed, TripExecutionState.Completed, 240, 3.2, 100, Beograd.Lat, Beograd.Lon, 0, 520, now.AddHours(-171), now.AddHours(-171), now.AddHours(-165)),
        }.OfType<Trip>().ToList();
        // The completed trip drove a little more than planned (a detour is route deviation).
        foreach (var t in trips.Where(t => t.Status == TripStatus.Completed)) t.RouteCoveredMeters = t.PlannedDistanceMeters * 1.017;

        db.Trips.AddRange(trips);
        foreach (var trip in trips.Where(t => t.Status != TripStatus.Completed))
        {
            if (await db.Drivers.SingleOrDefaultAsync(x => x.Id == trip.DriverId, ct) is { CurrentTripId: null } d) d.CurrentTripId = trip.Id;
            if (await db.Vehicles.SingleOrDefaultAsync(x => x.Id == trip.VehicleId, ct) is { CurrentTripId: null } v) v.CurrentTripId = trip.Id;
        }

        await db.SaveChangesAsync(ct);
        return trips;
    }

    // ---- Costs ("Novi trošak") ----

    private static async Task SeedCostsAsync(ProMapCargoDbContext db, Guid c, List<TransportOrder> orders, List<Trip> trips, List<Vehicle> vehicles,
        Guid? adminId, DateTimeOffset now, CancellationToken ct)
    {
        Trip? TripOf(string orderNumber) => orders.FirstOrDefault(o => o.OrderNumber == orderNumber) is { } o ? trips.FirstOrDefault(t => t.TransportOrderId == o.Id) : null;

        // Costs written by the first seed get the columns the finance form now has.
        var earlier = await db.TransportCosts.Where(x => x.CompanyId == c && x.PaymentMethod == null && x.CreatedByUserId == null && x.ReferenceType == "TransportOrder").ToListAsync(ct);
        foreach (var cost in earlier)
        {
            var trip = trips.FirstOrDefault(t => t.TransportOrderId == cost.TransportOrderId);
            cost.TripId ??= trip?.Id;
            cost.VehicleId ??= trip?.VehicleId;
            cost.DriverId ??= trip?.DriverId;
            cost.IncurredAt ??= cost.CreatedAt;
            cost.Status = cost.IsEstimated ? TransportCostStatus.Pending : TransportCostStatus.Approved;
            cost.PaymentMethod = cost.Category switch
            {
                TransportCostCategory.Fuel => "fuel-card",
                TransportCostCategory.Driver => "company-card",
                _ => "cash",
            };
            cost.CardLabel ??= cost.PaymentMethod == "fuel-card" ? vehicles.FirstOrDefault(v => v.Id == cost.VehicleId)?.FuelCard : null;
            cost.Location ??= cost.Notes;
            cost.CountryCode ??= "RS";
            cost.OdometerKm ??= cost.Category == TransportCostCategory.Fuel ? vehicles.FirstOrDefault(v => v.Id == cost.VehicleId)?.OdometerKm : null;
            cost.CreatedByUserId = adminId;
        }

        await db.SaveChangesAsync(ct);

        if (await db.TransportCosts.AnyAsync(x => x.CompanyId == c && x.ReferenceType == "Trip", ct)) return;

        var active = TripOf("PMC-2026-0001");
        var previous = TripOf("PMC-2026-0004");
        if (active is null || previous is null) return;

        TransportCost Cost(Trip trip, TransportCostCategory category, TransportCostStatus status, decimal amount, decimal quantity, string unit, double hoursAgo,
            string location, string payment, string? card, int? km, string notes) => new()
            {
                Id = Guid.NewGuid(),
                CompanyId = c,
                TransportOrderId = trip.TransportOrderId,
                TripId = trip.Id,
                Category = category,
                Source = TransportCostSource.Manual,
                ReferenceType = "Trip",
                ReferenceId = trip.Id,
                Quantity = quantity,
                Unit = unit,
                UnitPrice = Math.Round(amount / quantity, 3),
                Amount = amount,
                Currency = "EUR",
                IsEstimated = false,
                CreatedAt = now.AddHours(-hoursAgo),
                Notes = notes,
                Status = status,
                IncurredAt = now.AddHours(-hoursAgo),
                Location = location,
                CountryCode = "RS",
                PaymentMethod = payment,
                CardLabel = card,
                OdometerKm = km,
                VehicleId = trip.VehicleId,
                DriverId = trip.DriverId,
                CreatedByUserId = adminId,
            };

        var card = vehicles.FirstOrDefault(v => v.Id == active.VehicleId)?.FuelCard;
        var km = vehicles.FirstOrDefault(v => v.Id == active.VehicleId)?.OdometerKm ?? 0;
        const string visa = "Company VISA •••• 9234";
        db.TransportCosts.AddRange(
            Cost(active, TransportCostCategory.Fuel, TransportCostStatus.Approved, 189.54m, 117m, "l", 2.4, "NIS Petrol Kragujevac", "fuel-card", card, km - 90, "Puno pre polaska"),
            Cost(active, TransportCostCategory.AdBlue, TransportCostStatus.Approved, 24.60m, 30m, "l", 2.3, "NIS Petrol Kragujevac", "fuel-card", card, km - 90, "AdBlue dopuna"),
            Cost(active, TransportCostCategory.Toll, TransportCostStatus.Approved, 18.40m, 1, "prolaz", 1.0, "Naplatna stanica Beograd", "company-card", visa, null, "Putarina Kragujevac - Beograd"),
            Cost(active, TransportCostCategory.Parking, TransportCostStatus.Pending, 6.00m, 1, "kom", 0.5, "Parking Dobanovci", "cash", null, null, "Čekanje na prijem robe"),
            Cost(active, TransportCostCategory.Food, TransportCostStatus.Pending, 9.80m, 1, "kom", 0.4, "Restoran Stari Hrast", "driver-card", null, null, "Obrok"),
            Cost(active, TransportCostCategory.Allowance, TransportCostStatus.Approved, 25.00m, 1, "dan", 2.2, "Dnevnica - domaća tura", "company-card", null, null, "Dnevnica"),
            Cost(previous, TransportCostCategory.Fuel, TransportCostStatus.Paid, 172.20m, 112m, "l", 168, "OMV Niš", "fuel-card", card, km - 400, "Gorivo za turu Niš - Beograd"),
            Cost(previous, TransportCostCategory.Toll, TransportCostStatus.Paid, 31.20m, 1, "prolaz", 167, "Naplatna stanica Niš", "company-card", visa, null, "Putarina Niš - Beograd"),
            Cost(previous, TransportCostCategory.Accommodation, TransportCostStatus.Paid, 38.00m, 1, "noć", 166, "Hotel Ambasador Niš", "driver-card", null, null, "Noćenje pre utovara"),
            Cost(previous, TransportCostCategory.Allowance, TransportCostStatus.Paid, 25.00m, 1, "dan", 165, "Dnevnica - domaća tura", "company-card", null, null, "Dnevnica"),
            Cost(previous, TransportCostCategory.Payment, TransportCostStatus.Paid, 63.00m, 1, "isplata", 150, "Isplata vozaču", "company-card", null, null, "Povraćaj troškova i dnevnica za TR-2026-00887"));

        await db.SaveChangesAsync(ct);
    }

    // ---- Compliance: documents, service, repairs, faults, notes ----

    private static async Task SeedComplianceAsync(ProMapCargoDbContext db, Guid c, List<Vehicle> vehicles, Guid? adminId, DateTimeOffset now, CancellationToken ct)
    {
        if (!await db.ComplianceDocuments.AnyAsync(x => x.CompanyId == c, ct))
        {
            foreach (var v in vehicles.Where(x => VehicleSeeds.Any(s => s.Registration == x.Registration)))
            {
                var trailer = v.Type == VehicleType.Trailer;
                var vin = v.VIN ?? v.Registration;
                void Doc(string type, string number, DateOnly? expiry, string issuer, string note)
                {
                    if (expiry is null) return;
                    db.ComplianceDocuments.Add(new ComplianceDocument
                    {
                        Id = Guid.NewGuid(),
                        CompanyId = c,
                        VehicleId = v.Id,
                        DocumentType = type,
                        Number = number,
                        IssueDate = expiry.Value.AddYears(-1),
                        ExpiryDate = expiry.Value,
                        Issuer = issuer,
                        Note = note,
                        CreatedAt = now.AddDays(-30),
                        CreatedByUserId = adminId,
                    });
                }

                Doc("registration", v.RegistrationDocument ?? "SD-" + v.Registration, v.RegistrationExpiry, v.RegistrationOffice ?? "MUP Srbije", "Saobraćajna dozvola u vozilu");
                Doc("technical", "TP-" + v.Registration, v.TechnicalInspectionExpiry, "Tehnički pregled AMSS", trailer ? "Godišnji pregled" : "Šestomesečni pregled");
                Doc(trailer ? "euro-trailer" : "euro-truck", "EU-" + vin[^6..], v.EuroConfirmationExpiry, "Ministarstvo građevinarstva, saobraćaja i infrastrukture", trailer ? "Žuta potvrda" : "Bela potvrda");
                if (!trailer)
                {
                    Doc("tachograph", "TH-" + vin[^6..], v.TachographCalibrationExpiry, "Ovlašćena radionica Tahograf d.o.o.", "Digitalni tahograf");
                    Doc("tir", "TIR-" + v.Registration, v.TirExpiry, "Privredna komora Srbije", "TIR karnet sertifikat");
                    Doc("license", "LT-2026-" + vin[^5..], Today.AddDays(240), "Ministarstvo saobraćaja", "Licenca za međunarodni transport");
                    Doc("fire", "PP-" + v.Registration, Today.AddDays(130), "Vatrogasni servis Beograd", "2 aparata, kabina i vozilo");
                }
            }

            await db.SaveChangesAsync(ct);
        }

        if (!await db.VehicleLogEntries.AnyAsync(x => x.CompanyId == c, ct))
        {
            void Log(string registration, VehicleLogKind kind, string title, string description, double daysAgo, int? kmBack, decimal? cost,
                VehicleLogStatus status, string severity, string? workshop, string by)
            {
                var v = vehicles.FirstOrDefault(x => x.Registration == registration);
                if (v is null) return;
                db.VehicleLogEntries.Add(new VehicleLogEntry
                {
                    Id = Guid.NewGuid(),
                    CompanyId = c,
                    VehicleId = v.Id,
                    Kind = kind,
                    Title = title,
                    Description = description,
                    OccurredAt = now.AddDays(-daysAgo),
                    OdometerKm = kmBack is { } back && v.OdometerKm is { } odo ? odo - back : null,
                    Cost = cost,
                    Currency = "EUR",
                    Status = status,
                    Severity = severity,
                    Workshop = workshop,
                    ResolvedAt = status == VehicleLogStatus.Completed ? now.AddDays(-daysAgo).AddHours(6) : null,
                    CreatedByName = by,
                    CreatedByUserId = adminId,
                    CreatedAt = now.AddDays(-daysAgo),
                });
            }

            Log("BG-1234-AB", VehicleLogKind.ServiceMinor, "Mali servis", "Ulje, filteri ulja, goriva i vazduha", 55, 8400, 420m, VehicleLogStatus.Completed, "Info", "Mercedes servis Beograd", "Fleet Manager");
            Log("BG-1234-AB", VehicleLogKind.ServiceMajor, "Veliki servis", "Kompletan servis, kočnice, kardan, menjač", 222, 81200, 2860m, VehicleLogStatus.Completed, "Info", "Mercedes servis Beograd", "Fleet Manager");
            Log("BG-1234-AB", VehicleLogKind.Repair, "Kočioni sistem", "Zamena prednjih pločica i kontrola diskova", 30, 3000, 480m, VehicleLogStatus.Completed, "Info", "Auto centar Zemun", "Dispatch");
            Log("BG-1234-AB", VehicleLogKind.Repair, "Elektronika", "Povremena greška senzora pritiska", 2, null, null, VehicleLogStatus.Open, "Info", "Mercedes servis Beograd", "Dispatch");
            Log("BG-1234-AB", VehicleLogKind.Fault, "Nizak nivo AdBlue", "Potrebno dopunjavanje", 1, null, null, VehicleLogStatus.Open, "Warning", null, "Marko Petrović");
            Log("BG-1234-AB", VehicleLogKind.Fault, "ABS senzor", "Senzor zamenjen", 38, null, 95m, VehicleLogStatus.Completed, "Critical", "Auto centar Zemun", "Marko Petrović");
            Log("BG-1234-AB", VehicleLogKind.Note, "Vozilo spremno za međunarodni transport.", "Svi dokumenti provereni", 1, null, null, VehicleLogStatus.Completed, "Info", null, "Fleet Manager");
            Log("BG-1234-AB", VehicleLogKind.Note, "Potrebna kontrola pneumatika nakon sledeće ture.", "Osovina 2, levi točak", 4, null, null, VehicleLogStatus.Completed, "Info", null, "Dispatch");
            Log("KG-567-CD", VehicleLogKind.ServiceMinor, "Mali servis", "Redovni servis na 60.000 km", 70, 15000, 390m, VehicleLogStatus.Completed, "Info", "Scania servis Kragujevac", "Fleet Manager");
            Log("KG-567-CD", VehicleLogKind.Fault, "Tahograf prijavljuje grešku", "Potrebna provera uređaja", 3, null, null, VehicleLogStatus.Open, "Critical", null, "Nikola Jovanović");
            Log("NS-890-EF", VehicleLogKind.Repair, "Pneumatici", "Zamena guma na osovini 2", 45, 6000, 1240m, VehicleLogStatus.Completed, "Info", "Vulkanizer Novi Sad", "Dispatch");
            Log("NS-890-EF", VehicleLogKind.Note, "Tehnički pregled istekao, zakazan za ponedeljak.", "Vozilo ne sme u saobraćaj do pregleda", 1, null, null, VehicleLogStatus.Completed, "Info", null, "Fleet Manager");
            Log("NI-321-GH", VehicleLogKind.ServiceMajor, "Veliki servis u toku", "Remont menjača", 1, 0, 3150m, VehicleLogStatus.Completed, "Info", "MAN servis Niš", "Fleet Manager");

            await db.SaveChangesAsync(ct);
        }
    }

    // ---- Moderation, alerts, border waits ----

    private static async Task SeedOperationsAsync(ProMapCargoDbContext db, Guid c, List<Trip> trips, List<Vehicle> vehicles, List<Driver> drivers, Guid? adminId,
        DateTimeOffset now, CancellationToken ct)
    {
        Trip? T(string number) => trips.FirstOrDefault(x => x.TripNumber == number);
        Guid? V(string registration) => vehicles.FirstOrDefault(x => x.Registration == registration)?.Id;
        Guid? D(string name) => drivers.FirstOrDefault(x => x.FullName == name)?.Id;

        if (!await db.ModerationRequests.AnyAsync(x => x.CompanyId == c, ct))
        {
            ModerationRequest Request(string number, string title, string description, string domain, string risk, string status, string by,
                string? vehicle, string? trip, string impact, double minutesAgo, double? decidedAfter, string? note) => new()
                {
                    Id = Guid.NewGuid(),
                    CompanyId = c,
                    Number = number,
                    Title = title,
                    Description = description,
                    Domain = domain,
                    Risk = risk,
                    Status = status,
                    RequestedByName = by,
                    RequestedByUserId = drivers.FirstOrDefault(x => x.FullName == by)?.UserId ?? adminId,
                    VehicleId = vehicle is null ? null : V(vehicle),
                    TripId = trip is null ? null : T(trip)?.Id,
                    ImpactSummary = impact,
                    CreatedAt = now.AddMinutes(-minutesAgo),
                    DecidedAt = decidedAfter is { } after ? now.AddMinutes(-minutesAgo + after) : null,
                    DecidedByUserId = decidedAfter is null ? null : adminId,
                    DecidedByName = decidedAfter is null ? null : "System Administrator",
                    DecisionNote = note,
                };

            db.ModerationRequests.AddRange(
                Request("MOD-1001", "Promena termina istovara", "Klijent traži istovar sat ranije zbog smene u magacinu.", "eta", "high", "pending", "Marko Petrović", "BG-1234-AB", "TR-2026-00941", "ETA klijentu se pomera za 60 min", 8, null, null),
                Request("MOD-1002", "Zamena vozila za ADR turu", "KG-567-CD ima grešku tahografa; predlog zamene vozilom NI-321-GH posle servisa.", "dispatch", "high", "pending", "Nikola Jovanović", "KG-567-CD", "TR-2026-00952", "Polazak kasni do završetka servisa", 21, null, null),
                Request("MOD-1003", "Dodatna pauza vozača", "Vozač traži produženu pauzu zbog radnog vremena (tahograf).", "safety", "medium", "pending", "Stefan Ilić", "NS-890-EF", "TR-2026-00957", "Dolazak kasni oko 45 min", 50, null, null),
                Request("MOD-0998", "Izmena redosleda stanica", "Spajanje dva utovara u jedan dolazak.", "dispatch", "low", "approved", "Dispečer", "BG-1234-AB", "TR-2026-00887", "Ušteda 18 km", 60 * 30, 14, "Odobreno, klijent potvrdio."),
                Request("MOD-0996", "Ručna promena ETA", "Ručno pomeranje ETA bez razloga u sistemu.", "eta", "medium", "rejected", "Dispečer", "NS-890-EF", null, "Netačan ETA klijentu", 60 * 50, 22, "Odbijeno: ETA se računa iz rute."),
                Request("MOD-0994", "Izuzetak od pravila pauze", "Zahtev za skraćenu pauzu radi stizanja na trajekt.", "safety", "high", "rejected", "Milan Đorđević", "NI-321-GH", null, "Kršenje propisa o radnom vremenu", 60 * 80, 9, "Odbijeno: propisi o odmoru se ne krše."));
        }

        if (!await db.OperationalAlerts.AnyAsync(x => x.CompanyId == c, ct))
        {
            OperationalAlert Alert(string type, string severity, string status, Trip? trip, string? vehicle, string? driver, string message, double minutesAgo, string source, object meta) => new()
            {
                Id = Guid.NewGuid(),
                CompanyId = c,
                Type = type,
                Severity = severity,
                Status = status,
                TripId = trip?.Id,
                VehicleId = vehicle is null ? null : V(vehicle),
                DriverId = driver is null ? null : D(driver),
                Message = message,
                CreatedAt = now.AddMinutes(-minutesAgo),
                ResolvedAt = status == "Resolved" ? now.AddMinutes(-minutesAgo + 30) : null,
                Source = source,
                MetadataJson = JsonSerializer.Serialize(meta),
            };

            db.OperationalAlerts.AddRange(
                Alert("Delay", "Warning", "Open", T("TR-2026-00941"), "BG-1234-AB", "Marko Petrović", "Kašnjenje na utovaru 15 minuta", 160, "Trip", new { minutes = 15, stop = "Kragujevac" }),
                Alert("Maintenance", "Critical", "Open", null, "NI-321-GH", null, "Vozilo NI-321-GH na servisu, nije raspoloživo", 60 * 24, "Fleet", new { service = "Remont menjača" }),
                Alert("Compliance", "Critical", "Open", null, "NS-890-EF", "Stefan Ilić", "NS-890-EF: istekao tehnički pregled; tahograf kartica vozača istekla", 60 * 5, "Compliance", new { documents = new[] { "technical", "tachograph-card" } }),
                Alert("Incident", "Critical", "Open", T("TR-2026-00952"), "KG-567-CD", "Nikola Jovanović", "Tahograf prijavljuje grešku pre polaska", 180, "Driver", new { reportedBy = "Nikola Jovanović" }),
                Alert("Border", "Info", "Resolved", T("TR-2026-00887"), "BG-1234-AB", "Marko Petrović", "Završena carinska provera, nastavak vožnje", 60 * 166, "Border", new { waitingMinutes = 25 }));
        }

        if (!await db.BorderCrossings.AnyAsync(x => x.CompanyId == c, ct) && T("TR-2026-00952") is { } adr)
        {
            db.BorderCrossings.Add(new BorderCrossing
            {
                Id = Guid.NewGuid(),
                CompanyId = c,
                TransportOrderId = adr.TransportOrderId,
                TripId = adr.Id,
                DriverId = adr.DriverId,
                VehicleId = adr.VehicleId,
                CountryFrom = "RS",
                CountryTo = "HR",
                BorderPoint = "Batrovci - Bajakovo",
                Latitude = 45.0439,
                Longitude = 19.1084,
                EnteredAt = adr.PlannedStartAt?.AddHours(1.3),
                WaitingMinutes = 35,
                Inspection = true,
                DocumentsJson = JsonSerializer.Serialize(new[] { "CMR", "ADR potvrda", "Faktura" }),
                Status = BorderCrossingStatus.Approaching,
                CostAmount = 0,
                Currency = "EUR",
                Notes = "Prosečno čekanje teretnih vozila 35 min",
            });
        }

        await db.SaveChangesAsync(ct);
    }
}
