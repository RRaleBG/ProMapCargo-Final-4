using System.Net;
using System.Text.Json;
using ProMapCargo.Mobile.Models;

namespace ProMapCargo.Mobile.Services;

/// <summary>
/// "Stigao sam" and "Završi stanicu" without signal: the action is kept on the phone with the
/// time it happened and sent, in order, when the connection is back (the server records that
/// time, not the time it arrived). Meanwhile the trip on the phone already shows it done.
/// </summary>
public sealed class StopActionQueue
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    private readonly ApiClient apiClient;
    private readonly MobileSessionService session;
    private readonly IMobileNotifier notifier;
    private readonly string path = Path.Combine(FileSystem.AppDataDirectory, "stop-actions.json");
    private readonly object sync = new();
    private List<Pending> queue;
    private DateTimeOffset retryAfter = DateTimeOffset.MinValue;
    private int flushing;

    public sealed record Pending(Guid StopId, bool Arrive, DateTimeOffset At, Guid UserId);

    public StopActionQueue(ApiClient apiClient, MobileSessionService session, IMobileNotifier notifier)
    {
        this.apiClient = apiClient;
        this.session = session;
        this.notifier = notifier;
        queue = Load();
        Connectivity.Current.ConnectivityChanged += (_, e) =>
        {
            if (e.NetworkAccess == NetworkAccess.Internet)
            {
                retryAfter = DateTimeOffset.MinValue;
                _ = FlushAsync();
            }
        };
    }

    /// <summary>Waiting actions were sent (the home screen reloads the trip).</summary>
    public event EventHandler? Sent;

    public int PendingCount
    {
        get
        {
            lock (sync)
            {
                return queue.Count(item => item.UserId == session.CurrentSession?.User.Id);
            }
        }
    }

    /// <summary>Sends the action now; without a connection it is kept. True when the server has it.</summary>
    public async Task<bool> SendOrQueueAsync(Guid stopId, bool arrive, CancellationToken cancellationToken)
    {
        var at = DateTimeOffset.UtcNow;
        // Earlier actions first: a completion must not reach the server before its arrival.
        if (PendingCount == 0)
        {
            try
            {
                await SendAsync(stopId, arrive, null, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (Exception ex) when (IsConnectionProblem(ex))
            {
            }
        }

        lock (sync)
        {
            queue.Add(new Pending(stopId, arrive, at, session.CurrentSession?.User.Id ?? Guid.Empty));
            Save();
        }

        _ = FlushAsync();
        return false;
    }

    /// <summary>The trip as the server will have it once the waiting actions are sent.</summary>
    public DriverPortal? Apply(DriverPortal? portal)
    {
        if (portal?.Stops is not { Count: > 0 } stops)
        {
            return portal;
        }

        List<Pending> pending;
        lock (sync)
        {
            pending = queue.Where(item => item.UserId == session.CurrentSession?.User.Id).ToList();
        }

        if (pending.Count == 0)
        {
            return portal;
        }

        var updated = stops.Select(stop =>
        {
            foreach (var action in pending.Where(item => item.StopId == stop.Id))
            {
                stop = action.Arrive
                    ? stop.Status == "Planned" ? stop with { Status = "Arrived", ArrivedAt = action.At } : stop
                    : stop.Status is "Planned" or "Arrived" or "InService" ? stop with { Status = "Completed", CompletedAt = action.At } : stop;
            }

            return stop;
        }).ToList();

        var next = updated.OrderBy(stop => stop.Sequence).FirstOrDefault(stop => stop.Status is not ("Completed" or "Skipped"));
        return portal with { Stops = updated, NextStopId = next?.Id };
    }

    public async Task FlushAsync()
    {
        if (DateTimeOffset.UtcNow < retryAfter || !session.IsSignedIn || Interlocked.Exchange(ref flushing, 1) == 1)
        {
            return;
        }

        var sent = 0;
        try
        {
            while (true)
            {
                Pending next;
                lock (sync)
                {
                    var own = queue.FirstOrDefault(item => item.UserId == session.CurrentSession?.User.Id);
                    if (own is null)
                    {
                        break;
                    }

                    next = own;
                }

                try
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                    await SendAsync(next.StopId, next.Arrive, next.At, timeout.Token).ConfigureAwait(false);
                    sent++;
                    Drop(next);
                }
                catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
                {
                    // Already recorded (on the web, by the arrival monitor) or no longer on the trip.
                    Drop(next);
                }
                catch (Exception ex) when (IsConnectionProblem(ex))
                {
                    retryAfter = DateTimeOffset.UtcNow + RetryDelay;
                    break;
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref flushing, 0);
        }

        if (sent > 0)
        {
            await notifier.ShowSuccessAsync(sent == 1 ? "Sačuvana radnja na stanici je poslata dispečeru." : $"Poslato sačuvanih radnji na stanicama: {sent}.").ConfigureAwait(false);
            Sent?.Invoke(this, EventArgs.Empty);
        }
    }

    private Task SendAsync(Guid stopId, bool arrive, DateTimeOffset? at, CancellationToken cancellationToken)
        => arrive
            ? apiClient.ArriveAtStopAsync(stopId, cancellationToken, at)
            : apiClient.CompleteStopAsync(stopId, cancellationToken, at);

    // Kept: no connection, the session must be renewed, too many requests, a server error.
    private static bool IsConnectionProblem(Exception ex)
        => ex is OperationCanceledException ||
           ex is HttpRequestException { StatusCode: null or HttpStatusCode.RequestTimeout or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } ||
           ex is HttpRequestException { StatusCode: >= HttpStatusCode.InternalServerError };

    private void Drop(Pending item)
    {
        lock (sync)
        {
            queue.Remove(item);
            Save();
        }
    }

    private List<Pending> Load()
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<List<Pending>>(File.ReadAllText(path)) ?? [] : [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    // Called under the lock.
    private void Save()
    {
        try
        {
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(queue));
        }
        catch (Exception)
        {
            // Only the offline copy is lost; the queue in memory is still sent.
        }
    }
}
