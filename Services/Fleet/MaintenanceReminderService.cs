using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Fleet;

/// <summary>
/// Reminds of the regular service (W2) every 6 hours: a vehicle whose service is due within
/// 2.000 km / 30 days, or late, gets one "ServiceDue" alert (Upozorenja, Servis). It is not raised
/// again while one is open, snoozed or acknowledged; a service entry in Usklađenost resolves it
/// (ComplianceService).
/// </summary>
public sealed class MaintenanceReminderService(IServiceScopeFactory scopes, ILogger<MaintenanceReminderService> logger) : BackgroundService
{
    public const string AlertType = "ServiceDue";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken).ConfigureAwait(false);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var raised = await RemindAsync(stoppingToken).ConfigureAwait(false);
                if (raised > 0)
                {
                    logger.LogInformation("Service reminders: {Count} vehicles due for service.", raised);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Service reminders failed.");
            }

            await Task.Delay(TimeSpan.FromHours(6), stoppingToken).ConfigureAwait(false);
        }
    }

    public async Task<int> RemindAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
        var raised = 0;

        var companies = await db.Vehicles.Where(x => x.ServiceIntervalKm != null || x.ServiceIntervalMonths != null)
            .Select(x => x.CompanyId).Distinct().ToListAsync(ct);
        foreach (var companyId in companies)
        {
            var due = await MaintenanceQueries.DueAsync(db, companyId, null, ct);
            var waiting = due.Where(x => x.Value.State is ServiceState.Soon or ServiceState.Overdue).Select(x => x.Key).ToList();
            if (waiting.Count == 0) continue;

            var alerted = await db.OperationalAlerts
                .Where(x => x.CompanyId == companyId && x.Type == AlertType && x.Status != "Resolved" && x.VehicleId != null && waiting.Contains(x.VehicleId.Value))
                .Select(x => x.VehicleId!.Value).ToListAsync(ct);
            var vehicles = await db.Vehicles.Where(x => waiting.Contains(x.Id) && !alerted.Contains(x.Id))
                .Select(x => new { x.Id, x.Registration, x.CurrentDriverId }).ToListAsync(ct);
            foreach (var vehicle in vehicles)
            {
                var plan = due[vehicle.Id];
                db.OperationalAlerts.Add(new OperationalAlert
                {
                    Id = Guid.NewGuid(),
                    CompanyId = companyId,
                    Type = AlertType,
                    Severity = plan.State == ServiceState.Overdue ? "Critical" : "Warning",
                    Status = "Open",
                    VehicleId = vehicle.Id,
                    DriverId = vehicle.CurrentDriverId,
                    Message = $"{vehicle.Registration}: redovni servis {plan.Text}.",
                    CreatedAt = DateTimeOffset.UtcNow,
                    Source = "System",
                    MetadataJson = System.Text.Json.JsonSerializer.Serialize(new { plan.DueKm, plan.DueDate, plan.KmLeft, plan.DaysLeft }),
                });
                raised++;
            }
        }

        await db.SaveChangesAsync(ct);
        return raised;
    }
}
