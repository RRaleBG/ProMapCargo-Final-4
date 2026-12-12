using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Hubs;

namespace ProMapCargo.Api.Services.Mail;

/// <summary>Asks for a sync of one account soon (after saving, sending, moving).</summary>
public interface IMailSyncTrigger
{
    void RequestSync(Guid accountId);
}

/// <summary>
/// Syncs every active mail account every 2 minutes, at most 2 at a time, and right away when a
/// page asks (RequestSync: an account was saved, a mail was sent or moved). After each account
/// the owner's unread total goes to their browsers as "mailUnread" { count }.
/// Mail:Sync:Enabled=false turns it off (the tests remove all background services anyway).
/// </summary>
public sealed class MailSyncService(
    IServiceScopeFactory scopes,
    IHubContext<NavigationHub> hub,
    IConfiguration configuration,
    ILogger<MailSyncService> logger) : BackgroundService, IMailSyncTrigger
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);
    /// <summary>Every 30th round (once an hour) accounts paused after 5 failures are tried again.</summary>
    private const int PausedRetryRounds = 30;
    /// <summary>A server that keeps answering slowly does not hold a slot for longer than this.</summary>
    private static readonly TimeSpan AccountTimeout = TimeSpan.FromMinutes(3);
    private const int Parallel = 2;
    private readonly MailSyncGate gate = new();

    private readonly Channel<Guid> requests = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });
    private readonly SemaphoreSlim slots = new(Parallel, Parallel);

    public bool Enabled => configuration.GetValue("Mail:Sync:Enabled", true);

    /// <summary>Syncs the account soon (within seconds) instead of at the next round.</summary>
    public void RequestSync(Guid accountId) => requests.Writer.TryWrite(accountId);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled)
        {
            logger.LogInformation("Mail sync off (Mail:Sync:Enabled=false).");
            return;
        }

        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken).ConfigureAwait(false); // let the app start first
        await Task.WhenAll(RoundsAsync(stoppingToken), RequestsAsync(stoppingToken)).ConfigureAwait(false);
    }

    private async Task RoundsAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(Interval);
        var round = 0;
        do
        {
            try
            {
                var retryPaused = round++ % PausedRetryRounds == 0;
                List<Guid> ids;
                await using (var scope = scopes.CreateAsyncScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
                    ids = await db.MailAccounts.AsNoTracking()
                        .Where(x => x.IsActive && (retryPaused || x.FailureCount < MailSyncer.MaxFailures))
                        .OrderBy(x => x.LastSyncAt)
                        .Select(x => x.Id)
                        .ToListAsync(ct).ConfigureAwait(false);
                }

                await Task.WhenAll(ids.Select(id => SyncOneAsync(id, ct, retryPaused))).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Mail sync round failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
    }

    private async Task RequestsAsync(CancellationToken ct)
    {
        await foreach (var id in requests.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            _ = SyncOneAsync(id, ct);
        }
    }

    private async Task SyncOneAsync(Guid accountId, CancellationToken ct, bool retryPaused = false)
    {
        if (!gate.TryEnter(accountId))
        {
            return; // syncing now; the gate runs it once more afterwards
        }

        try
        {
            do
            {
                await SyncSlotAsync(accountId, retryPaused, ct).ConfigureAwait(false);
                retryPaused = false;
            }
            while (gate.Exit(accountId) && gate.TryEnter(accountId));
        }
        catch (OperationCanceledException)
        {
            gate.Exit(accountId);
        }
    }

    private async Task SyncSlotAsync(Guid accountId, bool retryPaused, CancellationToken stoppingToken)
    {
        await slots.WaitAsync(stoppingToken).ConfigureAwait(false);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        limit.CancelAfter(AccountTimeout);
        var ct = limit.Token;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
            var syncer = scope.ServiceProvider.GetRequiredService<MailSyncer>();
            await syncer.SyncAccountAsync(accountId, ct, retryPaused).ConfigureAwait(false);

            var userId = await db.MailAccounts.AsNoTracking().Where(x => x.Id == accountId).Select(x => x.UserId).FirstOrDefaultAsync(ct).ConfigureAwait(false);
            if (userId != Guid.Empty)
            {
                var count = await MailUnread.CountAsync(db, userId, ct).ConfigureAwait(false);
                await hub.Clients.Group(NavigationHub.UserGroup(userId)).SendAsync("mailUnread", new { count }, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Mail sync of account {AccountId} failed.", accountId);
        }
        finally
        {
            slots.Release();
        }
    }
}
