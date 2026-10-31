namespace ProMapCargo.Api.Services.Ees;

/// <summary>
/// After start-up, counts the positions of the last 180 days that were recorded before the
/// EES count existed (or while it failed), so every driver's 90/180 status is complete.
/// Idempotent: days already known are only widened.
/// </summary>
public sealed class EesBackfillService(IServiceScopeFactory scopes, ILogger<EesBackfillService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken); // after the routing warm-up starts

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var count = await scope.ServiceProvider.GetRequiredService<IEesService>().BackfillAsync(stoppingToken);
            logger.LogInformation("EES backfill: {Count} position samples counted.", count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "EES backfill failed.");
        }
    }
}
