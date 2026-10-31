using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Routing;

namespace ProMapCargo.Api.Services.Ees;

public interface IEesService
{
    /// <summary>Notes the country of a GPS fix for the driver's day (cheap: once per driver, day and country).</summary>
    Task RecordPositionAsync(Guid driverId, double latitude, double longitude, DateTimeOffset timestamp, CancellationToken ct);

    Task<EesDriverReport?> ForDriverAsync(Guid driverId, CancellationToken ct);

    /// <summary>The signed-in driver's own report (phone, driver portal).</summary>
    Task<EesDriverReport?> ForCurrentDriverAsync(CancellationToken ct);

    Task<IReadOnlyList<EesDriverSummary>> CompanyOverviewAsync(CancellationToken ct);

    Task<EesManualStay> AddManualStayAsync(Guid driverId, EesStayInput input, CancellationToken ct);

    Task<bool> DeleteManualStayAsync(Guid stayId, CancellationToken ct);

    /// <summary>Fills driver_country_days from positions recorded before the EES count existed.</summary>
    Task<int> BackfillAsync(CancellationToken ct);
}

public sealed record EesStayInput(DateOnly EnteredOn, DateOnly? ExitedOn, string? Note);

public sealed record EesDriverReport(Guid DriverId, string DriverName, string? CurrentCountry, EesStatus Status, IReadOnlyList<EesManualStay> ManualStays, IReadOnlyList<string> Countries);

public sealed record EesDriverSummary(Guid DriverId, string DriverName, int UsedDays, int RemainingDays, int Score, EesLevel Level, DateOnly? CanStayUntil, bool InSchengenNow);

