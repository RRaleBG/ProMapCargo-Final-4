using Android.App;
using Android.Content.PM;
using Android.OS;

namespace ProMapCargo.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    public bool IsResumed { get; private set; }

    protected override void OnPostResume()
    {
        base.OnPostResume();
        IsResumed = true;
    }

    protected override void OnPause()
    {
        IsResumed = false;
        base.OnPause();
    }

    public override void OnUserInteraction()
    {
        base.OnUserInteraction();
        Services.BiometricLock.UserInteraction();
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // MAUI builds its pages again on every start. Restoring the saved fragments of the
        // previous process (after an app update, or when Android killed the app in the
        // background) looked for view ids that no longer exist and crashed at start:
        // "No view found for id ... for fragment NavigationRootManager_ElementBasedFragment".
        savedInstanceState?.Remove("android:support:fragments");
        savedInstanceState?.Remove("androidx.lifecycle.BundlableSavedStateRegistry.key");
        base.OnCreate(savedInstanceState);
        // System dialogs (alerts, choices, prompts) in the app's dark look (Resources/values/styles.xml).
        Theme?.ApplyStyle(Resource.Style.ProMapThemeOverlay, true);
        // The app background behind every page: while the shell builds after the start-up
        // screen the default grey window showed for a moment.
        Window?.SetBackgroundDrawable(new Android.Graphics.Drawables.ColorDrawable(Android.Graphics.Color.ParseColor("#080F12")));
    }
}
