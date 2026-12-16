using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Files;

namespace ProMapCargo.Api.Services.DriverApp;

/// <summary>What the phone sends: the items as JSON, a note, the odometer, damage photos, its time.</summary>
public sealed class VehicleCheckForm
{
    public string? ItemsJson { get; set; }
    public string? Notes { get; set; }
    public int? OdometerKm { get; set; }
    public List<IFormFile>? Photos { get; set; }
    public DateTimeOffset? At { get; set; }
}

public sealed record VehicleCheckItem(string Key, string Label, bool Ok, string? Note);

public sealed record VehicleCheckRow(Guid Id, DateTimeOffset At, string DriverName, int DefectCount, IReadOnlyList<VehicleCheckItem> Items, string? Notes, int? OdometerKm, IReadOnlyList<Guid> PhotoIds);

/// <summary>
/// Pre-trip check of the vehicle (M2). The driver checks the vehicle he drives now; a problem
/// opens a fault in the vehicle log (Usklađenost · Kvarovi) and a "VehicleDefect" alert, so
/// dispatch sees it before the truck leaves.
/// </summary>
public sealed class VehicleCheckService(ProMapCargoDbContext db, ICurrentUserContext current, AuditWriter audit, FileStorageService files, DriverPortalQueries portal)
{
    private const int MaxPhotos = 8;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<object> SaveAsync(VehicleCheckForm form, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var driver = await db.Drivers.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == c && x.UserId == current.UserId, ct)
                     ?? throw new NotFoundException("NoDriver", "Nalog nije povezan sa vozačem.");
        var trip = await portal.ActiveTripAsync(c, driver.Id, ct);
        var vehicleId = trip?.VehicleId ?? driver.CurrentVehicleId
                        ?? throw new ConflictException("NoVehicle", "Niste zaduženi za vozilo; dispečer treba da vam dodeli vozilo.");
        var vehicle = await db.Vehicles.SingleAsync(x => x.Id == vehicleId, ct);

        List<VehicleCheckItem> items;
        try
        {
            items = JsonSerializer.Deserialize<List<VehicleCheckItem>>(form.ItemsJson ?? "[]", Json) ?? [];
        }
        catch (JsonException)
        {
            throw new ValidationException("Stavke provere nisu ispravne.");
        }

        items = items.Where(x => !string.IsNullOrWhiteSpace(x.Key) && !string.IsNullOrWhiteSpace(x.Label)).Take(40)
            .Select(x => x with { Label = x.Label.Trim()[..Math.Min(x.Label.Trim().Length, 80)], Note = Clean(x.Note) })
            .ToList();
        if (items.Count == 0) throw new ValidationException("Provera nema stavki.");

        var photos = form.Photos?.Where(x => x is { Length: > 0 }).ToList() ?? [];
        if (photos.Count > MaxPhotos) throw new ValidationException($"Najviše {MaxPhotos} slika.");
        var stored = new List<Guid>();
        try
        {
            foreach (var photo in photos)
            {
                stored.Add((await files.SaveAsync(photo, c, ct))!.Id);
            }
        }
        catch (ArgumentException ex)
        {
            throw new ValidationException(ex.Message);
        }

        var serverNow = DateTimeOffset.UtcNow;
        var at = form.At is { } reported && reported < serverNow && reported > serverNow.AddDays(-7) ? reported : serverNow;
        var defects = items.Where(x => !x.Ok).ToList();
        var check = new VehicleCheck
        {
            Id = Guid.NewGuid(),
            CompanyId = c,
            VehicleId = vehicle.Id,
            DriverId = driver.Id,
            TripId = trip?.Id,
            At = at,
            ItemsJson = JsonSerializer.Serialize(items, Json),
            DefectCount = defects.Count,
            Notes = Clean(form.Notes),
            OdometerKm = form.OdometerKm is > 0 ? form.OdometerKm : null,
            PhotoReference = stored.Count == 0 ? null : string.Join(';', stored),
        };
        db.VehicleChecks.Add(check);