public sealed class EesService(
    ProMapCargoDbContext db,
    ICurrentUserContext current,
    IEesRepository repository,
    CountryLocator countries) : IEesService
{
    // Days are counted on the local calendar of the region the trucks start from.
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Belgrade");

    // (driver, day, country) already stored with a first fix: later fixes only move last_seen_at,
    // which is written at most every 15 minutes per key instead of on every position.
    private static readonly ConcurrentDictionary<(Guid, DateOnly, string), DateTimeOffset> Recorded = new();

    public async Task RecordPositionAsync(Guid driverId, double latitude, double longitude, DateTimeOffset timestamp, CancellationToken ct)
    {
        var country = countries.CountryAt(new Coordinate(longitude, latitude));
        if (country is null)
        {
            return;
        }

        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timestamp, Zone).DateTime);
        var key = (driverId, day, country);
        if (Recorded.TryGetValue(key, out var written) && timestamp - written < TimeSpan.FromMinutes(15) && timestamp >= written)
        {
            return;
        }

        await repository.RecordAsync(driverId, day, country, timestamp, ct);
        Recorded[key] = timestamp;

        if (Recorded.Count > 50_000)
        {
            Recorded.Clear();
        }
    }

    public async Task<EesDriverReport?> ForCurrentDriverAsync(CancellationToken ct)
    {
        if (current.UserId is not Guid userId)
        {
            return null;
        }

        var driverId = await db.Drivers.AsNoTracking()
            .Where(d => d.UserId == userId)
            .Select(d => (Guid?)d.Id)
            .FirstOrDefaultAsync(ct);
        return driverId is null ? null : await ReportAsync(driverId.Value, ct);
    }

    public async Task<EesDriverReport?> ForDriverAsync(Guid driverId, CancellationToken ct)
    {
        await RequireDriverAccessAsync(driverId, ct);
        return await ReportAsync(driverId, ct);
    }

    public async Task<IReadOnlyList<EesDriverSummary>> CompanyOverviewAsync(CancellationToken ct)
    {
        var companyId = RequireFleetAccess();
        var drivers = await db.Drivers.AsNoTracking()
            .Where(d => d.CompanyId == companyId)
            .OrderBy(d => d.FullName)
            .Select(d => new { d.Id, d.FullName })
            .ToListAsync(ct);

        var result = new List<EesDriverSummary>(drivers.Count);
        foreach (var driver in drivers)
        {
            var report = await ReportAsync(driver.Id, ct);
            var s = report!.Status;
            result.Add(new EesDriverSummary(driver.Id, driver.FullName, s.UsedDays, s.RemainingDays, s.Score, s.Level, s.CanStayUntil, s.InSchengenNow));
        }

        return result.OrderBy(r => r.RemainingDays).ToList();
    }

    public async Task<EesManualStay> AddManualStayAsync(Guid driverId, EesStayInput input, CancellationToken ct)
    {
        var companyId = await RequireDriverAccessAsync(driverId, ct);
        var today = Today();
        if (input.EnteredOn > today || input.ExitedOn > today)
        {
            throw new ArgumentException("Boravak ne može biti u budućnosti.");
        }

        if (input.ExitedOn is { } exited && exited < input.EnteredOn)
        {
            throw new ArgumentException("Datum izlaska je pre datuma ulaska.");
        }

        if (input.EnteredOn < today.AddDays(-EesCalculator.WindowDays))
        {
            throw new ArgumentException("Unose se samo boravci iz poslednjih 180 dana.");
        }

        var stay = new EesManualStay(Guid.NewGuid(), companyId, driverId, input.EnteredOn, input.ExitedOn,
            (input.Note ?? "").Trim(), current.UserId, DateTimeOffset.UtcNow);
        await repository.AddManualStayAsync(stay, ct);
        return stay;
    }

    public async Task<bool> DeleteManualStayAsync(Guid stayId, CancellationToken ct)
    {
        var companyId = current.CompanyId ?? throw new UnauthorizedAccessException("Company context is required.");
        if (await repository.DriverOfStayAsync(companyId, stayId, ct) is not Guid driverId)
        {
            return false;
        }

        await RequireDriverAccessAsync(driverId, ct);
        return await repository.DeleteManualStayAsync(companyId, stayId, ct);
    }

    public async Task<int> BackfillAsync(CancellationToken ct)
    {
        var positions = await repository.UnrecordedPositionsAsync(DateTimeOffset.UtcNow.AddDays(-EesCalculator.WindowDays), ct);
        foreach (var p in positions)
        {
            await RecordPositionAsync(p.DriverId, p.Latitude, p.Longitude, p.Timestamp, ct);
        }

        return positions.Count;
    }

    private async Task<EesDriverReport?> ReportAsync(Guid driverId, CancellationToken ct)
    {
        var driver = await db.Drivers.AsNoTracking()
            .Where(d => d.Id == driverId)
            .Select(d => new { d.Id, d.FullName, d.CurrentCountryCode })
            .FirstOrDefaultAsync(ct);
        if (driver is null)
        {
            return null;
        }

        var today = Today();
        // One extra window back: a gap that started before the window still needs its first day.
        var gps = await repository.CountryDaysAsync(driverId, today.AddDays(-2 * EesCalculator.WindowDays), ct);
        var manual = await repository.ManualStaysAsync(driverId, ct);
        var days = EesCalculator.SchengenDays(gps, manual.Select(m => (m.EnteredOn, m.ExitedOn ?? today)));

        var lastCountry = gps.Count > 0 ? gps.MaxBy(d => d.LastSeenAt)!.CountryCode : driver.CurrentCountryCode;
        var inArea = lastCountry is not null && EesCalculator.SchengenCountries.Contains(lastCountry);
        var status = EesCalculator.Status(days, today, inArea);
        var visited = gps.Where(d => d.Day >= status.WindowStart && EesCalculator.SchengenCountries.Contains(d.CountryCode))
            .Select(d => d.CountryCode)
            .Distinct()
            .Order()
            .ToList();
        return new EesDriverReport(driver.Id, driver.FullName, lastCountry, status, manual, visited);
    }

    /// <summary>A driver sees only himself; fleet roles see the drivers of their company.</summary>
    private async Task<Guid> RequireDriverAccessAsync(Guid driverId, CancellationToken ct)
    {
        var companyId = current.CompanyId ?? throw new UnauthorizedAccessException("Company context is required.");
        var driver = await db.Drivers.AsNoTracking()
            .Where(d => d.Id == driverId && d.CompanyId == companyId)
            .Select(d => new { d.UserId })
            .FirstOrDefaultAsync(ct) ?? throw new KeyNotFoundException("Vozač nije pronađen.");

        if (driver.UserId == current.UserId && current.UserId is not null)
        {
            return companyId;
        }

        RequireFleetAccess();
        return companyId;
    }

    private Guid RequireFleetAccess()
    {
        var companyId = current.CompanyId ?? throw new UnauthorizedAccessException("Company context is required.");
        if (!new[] { "drivers.manage", "dispatch.manage", "trips.manage", "compliance.manage" }.Any(current.Can))
        {
            throw new PermissionDeniedException();
        }

        return companyId;
    }

    private static DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Zone).DateTime);
}
