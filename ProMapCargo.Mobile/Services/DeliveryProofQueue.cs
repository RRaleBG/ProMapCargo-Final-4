using System.Net;
using System.Text.Json;

namespace ProMapCargo.Mobile.Services;

/// <summary>A proof of delivery as the driver made it: photos (JPEG), signature (PNG), recipient, note, time.</summary>
public sealed record DeliveryProofDraft(Guid StopId, string StopTitle, IReadOnlyList<byte[]> Photos, byte[]? SignaturePng, string? RecipientName, string? Notes, DateTimeOffset At);

/// <summary>
/// Proofs of delivery waiting for a connection: unloading is often where there is no signal.
/// Each proof is a folder (photos, signature, meta.json written last) and is sent with its own
/// time when the connection is back, like expenses (ExpenseQueue). Dropped only when the server
/// refuses it (400/404/409/422), never on 401/403/429/5xx or without signal.
/// </summary>
public sealed class DeliveryProofQueue
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);
    private readonly ApiClient apiClient;
    private readonly MobileSessionService session;
    private readonly IMobileNotifier notifier;
    private readonly string folder = Path.Combine(FileSystem.AppDataDirectory, "proof-queue");
    private DateTimeOffset retryAfter = DateTimeOffset.MinValue;
    private int flushing;

    private sealed record Meta(Guid StopId, string StopTitle, string? RecipientName, string? Notes, DateTimeOffset At, int Photos, bool Signed, Guid UserId);

    public DeliveryProofQueue(ApiClient apiClient, MobileSessionService session, IMobileNotifier notifier)
    {
        this.apiClient = apiClient;
        this.session = session;
        this.notifier = notifier;
        Connectivity.Current.ConnectivityChanged += (_, e) =>
        {
            if (e.NetworkAccess == NetworkAccess.Internet)
            {
                retryAfter = DateTimeOffset.MinValue;
                _ = FlushAsync();
            }
        };
    }

    public int PendingCount => Directory.Exists(folder) ? Directory.GetDirectories(folder).Count(d => File.Exists(Path.Combine(d, "meta.json"))) : 0;

    /// <summary>Sends the proof now; without a connection it is kept and sent later. True when sent.</summary>
    public async Task<bool> SubmitAsync(DeliveryProofDraft draft, CancellationToken cancellationToken)
    {
        try
        {
            await apiClient.SendDeliveryProofAsync(draft.StopId, draft.Photos, draft.SignaturePng, draft.RecipientName, draft.At, cancellationToken, draft.Notes).ConfigureAwait(false);
            _ = FlushAsync();
            return true;
        }
        catch (Exception ex) when (IsConnectionProblem(ex))
        {
            Save(draft);
            return false;
        }
    }

    /// <summary>Sends what is waiting, oldest first; stops at the first connection problem.</summary>
    public async Task FlushAsync()
    {
        if (DateTimeOffset.UtcNow < retryAfter || !session.IsSignedIn || !Directory.Exists(folder) ||
            Interlocked.Exchange(ref flushing, 1) == 1)
        {
            return;
        }

        var sent = 0;
        try
        {
            foreach (var directory in Directory.GetDirectories(folder).OrderBy(Directory.GetCreationTimeUtc))
            {
                if (Load(directory) is not { } loaded)
                {
                    Delete(directory);
                    continue;
                }

                var (meta, draft) = loaded;
                if (meta.UserId != session.CurrentSession?.User.Id)
                {
                    continue; // another driver's proof on this phone
                }

                try
                {
                    using var timeout = new CancellationTokenSource(ApiClient.UploadTimeout);
                    await apiClient.SendDeliveryProofAsync(draft.StopId, draft.Photos, draft.SignaturePng, draft.RecipientName, draft.At, timeout.Token, draft.Notes).ConfigureAwait(false);
                    Delete(directory);
                    sent++;
                }
                catch (Exception ex) when (IsConnectionProblem(ex))
                {
                    retryAfter = DateTimeOffset.UtcNow + RetryDelay;
                    break;
                }
                catch (Exception)
                {
                    Delete(directory);
                    await notifier.ShowWarningAsync($"Dokaz isporuke za „{meta.StopTitle}“ server nije prihvatio i uklonjen je.").ConfigureAwait(false);
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref flushing, 0);
        }

        if (sent > 0)
        {
            await notifier.ShowSuccessAsync(sent == 1 ? "Sačuvan dokaz isporuke je poslat." : $"Poslato sačuvanih dokaza isporuke: {sent}.").ConfigureAwait(false);
        }
    }

    private static bool IsConnectionProblem(Exception ex)
        => ex is OperationCanceledException ||
           ex is HttpRequestException { StatusCode: null or HttpStatusCode.RequestTimeout or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } ||
           ex is HttpRequestException { StatusCode: >= HttpStatusCode.InternalServerError };

    private void Save(DeliveryProofDraft draft)
    {
        var directory = Path.Combine(folder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        for (var i = 0; i < draft.Photos.Count; i++)
        {
            AtomicFile.WriteAllBytes(Path.Combine(directory, $"photo-{i + 1}.jpg"), draft.Photos[i]);
        }

        if (draft.SignaturePng is { Length: > 0 } signature)
        {
            AtomicFile.WriteAllBytes(Path.Combine(directory, "signature.png"), signature);
        }

        // Written last: the folder counts as a queued proof only with its meta.json.
        var meta = new Meta(draft.StopId, draft.StopTitle, draft.RecipientName, draft.Notes, draft.At, draft.Photos.Count, draft.SignaturePng is { Length: > 0 }, session.CurrentSession?.User.Id ?? Guid.Empty);
        AtomicFile.WriteAllText(Path.Combine(directory, "meta.json"), JsonSerializer.Serialize(meta));
    }

    private static (Meta Meta, DeliveryProofDraft Draft)? Load(string directory)
    {
        try
        {
            var metaPath = Path.Combine(directory, "meta.json");
            if (!File.Exists(metaPath) || JsonSerializer.Deserialize<Meta>(File.ReadAllText(metaPath)) is not { } meta)
            {
                return null;
            }

            var photos = Enumerable.Range(1, meta.Photos).Select(i => File.ReadAllBytes(Path.Combine(directory, $"photo-{i}.jpg"))).ToList();
            var signaturePath = Path.Combine(directory, "signature.png");
            var signature = meta.Signed && File.Exists(signaturePath) ? File.ReadAllBytes(signaturePath) : null;
            return (meta, new DeliveryProofDraft(meta.StopId, meta.StopTitle, photos, signature, meta.RecipientName, meta.Notes, meta.At));
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void Delete(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception)
        {
        }
    }
}