        if (check.OdometerKm is { } km && (vehicle.OdometerKm is null || km > vehicle.OdometerKm))
        {
            vehicle.OdometerKm = km;
        }

        if (defects.Count > 0)
        {
            var what = string.Join(", ", defects.Select(d => d.Note is null ? d.Label : $"{d.Label} ({d.Note})"));
            db.VehicleLogEntries.Add(new VehicleLogEntry
            {
                Id = Guid.NewGuid(),
                CompanyId = c,
                VehicleId = vehicle.Id,
                Kind = VehicleLogKind.Fault,
                Title = $"Provera pre polaska: {what}"[..Math.Min(200, $"Provera pre polaska: {what}".Length)],
                Description = check.Notes,
                OccurredAt = at,
                OdometerKm = check.OdometerKm,
                Status = VehicleLogStatus.Open,
                Severity = "Warning",
                CreatedByName = driver.FullName,
                CreatedByUserId = current.UserId,
            });
            db.OperationalAlerts.Add(new OperationalAlert
            {
                Id = Guid.NewGuid(),
                CompanyId = c,
                Type = "VehicleDefect",
                Severity = "Warning",
                Status = "Open",
                VehicleId = vehicle.Id,
                DriverId = driver.Id,
                TripId = trip?.Id,
                Message = $"{vehicle.Registration}: vozač {driver.FullName} je pri proveri pre polaska prijavio: {what}.",
                CreatedAt = serverNow,
                Source = "Driver",
                MetadataJson = JsonSerializer.Serialize(new { checkId = check.Id, defects = defects.Count }),
            });
        }

        audit.Add("Driver.VehicleCheck", nameof(Vehicle), vehicle.Id, new { vehicle.Registration, Defects = defects.Count, Photos = stored.Count });
        await db.SaveChangesAsync(ct);
        return new { check.Id, check.DefectCount, Vehicle = vehicle.Registration };
    }

    /// <summary>The last check of the driver's vehicle (the phone asks for a check once a day).</summary>
    public async Task<object> LastAsync(CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var driver = await db.Drivers.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == c && x.UserId == current.UserId, ct)
                     ?? throw new NotFoundException("NoDriver", "Nalog nije povezan sa vozačem.");
        var trip = await portal.ActiveTripAsync(c, driver.Id, ct);
        var vehicleId = trip?.VehicleId ?? driver.CurrentVehicleId;
        var last = vehicleId is null ? null : await db.VehicleChecks.AsNoTracking()
            .Where(x => x.VehicleId == vehicleId)
            .OrderByDescending(x => x.At)
            .Select(x => new { x.At, x.DefectCount, x.DriverId })
            .FirstOrDefaultAsync(ct);
        return new { VehicleId = vehicleId, LastAt = last?.At, last?.DefectCount, ByMe = last?.DriverId == driver.Id };
    }

    /// <summary>The vehicle's recent checks for the web (Vozila · Detalji).</summary>
    public async Task<IReadOnlyList<VehicleCheckRow>> ForVehicleAsync(Guid vehicleId, int take, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var checks = await db.VehicleChecks.AsNoTracking()
            .Where(x => x.CompanyId == c && x.VehicleId == vehicleId)
            .OrderByDescending(x => x.At)
            .Take(take)
            .ToListAsync(ct);
        var driverIds = checks.Select(x => x.DriverId).Distinct().ToList();
        var names = await db.Drivers.AsNoTracking().Where(x => driverIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        return checks.Select(x => new VehicleCheckRow(
            x.Id, x.At, names.GetValueOrDefault(x.DriverId, "—"), x.DefectCount,
            JsonSerializer.Deserialize<List<VehicleCheckItem>>(x.ItemsJson, Json) ?? [],
            x.Notes, x.OdometerKm, DriverAppService.ProofFileIds(x.PhotoReference))).ToList();
    }

    private static string? Clean(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, 500)];
}
