using Android.Content;
using AndroidX.Work;

namespace ProMapCargo.Mobile;

/// <summary>
/// Every 15 minutes (the shortest period Android allows for background work), also while the
/// app is closed: asks the server what is new for the signed-in user and shows it as phone
/// notifications (Services/NotificationSync). Needs a connection; Android may delay it while
/// the phone is idle or saving battery.
/// </summary>
public sealed class NotificationSyncWorker(Context context, WorkerParameters parameters) : Worker(context, parameters)
{
    private const string UniqueName = "promap-notification-sync";

    public static void Schedule(Context context)
    {
        try
        {
            var constraints = new Constraints.Builder()
                .SetRequiredNetworkType(NetworkType.Connected!)
                .Build();
            var request = new PeriodicWorkRequest.Builder(Java.Lang.Class.FromType(typeof(NotificationSyncWorker)), 15, Java.Util.Concurrent.TimeUnit.Minutes!)
                .SetConstraints(constraints)
                .Build();
            WorkManager.GetInstance(context).EnqueueUniquePeriodicWork(UniqueName, ExistingPeriodicWorkPolicy.Keep!, (PeriodicWorkRequest)request);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Notification sync not scheduled: {ex.Message}");
        }
    }

    public override Result DoWork()
    {
        try
        {
            var sync = IPlatformApplication.Current?.Services.GetService<Services.NotificationSync>();
            if (sync is null)
            {
                return Result.InvokeSuccess()!;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            sync.RunAsync(timeout.Token).GetAwaiter().GetResult();
            return Result.InvokeSuccess()!;
        }
        catch (Exception)
        {
            return Result.InvokeRetry()!;
        }
    }
}
