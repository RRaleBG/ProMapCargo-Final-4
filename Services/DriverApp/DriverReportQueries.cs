using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Finance;

namespace ProMapCargo.Api.Services.DriverApp;

public sealed record DriverReportRow(
    DateTimeOffset CreatedAt,
    string Kind,
    string Title,
    string Driver,
    string Vehicle,
    string Details,
    string Status,
    string StatusCss,
    string Url);

/// <summary>Recent reports sent from the driver app, shown in Moderation and Alerts as activity.</summary>
public sealed class DriverReportQueries(ProMapCargoDbContext db, ICurrentUserContext current)
{
    public async Task<IReadOnlyList<DriverReportRow>> LatestAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId) return [];

        var checks = await db.VehicleChecks.AsNoTracking()
            .Where(x => x.CompanyId == companyId)
            .OrderByDescending(x => x.At)
            .Take(250)
            .ToListAsync(ct);
        var costs = await db.TransportCosts.AsNoTracking()
            .Where(x => x.CompanyId == companyId)
            .OrderByDescending(x => x.CreatedAt)
            .Take(250)
            .ToListAsync(ct);

        var vehicleIds = checks.Select(x => x.VehicleId).Concat(costs.Where(x => x.VehicleId != null).Select(x => x.VehicleId!.Value)).Distinct().ToList();
        var driverIds = checks.Select(x => x.DriverId).Concat(costs.Where(x => x.DriverId != null).Select(x => x.DriverId!.Value)).Distinct().ToList();
        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == companyId && vehicleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Registration, ct);
        var drivers = await db.Drivers.AsNoTracking().Where(x => x.CompanyId == companyId && driverIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.FullName, ct);

        var checkReports = checks.Select(check =>
        {
            var hasDefects = check.DefectCount > 0;
            var details = string.Join(" · ", new[]
            {
                hasDefects ? $"Prijavljenih problema: {check.DefectCount}" : "Bez prijavljenih problema",
                check.OdometerKm is { } km ? DisplayFormat.Number((decimal)km, 0, "km") : null,
                string.IsNullOrWhiteSpace(check.Notes) ? null : check.Notes.Trim(),
            }.Where(x => !string.IsNullOrWhiteSpace(x)));
            return new DriverReportRow(
                check.At,
                "Provera vozila",
                hasDefects ? "Provera pre polaska — prijavljen problem" : "Provera pre polaska",
                drivers.GetValueOrDefault(check.DriverId, "—"),
                vehicles.GetValueOrDefault(check.VehicleId, "—"),
                details,
                hasDefects ? "Problem" : "U redu",
                hasDefects ? "pm-status--cancelled" : "pm-status--active",
                $"/vehicles/details/{check.VehicleId}#vehicleChecks");
        });

        var expenseReports = costs.Select(cost =>
        {
            var (status, css) = CostLabels.Status(cost.Status.ToString());
            var details = string.Join(" · ", new[]
            {
                DisplayFormat.Number(cost.Amount, 2, cost.Currency),
                string.IsNullOrWhiteSpace(cost.Location) ? null : cost.Location.Trim(),
                string.IsNullOrWhiteSpace(cost.Notes) ? null : cost.Notes.Trim(),
            }.Where(x => !string.IsNullOrWhiteSpace(x)));
            return new DriverReportRow(
                cost.IncurredAt ?? cost.CreatedAt,
                "Trošak",
                CostLabels.Category(cost.Category.ToString()),
                cost.DriverId is { } driverId ? drivers.GetValueOrDefault(driverId, "—") : "—",
                cost.VehicleId is { } vehicleId ? vehicles.GetValueOrDefault(vehicleId, "—") : "—",
                details,
                status,
                css,
                "/finance");
        });

        return checkReports.Concat(expenseReports)
            .OrderByDescending(report => report.CreatedAt)
            .Take(500)
            .ToList();
    }
}
