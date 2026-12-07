using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Fleet;

/// <summary>The next regular service of the company's vehicles, from their service entries (MaintenancePlan).</summary>
public static class MaintenanceQueries
{
    private static readonly VehicleLogKind[] ServiceKinds = [VehicleLogKind.ServiceMinor, VehicleLogKind.ServiceMajor];

    public static async Task<Dictionary<Guid, ServiceDue>> DueAsync(ProMapCargoDbContext db, Guid companyId, Guid? vehicleId, CancellationToken ct)
    {
        var vehicles = await db.Vehicles.AsNoTracking()
            .Where(x => x.CompanyId == companyId && (vehicleId == null || x.Id == vehicleId) && (x.ServiceIntervalKm != null || x.ServiceIntervalMonths != null))
            .Select(x => new { x.Id, x.ServiceIntervalKm, x.ServiceIntervalMonths, x.OdometerKm, x.CreatedAt })
            .ToListAsync(ct);
        if (vehicles.Count == 0)
        {
            return [];
        }

        var ids = vehicles.Select(x => x.Id).ToList();
        var services = await db.VehicleLogEntries.AsNoTracking()
            .Where(x => x.CompanyId == companyId && ids.Contains(x.VehicleId) && ServiceKinds.Contains(x.Kind) && x.Status == VehicleLogStatus.Completed)
            .Select(x => new { x.VehicleId, x.OccurredAt, x.OdometerKm })
            .ToListAsync(ct);

        var today = DateOnly.FromDateTime(DisplayFormat.Local(DateTimeOffset.UtcNow).DateTime);
        return vehicles.ToDictionary(v => v.Id, v =>
        {
            var mine = services.Where(s => s.VehicleId == v.Id).ToList();
            var lastDate = mine.Count == 0 ? (DateOnly?)null : DateOnly.FromDateTime(DisplayFormat.Local(mine.Max(s => s.OccurredAt)).DateTime);
            var lastKm = mine.Where(s => s.OdometerKm != null).OrderByDescending(s => s.OccurredAt).Select(s => s.OdometerKm).FirstOrDefault();
            return MaintenancePlan.Next(v.ServiceIntervalKm, v.ServiceIntervalMonths, v.OdometerKm, today, lastDate, lastKm,
                DateOnly.FromDateTime(DisplayFormat.Local(v.CreatedAt).DateTime));
        });
    }
}
