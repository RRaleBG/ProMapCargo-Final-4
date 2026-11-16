namespace ProMapCargo.Mobile.Services;

/// <summary>
/// Keeps messages and notifications live while the app is in the background (Android
/// foreground service <c>LiveMessagesService</c>, started while the app is in front, as
/// Android 12+ requires). Signed out: stopped. Other platforms: nothing to do.
/// </summary>
public static class LiveMessages
{
    public static void Start()
    {
#if ANDROID
        LiveMessagesService.Start();
#endif
    }

    public static void Stop()
    {
#if ANDROID
        LiveMessagesService.Stop();
#endif
    }
}
