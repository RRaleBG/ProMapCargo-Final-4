namespace ProMapCargo.Mobile.Localization;

/// <summary>
/// Starts the app again (after a language change): Android keeps the process when the app is only
/// closed, so the texts chosen at start-up would stay. The launcher activity is scheduled a moment
/// ahead, then this process ends.
/// </summary>
public static class AppRestart
{
    public static void Restart()
    {
#if ANDROID
        var context = Platform.AppContext;
        if (context.PackageManager?.GetLaunchIntentForPackage(context.PackageName!) is not { } intent)
        {
            return;
        }

        intent.AddFlags(Android.Content.ActivityFlags.NewTask | Android.Content.ActivityFlags.ClearTask);
        var pending = Android.App.PendingIntent.GetActivity(context, 0, intent, Android.App.PendingIntentFlags.CancelCurrent | Android.App.PendingIntentFlags.Immutable);
        if (context.GetSystemService(Android.Content.Context.AlarmService) is Android.App.AlarmManager alarms && pending is not null)
        {
            alarms.Set(Android.App.AlarmType.Rtc, Java.Lang.JavaSystem.CurrentTimeMillis() + 300, pending);
        }

        Platform.CurrentActivity?.FinishAffinity();
        Java.Lang.JavaSystem.Exit(0);
#endif
    }
}
