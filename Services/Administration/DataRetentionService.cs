using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;

namespace ProMapCargo.Api.Services.Administration;

/// <summary>
/// Keeps the two tables that grow by themselves from growing without end (C4), once a day:
/// - GPS positions (iTrack every 15 s + phones) older than Retention:PositionDays (180);
/// - sign-in / sign-out records of the audit log (every web and phone connection) older than
///   Retention:PresenceDays (90). Changes (vehicles, orders, costs, roles) are kept;
/// - iTrack fuel samples older than Retention:FuelDays (365).
/// Deleted in batches so the table is never locked for long.
/// </summary>
public sealed class DataRetentionService(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<DataRetentionService> logger) : BackgroundService
{
    private const int BatchSize = 20_000;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken).ConfigureAwait(false);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var (positions, presence, fuel) = await CleanAsync(stoppingToken).ConfigureAwait(false);
                if (positions + presence + fuel > 0)
                {
                    logger.LogInformation("Retention: removed {Positions} old GPS positions, {Presence} old sign-in records and {Fuel} old fuel samples.", positions, presence, fuel);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Retention clean-up failed.");
            }

            await Task.Delay(TimeSpan.FromDays(1), stoppingToken).ConfigureAwait(false);
        }
    }

    public async Task<(int Positions, int Presence, int Fuel)> CleanAsync(CancellationToken ct)
    {
        var positionDays = Math.Max(30, configuration.GetValue("Retention:PositionDays", 180));
        var presenceDays = Math.Max(7, configuration.GetValue("Retention:PresenceDays", 90));
        var positionsBefore = DateTimeOffset.UtcNow.AddDays(-positionDays);
        var presenceBefore = DateTimeOffset.UtcNow.AddDays(-presenceDays);

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();

        var positions = 0;
        int batch;
        do
        {
            var ids = db.VehiclePositionEvents.Where(x => x.Timestamp < positionsBefore).OrderBy(x => x.Timestamp).Select(x => x.Id).Take(BatchSize);
            batch = await db.VehiclePositionEvents.Where(x => ids.Contains(x.Id)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
            positions += batch;
        }
        while (batch == BatchSize && !ct.IsCancellationRequested);

        var presence = await db.AuditLogs
            .Where(x => x.Action.StartsWith("Presence.") && x.CreatedAt < presenceBefore)
            .ExecuteDeleteAsync(ct)
            .ConfigureAwait(false);

        var fuelBefore = DateTimeOffset.UtcNow.AddDays(-Math.Max(90, configuration.GetValue("Retention:FuelDays", 365)));
        var fuel = await db.VehicleFuelSamples.Where(x => x.At < fuelBefore).ExecuteDeleteAsync(ct).ConfigureAwait(false);

        return (positions, presence, fuel);
    }
}
