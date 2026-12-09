namespace ProMapCargo.Mobile.Services;

/// <summary>Driver settings (Podešavanja), stored on the phone.</summary>
public static class AppSettings
{
    private const string ShareLocationKey = "settings.share_location";
    private const string KeepScreenOnKey = "settings.keep_screen_on";
    private const string VoiceGuidanceKey = "settings.voice_guidance";
    private const string MapThemeKey = "settings.map_theme";
    private const string BiometricLockKey = "settings.biometric_lock";
    private const string DefaultsMigrationKey = "settings.defaults.migrated.v1";

    public static void ApplySafeDefaultsForExistingInstalls()
    {
        if (Preferences.Default.Get(DefaultsMigrationKey, false)) return;

        Preferences.Default.Set(KeepScreenOnKey, false);
        Preferences.Default.Set(BiometricLockKey, true);
        Preferences.Default.Set(DefaultsMigrationKey, true);
    }

    /// <summary>Lock after two idle minutes, except during route guidance.</summary>
    public static bool BiometricLock
    {
        get => Preferences.Default.Get(BiometricLockKey, true);
        set => Preferences.Default.Set(BiometricLockKey, value);
    }

    /// <summary>Map colours: "night" (dark, default), "day" (light) or "auto" (day from 7 to 19 h).</summary>
    public static string MapTheme
    {
        get => Preferences.Default.Get(MapThemeKey, "night");
        set => Preferences.Default.Set(MapThemeKey, value is "day" or "auto" ? value : "night");
    }

    /// <summary>Send the truck's position to dispatch while a trip is running.</summary>
    public static bool ShareLocation
    {
        get => Preferences.Default.Get(ShareLocationKey, true);
        set => Preferences.Default.Set(ShareLocationKey, value);
    }

    /// <summary>The screen stays on on the navigation screen.</summary>
    /// <summary>Applies "Ekran uvek uključen" to the app's window (start, resume, change of the setting).</summary>
    public static void ApplyKeepScreenOn()
        => MainThread.BeginInvokeOnMainThread(() =>
        {
            try
            {
                DeviceDisplay.Current.KeepScreenOn = KeepScreenOn && Services.BiometricLock.NavigationActive;
            }
            catch (Exception)
            {
                // No window yet (very early start): applied again on resume.
            }
        });

    public static bool KeepScreenOn
    {
        get => Preferences.Default.Get(KeepScreenOnKey, false);
        set => Preferences.Default.Set(KeepScreenOnKey, value);
    }

    /// <summary>Spoken maneuvers when navigation opens.</summary>
    public static bool VoiceGuidance
    {
        // Off until the driver switches it on (the phone's speech voice sounds like a screen reader).
        get => Preferences.Default.Get(VoiceGuidanceKey, false);
        set => Preferences.Default.Set(VoiceGuidanceKey, value);
    }
}
