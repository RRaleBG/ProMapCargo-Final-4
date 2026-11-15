namespace ProMapCargo.Mobile.Services;

/// <summary>
/// Phone notifications (document reminders, messages, alerts, new trips, things to approve,
/// a newer app). Android only; a tap opens the app. Without the notification permission
/// (Android 13+) nothing is shown.
/// </summary>
public static class LocalNotifications
{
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

            // Messages, updates, alerts and tasks pop up on the screen. Android never changes the
            // importance of a channel that exists, so these get a new channel id ("-hi"); the
            // quiet ones made by earlier versions of the app are removed.
            var popsUp = channel is "promap-messages" or "promap-updates" or "promap-alerts" or "promap-tasks";
            var name = channel switch
            {
                "promap-messages" => "Poruke",
                "promap-updates" => "Ažuriranja aplikacije",
                "promap-alerts" => "Upozorenja",
                "promap-tasks" => "Ture, rute i odobrenja",
                _ => "Obaveštenja",
            };
            if (popsUp)
            {
                var quiet = channel;
                channel += "-hi";
                if (OperatingSystem.IsAndroidVersionAtLeast(26) && manager.GetNotificationChannel(quiet) is not null)
                {
                    manager.DeleteNotificationChannel(quiet);
                }
            }

            if (OperatingSystem.IsAndroidVersionAtLeast(26) && manager.GetNotificationChannel(channel) is null)
            {
                var importance = popsUp ? Android.App.NotificationImportance.High : Android.App.NotificationImportance.Default;
                manager.CreateNotificationChannel(new Android.App.NotificationChannel(channel, name, importance));
            }

            var open = context.PackageManager?.GetLaunchIntentForPackage(context.PackageName ?? string.Empty);
            var flags = OperatingSystem.IsAndroidVersionAtLeast(23)
                ? Android.App.PendingIntentFlags.Immutable | Android.App.PendingIntentFlags.UpdateCurrent
                : Android.App.PendingIntentFlags.UpdateCurrent;
            var pending = open is null ? null : Android.App.PendingIntent.GetActivity(context, id, open, flags);

            var builder = new AndroidX.Core.App.NotificationCompat.Builder(context, channel);
            builder.SetContentTitle(title);
            builder.SetContentText(text);
            builder.SetStyle(new AndroidX.Core.App.NotificationCompat.BigTextStyle().BigText(text));
            builder.SetSmallIcon(Resource.Drawable.ic_stat_tracking);
            builder.SetColor(unchecked((int)0xFF10B981));
            builder.SetPriority(popsUp ? AndroidX.Core.App.NotificationCompat.PriorityHigh : AndroidX.Core.App.NotificationCompat.PriorityDefault);
            builder.SetAutoCancel(true);
            builder.SetContentIntent(pending);
            manager.Notify(id, builder.Build());
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Notification not shown: {ex.Message}");
        }
#endif
    }
}
