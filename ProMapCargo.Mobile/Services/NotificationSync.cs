using System.Text.Json;
using System.Text.Json.Serialization;

namespace ProMapCargo.Mobile.Services;

/// <summary>GET api/mobile/notifications: what is new for the signed-in user.</summary>
public sealed record UserNotificationFeed(
    [property: JsonPropertyName("now")] DateTimeOffset Now,
    [property: JsonPropertyName("items")] IReadOnlyList<UserNotification>? Items);

public sealed record UserNotification(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("at")] DateTimeOffset At);

/// <summary>
/// Asks the server what is new for the signed-in user (a trip or route for a driver; alerts,
/// drivers' messages, costs to approve, accounts to approve for those in charge of them) and
/// shows each as a phone notification. It runs in the background every 15 minutes, also while
/// the app is closed (NotificationSyncWorker), and when the app comes to the front.
/// There is no push service behind it: the phone asks, so a notification can be up to about
/// 15 minutes late, more when Android is saving battery.
/// </summary>
public sealed class NotificationSync(ApiClient apiClient, MobileSessionService session)
{
    private const string AfterKey = "notify.after";
    private const string ShownKey = "notify.shown";
    private const int RememberShown = 200;
    private readonly SemaphoreSlim gate = new(1, 1);

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (!await gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            if (!await session.RestoreAsync(cancellationToken).ConfigureAwait(false))
            {
                return;
            }

            // First run on this phone: start from now instead of announcing the last day at once.
            var saved = Preferences.Default.Get(AfterKey, string.Empty);
            if (!DateTimeOffset.TryParse(saved, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var after))
            {
                Preferences.Default.Set(AfterKey, DateTimeOffset.UtcNow.ToString("O"));
                return;
            }

            var feed = await apiClient.GetNotificationsAsync(after, cancellationToken).ConfigureAwait(false);
            if (feed is null)
            {
                return;
            }

            var shown = LoadShown();
            foreach (var item in feed.Items ?? [])
            {
                // A message is shown live by the chat while the app is in front.
                if (shown.Contains(item.Id) || (item.Kind == "message" && AppLifecycle.InForeground))
                {
                    continue;
                }

                LocalNotifications.Show(StableId(item.Id), item.Title, item.Text, item.Kind switch
                {
                    "message" => "promap-messages",
                    "alert" => "promap-alerts",
                    _ => "promap-tasks",
                });
                shown.Add(item.Id);
            }

            SaveShown(shown);
            Preferences.Default.Set(AfterKey, feed.Now.ToString("O"));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            // No signal, no server, or an account without the right to anything: next time.
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>After sign-out or another account: the next run starts from now.</summary>
    public static void Reset()
    {
        Preferences.Default.Remove(AfterKey);
        Preferences.Default.Remove(ShownKey);
    }

    private static List<string> LoadShown()
    {
        try
        {
            return JsonSerializer.Deserialize<List<string>>(Preferences.Default.Get(ShownKey, "[]")) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static void SaveShown(List<string> shown)
        => Preferences.Default.Set(ShownKey, JsonSerializer.Serialize(shown.Skip(Math.Max(0, shown.Count - RememberShown))));

    // The same item always gets the same notification id (so it is not shown twice), kept
    // away from the fixed ids the app uses elsewhere (below 100 000).
    private static int StableId(string id)
    {
        unchecked
        {
            var hash = 17;
            foreach (var c in id)
            {
                hash = hash * 31 + c;
            }

            return 100_000 + Math.Abs(hash % 1_000_000_000);
        }
    }
}
