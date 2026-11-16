using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;

namespace ProMapCargo.Mobile;

/// <summary>
/// Foreground service that keeps the app awake for live messages: without it Android freezes
/// the app seconds after it leaves the screen, the SignalR connection (ChatClient) stops and a
/// message waits for the 15-minute background check. It does no work itself; ChatClient keeps
/// the connection and shows the notifications. Its own notification is silent and minimal.
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeSpecialUse)]
public sealed class LiveMessagesService : Service
{
    private const string ChannelId = "promap-live";
    private const int NotificationId = 4102;
    private const string StopAction = "rs.promapcargo.mobile.STOP_LIVE_MESSAGES";
    private static bool started;

    /// <summary>Starts it (only while the app is in front: Android 12+ refuses it from the background).</summary>
    public static void Start()
    {
        if (started)
        {
            return;
        }

        var context = Platform.AppContext;
        var intent = new Intent(context, typeof(LiveMessagesService));
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                context.StartForegroundService(intent);
            }
            else
            {
                context.StartService(intent);
            }

            started = true;
        }
        catch (Exception ex)
        {
            // Started from the background: messages come with the background check until the app opens.
            System.Diagnostics.Debug.WriteLine($"Live messages service not started: {ex.Message}");
        }
    }

    /// <summary>Stops it through the service itself (see LocationTrackingService.Stop).</summary>
    public static void Stop()
    {
        if (!started)
        {
            return;
        }

        started = false;
        var context = Platform.AppContext;
        try
        {
            context.StartService(new Intent(context, typeof(LiveMessagesService)).SetAction(StopAction));
        }
        catch (Exception)
        {
            context.StopService(new Intent(context, typeof(LiveMessagesService)));
        }
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(34))
            {
                StartForeground(NotificationId, BuildNotification(), ForegroundService.TypeSpecialUse);
            }
            else
            {
                StartForeground(NotificationId, BuildNotification());
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Live messages service stopped: {ex.Message}");
            started = false;
            StopSelf();
            return StartCommandResult.NotSticky;
        }

        if (intent?.Action == StopAction)
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(24))
            {
                StopForeground(StopForegroundFlags.Remove);
            }

            StopSelf();
        }

        // Not restarted by the system on its own: the app starts it again when it opens.
        return StartCommandResult.NotSticky;
    }

    public override void OnDestroy()
    {
        started = false;
        base.OnDestroy();
    }

    private Notification BuildNotification()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(26) &&
            GetSystemService(NotificationService) is NotificationManager manager &&
            manager.GetNotificationChannel(ChannelId) is null)
        {
            // Minimal: no sound, no icon in the status bar, only a line in the notification shade.
            var channel = new NotificationChannel(ChannelId, "Veza za poruke", NotificationImportance.Min)
            {
                Description = "Drži vezu sa serverom da poruke i obaveštenja stižu odmah.",
            };
            channel.SetShowBadge(false);
            manager.CreateNotificationChannel(channel);
        }

        var openApp = PackageManager?.GetLaunchIntentForPackage(PackageName ?? string.Empty);
        var flags = OperatingSystem.IsAndroidVersionAtLeast(23)
            ? PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent
            : PendingIntentFlags.UpdateCurrent;
        var contentIntent = openApp is null ? null : PendingIntent.GetActivity(this, 1, openApp, flags);

        var builder = new NotificationCompat.Builder(this, ChannelId);
        builder.SetContentTitle("ProMap Cargo");
        builder.SetContentText("Poruke i obaveštenja stižu odmah.");
        builder.SetSmallIcon(Resource.Drawable.ic_stat_tracking);
        builder.SetColor(unchecked((int)0xFF10B981));
        builder.SetOngoing(true);
        builder.SetOnlyAlertOnce(true);
        builder.SetSilent(true);
        builder.SetPriority(NotificationCompat.PriorityMin);
        builder.SetCategory(NotificationCompat.CategoryService);
        builder.SetContentIntent(contentIntent);
        return builder.Build()!;
    }
}
