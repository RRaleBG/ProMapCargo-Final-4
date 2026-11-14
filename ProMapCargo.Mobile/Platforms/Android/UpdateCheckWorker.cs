using System.Text.Json;
using Android.App;
using Android.Content;
using Android.Graphics;
using AndroidX.Core.App;
using AndroidX.Work;

namespace ProMapCargo.Mobile;

/// <summary>
/// Looks for a newer app on the company server every few hours, also when the app is closed
/// (Android WorkManager). A newer version shows a notification at the top of the phone with
/// the app icon; a tap opens the app, which offers "Ažuriraj" right away (AppUpdateService).
/// Each version is announced once.
/// </summary>
public sealed class UpdateCheckWorker(Context context, WorkerParameters parameters) : Worker(context, parameters)
{
    private const string UniqueName = "promap-update-check";
    private const string ServerKey = "mobile_api_base_url_v1";
    private const string NotifiedKey = "update.notified_version";
    private const string Channel = "promap-updates";
    private const int NotificationId = 7001;

    /// <summary>Schedules the check (once; kept across restarts and app updates).</summary>
    public static void Schedule(Context context)
    {
        try
        {
            var constraints = new Constraints.Builder()
                .SetRequiredNetworkType(NetworkType.Connected!)
                .Build();
            var request = new PeriodicWorkRequest.Builder(Java.Lang.Class.FromType(typeof(UpdateCheckWorker)), 3, Java.Util.Concurrent.TimeUnit.Hours!)
                .SetConstraints(constraints)
                .Build();
            WorkManager.GetInstance(context).EnqueueUniquePeriodicWork(UniqueName, ExistingPeriodicWorkPolicy.Keep!, (PeriodicWorkRequest)request);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Update check not scheduled: {ex.Message}");
        }
    }

    public override Result DoWork()
    {
        try
        {
            // The saved address, else the app's default (most phones never change it, so the
            // check used to stop here and never announced an update).
            var server = Preferences.Default.Get(ServerKey, string.Empty);
            if (string.IsNullOrWhiteSpace(server))
            {
                server = IPlatformApplication.Current?.Services.GetService<Services.MobileServerEndpointService>()?.CurrentApiBaseUrl ?? string.Empty;
            }

            if (!Uri.TryCreate(server, UriKind.Absolute, out var baseUri))
            {
                return Result.InvokeSuccess()!;
            }

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            using var response = http.GetAsync(new Uri(baseUri, "api/mobile/app/latest")).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                return Result.InvokeSuccess()!;
            }

            using var json = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            var root = json.RootElement;
            var versionCode = root.TryGetProperty("versionCode", out var code) && code.ValueKind == JsonValueKind.Number ? code.GetInt32() : 0;
            var versionName = root.TryGetProperty("versionName", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() : null;
            var notes = root.TryGetProperty("notes", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;

            if (versionCode <= InstalledVersionCode() || Preferences.Default.Get(NotifiedKey, 0) >= versionCode)
            {
                return Result.InvokeSuccess()!;
            }

            // Notifications switched off: not marked as announced, so it shows once they are on.
            if (NotificationManagerCompat.From(ApplicationContext!)?.AreNotificationsEnabled() != true)
            {
                return Result.InvokeSuccess()!;
            }

            Notify(versionName ?? versionCode.ToString(System.Globalization.CultureInfo.InvariantCulture), notes);
            Preferences.Default.Set(NotifiedKey, versionCode);
            return Result.InvokeSuccess()!;
        }
        catch (Exception)
        {
            // No server or no signal: WorkManager runs it again later.
            return Result.InvokeRetry()!;
        }
    }

    private long InstalledVersionCode()
    {
        var info = ApplicationContext!.PackageManager!.GetPackageInfo(ApplicationContext.PackageName!, 0)!;
        return OperatingSystem.IsAndroidVersionAtLeast(28) ? info.LongVersionCode : info.VersionCode;
    }

    private void Notify(string version, string? notes)
    {
        var context = ApplicationContext!;
        if (context.GetSystemService(Context.NotificationService) is not NotificationManager manager)
        {
            return;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(26) && manager.GetNotificationChannel(Channel) is null)
        {
            manager.CreateNotificationChannel(new NotificationChannel(Channel, "Ažuriranja aplikacije", NotificationImportance.High));
        }

        var open = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName ?? string.Empty);
        var flags = OperatingSystem.IsAndroidVersionAtLeast(23)
            ? PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent
            : PendingIntentFlags.UpdateCurrent;
        var pending = open is null ? null : PendingIntent.GetActivity(context, NotificationId, open, flags);
        var text = string.IsNullOrWhiteSpace(notes) ? "Dodirnite za ažuriranje aplikacije." : notes;

        var builder = new NotificationCompat.Builder(context, Channel)
            .SetSmallIcon(Resource.Drawable.ic_stat_tracking)!
            .SetContentTitle($"ProMap Cargo: nova verzija {version}")!
            .SetContentText(text)!
            .SetStyle(new NotificationCompat.BigTextStyle().BigText(text))!
            .SetColor(unchecked((int)0xFF10B981))!
            .SetPriority(NotificationCompat.PriorityHigh)!
            .SetAutoCancel(true)!
            .SetContentIntent(pending)!;

        // The app icon next to the text (the small icon in the status bar must be one colour).
        if (BitmapFactory.DecodeResource(context.Resources, Resource.Mipmap.appicon) is { } icon)
        {
            builder.SetLargeIcon(icon);
        }

        manager.Notify(NotificationId, builder.Build()!);
    }
}
