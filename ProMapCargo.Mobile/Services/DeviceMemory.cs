namespace ProMapCargo.Mobile.Services;

/// <summary>
/// Whether a large block of memory can be taken on this device. Running out of memory does
/// not come as an OutOfMemoryException on Android: the system first closes other apps and
/// then the runtime itself crashes, so it has to be asked before, not caught after.
/// </summary>
public static class DeviceMemory
{
    private const long Megabyte = 1024 * 1024;

    // What must stay free for the map (WebView), the page and the system after the block is taken.
    private const long Headroom = 250 * Megabyte;

    // One block may not be more than this share of all memory (a 260 MB graph on a 2 GB tablet).
    private const double LargestShare = 0.2;

    /// <summary>False when taking <paramref name="bytes"/> would leave the device short of memory.</summary>
    public static bool CanTake(long bytes)
    {
#if ANDROID
        try
        {
            if (Android.App.Application.Context.GetSystemService(Android.Content.Context.ActivityService) is not Android.App.ActivityManager manager)
            {
                return true;
            }

            var info = new Android.App.ActivityManager.MemoryInfo();
            manager.GetMemoryInfo(info);
            return !info.LowMemory
                   && bytes <= info.TotalMem * LargestShare
                   && bytes + Headroom <= info.AvailMem;
        }
        catch (Exception)
        {
            // The system would not say: do not block routing on that.
            return true;
        }
#else
        return true;
#endif
    }
}
