using System.Net;
using System.Text.Json;

namespace ProMapCargo.Mobile.Services;

/// <summary>A pre-trip check as the driver made it.</summary>
public sealed record VehicleCheckDraft(string ItemsJson, string? Notes, int? OdometerKm, IReadOnlyList<byte[]> Photos, DateTimeOffset At);

/// <summary>
/// Pre-trip checks waiting for a connection (a yard without signal): each is a folder (photos,
/// meta.json written last), sent with its own time when the connection is back. Dropped only
/// when the server refuses it, like DeliveryProofQueue. The day of the last check is kept, so
/// "Započni turu" asks for a check once a day.
/// </summary>
public sealed class VehicleCheckQueue
{
    private const string LastCheckKey = "vehicle_check.last_day";
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);
    private readonly ApiClient apiClient;
    private readonly MobileSessionService session;
    private readonly IMobileNotifier notifier;
    private readonly string folder = Path.Combine(FileSystem.AppDataDirectory, "vehicle-check-queue");
    private DateTimeOffset retryAfter = DateTimeOffset.MinValue;
    private int flushing;

    private sealed record Meta(string ItemsJson, string? Notes, int? OdometerKm, DateTimeOffset At, int Photos, Guid UserId);

    public VehicleCheckQueue(ApiClient apiClient, MobileSessionService session, IMobileNotifier notifier)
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

    /// <summary>The driver checked the vehicle today (on this phone).</summary>
    public bool CheckedToday => Preferences.Default.Get(LastCheckKey, string.Empty) == Today();

    /// <summary>Sends now; without a connection it is kept and sent later. True when sent.</summary>
    public async Task<bool> SubmitAsync(VehicleCheckDraft draft, CancellationToken cancellationToken)
    {
        Preferences.Default.Set(LastCheckKey, Today());
        try
        {
            await apiClient.SendVehicleCheckAsync(draft.ItemsJson, draft.Notes, draft.OdometerKm, draft.Photos, draft.At, cancellationToken).ConfigureAwait(false);
            _ = FlushAsync();
            return true;
        }
        catch (Exception ex) when (IsConnectionProblem(ex))
        {
            Save(draft);
            return false;
        }
    }

    public async Task FlushAsync()
    {
        if (DateTimeOffset.UtcNow < retryAfter || !session.IsSignedIn || !Directory.Exists(folder) ||
            Interlocked.Exchange(ref flushing, 1) == 1)
        {
            return;
        }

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
                    continue;
                }

                try
                {
                    using var timeout = new CancellationTokenSource(ApiClient.UploadTimeout);
                    await apiClient.SendVehicleCheckAsync(draft.ItemsJson, draft.Notes, draft.OdometerKm, draft.Photos, draft.At, timeout.Token).ConfigureAwait(false);
                    Delete(directory);
                    await notifier.ShowSuccessAsync("Sačuvana provera vozila je poslata.").ConfigureAwait(false);
                }
                catch (Exception ex) when (IsConnectionProblem(ex))
                {
                    retryAfter = DateTimeOffset.UtcNow + RetryDelay;
                    break;
                }
                catch (Exception)
                {
                    Delete(directory);
                    await notifier.ShowWarningAsync("Proveru vozila server nije prihvatio i uklonjena je.").ConfigureAwait(false);
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref flushing, 0);
        }
    }

    private static string Today() => DateTime.Now.ToString("yyyy-MM-dd");

    private static bool IsConnectionProblem(Exception ex)
        => ex is OperationCanceledException ||
           ex is HttpRequestException { StatusCode: null or HttpStatusCode.RequestTimeout or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } ||
           ex is HttpRequestException { StatusCode: >= HttpStatusCode.InternalServerError };

    private void Save(VehicleCheckDraft draft)
    {
        var directory = Path.Combine(folder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        for (var i = 0; i < draft.Photos.Count; i++)
        {
            AtomicFile.WriteAllBytes(Path.Combine(directory, $"photo-{i + 1}.jpg"), draft.Photos[i]);
        }

        var meta = new Meta(draft.ItemsJson, draft.Notes, draft.OdometerKm, draft.At, draft.Photos.Count, session.CurrentSession?.User.Id ?? Guid.Empty);
        AtomicFile.WriteAllText(Path.Combine(directory, "meta.json"), JsonSerializer.Serialize(meta));
    }

    private static (Meta Meta, VehicleCheckDraft Draft)? Load(string directory)
    {
        try
        {
            var metaPath = Path.Combine(directory, "meta.json");
            if (!File.Exists(metaPath) || JsonSerializer.Deserialize<Meta>(File.ReadAllText(metaPath)) is not { } meta)
            {
                return null;
            }

            var photos = Enumerable.Range(1, meta.Photos).Select(i => File.ReadAllBytes(Path.Combine(directory, $"photo-{i}.jpg"))).ToList();
            return (meta, new VehicleCheckDraft(meta.ItemsJson, meta.Notes, meta.OdometerKm, photos, meta.At));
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
