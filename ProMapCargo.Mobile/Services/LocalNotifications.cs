namespace ProMapCargo.Mobile.Services;

/// <summary>
/// Phone notifications (document reminders, messages, alerts, new trips, things to approve,
/// a newer app). Android only; a tap opens the app. Without the notification permission
/// (Android 13+) nothing is shown.
/// </summary>
public static class LocalNotifications
{
    // Android never changes a channel that exists (importance, sound, vibration), so a channel
    // that has to behave differently gets a new id and the older ones are removed:
    // "promap-x" (quiet), "promap-x-hi" (pop-up, no vibration), now "promap-x-v2".
    private const string AlertingSuffix = "-v2";
    private static readonly string[] OlderSuffixes = [string.Empty, "-hi"];
    private static readonly long[] VibrationPattern = [0, 250, 150, 250];

    public static void Show(int id, string title, string text, string channel = "promap-info")
    {
#if ANDROID
        try
        {
            var context = Platform.AppContext;
            if (context.GetSystemService(Android.Content.Context.NotificationService) is not Android.App.NotificationManager manager)
            {
                return;
            }

            // Messages, updates, alerts and tasks pop up on the screen with sound and vibration.
            var alerting = channel is "promap-messages" or "promap-updates" or "promap-alerts" or "promap-tasks";
            var name = channel switch
            {
                "promap-messages" => "Poruke",
                "promap-updates" => "Ažuriranja aplikacije",
                "promap-alerts" => "Upozorenja",
                "promap-tasks" => "Ture, rute i odobrenja",
                _ => "Obaveštenja",
            };
            var channelId = alerting ? channel + AlertingSuffix : channel;
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                if (alerting)
                {
                    foreach (var suffix in OlderSuffixes)
                    {
                        if (manager.GetNotificationChannel(channel + suffix) is not null)
                        {
                            manager.DeleteNotificationChannel(channel + suffix);
                        }
                    }
                }

                if (manager.GetNotificationChannel(channelId) is null)
                {
                    var created = new Android.App.NotificationChannel(
                        channelId,
                        name,
                        alerting ? Android.App.NotificationImportance.High : Android.App.NotificationImportance.Default);
                    if (alerting)
                    {
                        // The phone's notification sound (the channel default) plus vibration, which
                        // also works when the phone is set to vibrate.
                        created.EnableVibration(true);
                        created.SetVibrationPattern(VibrationPattern);
                        created.EnableLights(true);
                        created.LightColor = unchecked((int)0xFF10B981);
                    }

                    manager.CreateNotificationChannel(created);
                }
            }

            var open = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName ?? string.Empty);
            var flags = OperatingSystem.IsAndroidVersionAtLeast(23)
                ? Android.App.PendingIntentFlags.Immutable | Android.App.PendingIntentFlags.UpdateCurrent
                : Android.App.PendingIntentFlags.UpdateCurrent;
            var pending = open is null ? null : Android.App.PendingIntent.GetActivity(context, id, open, flags);

            var builder = new AndroidX.Core.App.NotificationCompat.Builder(context, channelId);
            builder.SetContentTitle(title);
            builder.SetContentText(text);
            builder.SetStyle(new AndroidX.Core.App.NotificationCompat.BigTextStyle().BigText(text));
            builder.SetSmallIcon(Resource.Drawable.ic_stat_tracking);
            builder.SetColor(unchecked((int)0xFF10B981));
            builder.SetPriority(alerting ? AndroidX.Core.App.NotificationCompat.PriorityHigh : AndroidX.Core.App.NotificationCompat.PriorityDefault);
            builder.SetCategory(channel == "promap-messages" ? AndroidX.Core.App.NotificationCompat.CategoryMessage : AndroidX.Core.App.NotificationCompat.CategoryReminder);
            builder.SetVisibility(AndroidX.Core.App.NotificationCompat.VisibilityPublic);
            if (alerting)
            {
                // Android 7 and older have no channels: sound, vibration and light from the notification.
                builder.SetDefaults(AndroidX.Core.App.NotificationCompat.DefaultAll);
            }

            builder.SetAutoCancel(true);
            builder.SetContentIntent(pending);

            // The app icon next to the text (the small icon in the status bar must be one colour).
            if (Android.Graphics.BitmapFactory.DecodeResource(context.Resources, Resource.Mipmap.appicon) is { } icon)
            {
                builder.SetLargeIcon(icon);
            }

            manager.Notify(id, builder.Build());
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Notification not shown: {ex.Message}");
        }
#endif
    }
}
