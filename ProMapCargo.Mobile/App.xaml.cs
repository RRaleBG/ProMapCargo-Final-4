using AndroidSpecific = Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific;
using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile;

public partial class App : Application
{
    private AppShell? appShell;
    private readonly IServiceProvider services;
    private readonly MobileSessionService session;
    private bool startShown;
    private bool initialNavigationApplied;

    public App(IServiceProvider services, MobileSessionService session)
    {
        InitializeComponent();
        AppSettings.ApplySafeDefaultsForExistingInstalls();
        UserAppTheme = AppTheme.Dark;
        // The page shrinks above the keyboard, so the route planner (bottom sheet)
        // stays visible while typing instead of being covered.
        AndroidSpecific.Application.UseWindowSoftInputModeAdjust(
            this.On<Microsoft.Maui.Controls.PlatformConfiguration.Android>(),
            AndroidSpecific.WindowSoftInputModeAdjust.Resize);
        this.services = services;
        this.session = session;

        // The server ended the session (refresh token expired or revoked): sign in again.
        session.SessionChanged += (_, _) =>
        {
            if (session.IsSignedIn)
            {
                // Signed in (the app is in front): messages stay live in the background.
                LiveMessages.Start();
                return;
            }

            LiveMessages.Stop();

            // Nothing keeps running for an account that is gone (GPS service, chat retries).
            // The GPS queue stays: it is sent when the driver signs in again.
            SafeUi.Run(async () =>
            {
                await services.GetRequiredService<GpsTelemetryUploader>().StopAsync(clearQueue: false);
                if (ChatClientAccessor.Current is { } chatClient)
                {
                    await chatClient.StopAsync();
                }
            });

            if (initialNavigationApplied)
            {
                SafeUi.Run(() => AppNavigation.GoToAsync(AppNavigation.Login));
            }
        };
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        // A recreated window (e.g. after the system closed the activity) goes straight to a
        // new shell: the old one's native views (toolbar, tabs) belonged to the destroyed
        // activity and reusing it crashed with ObjectDisposedException.
        if (startShown)
        {
            var shell = NewShell();
            var recreated = new Window(shell);
            if (initialNavigationApplied)
            {
                // Shell.Current exists only once the shell is attached to the new window.
                void OnLoaded(object? sender, EventArgs e)
                {
                    shell.Loaded -= OnLoaded;
                    SafeUi.Run(() => AppNavigation.GoToAsync(StartRoute(session.IsSignedIn)));
                }
                shell.Loaded += OnLoaded;
            }
            return recreated;
        }

        startShown = true;
        // Created here, not injected: its XAML uses the app's resources (Colors.xaml,
        // Styles.xaml), which exist only after InitializeComponent above.
        var startPage = services.GetRequiredService<MainPage>();
        var window = new Window(startPage);
        startPage.Completed += (_, signedIn) => ShowShell(window, signedIn);
        return window;
    }

    // After the start-up screen: the home screen for a signed-in driver, otherwise sign-in
    // (which can be skipped: maps and navigation work without an account).
    private void ShowShell(Window window, bool signedIn)
    {
        if (initialNavigationApplied) return;
        initialNavigationApplied = true;

        window.Page = NewShell();
        BiometricLock.Start(() => session.IsSignedIn, Dispatcher);
        AppSettings.ApplyKeepScreenOn();
        if (signedIn)
        {
            LiveMessages.Start();
        }
        SafeUi.Run(async () =>
        {
            var route = StartRoute(signedIn);
            await AppNavigation.GoToAsync(route);
            // Preserve cold-start protection. A restored driving route must remain uninterrupted.
            if (signedIn && route != AppNavigation.Navigation)
            {
                await Task.Delay(400);
                await BiometricLock.LockIfNeededAsync(starting: true);
            }
            // GPS ready from the first start (permissions, location on), then a newer app version.
            await services.GetRequiredService<GpsSetup>().EnsureReadyAsync();
            await services.GetRequiredService<AppUpdateService>().CheckAsync();
            await services.GetRequiredService<NotificationSync>().RunAsync(CancellationToken.None);
        });
    }

    private AppShell NewShell()
    {
        appShell?.Detach();
        appShell = services.GetRequiredService<AppShell>();
        return appShell;
    }

    protected override void OnSleep()
    {
        AppLifecycle.Sleep();
        base.OnSleep();
    }

    protected override void OnResume()
    {
        base.OnResume();
        AppLifecycle.Resume();
        AppSettings.ApplyKeepScreenOn();
        if (!initialNavigationApplied)
        {
            return;
        }

        if (session.IsSignedIn)
        {
            // Again after the system stopped it (memory) or the app was updated.
            LiveMessages.Start();
            SafeUi.Run(() => BiometricLock.LockIfNeededAsync(starting: false));
        }

        // Messages that came while the app was in the background, and a newer version.
        SafeUi.Run(async () =>
        {
            await services.GetRequiredService<ChatClient>().RefreshUnreadAsync(CancellationToken.None);
            await services.GetRequiredService<AppUpdateService>().CheckAsync();
            await services.GetRequiredService<NotificationSync>().RunAsync(CancellationToken.None);
        });
    }

    // The system closed the app while the driver was navigating: open navigation again
    // (it brings back the saved route) instead of the home screen.
    private string StartRoute(bool signedIn)
    {
        var wasNavigating = AppShell.LastRoute?.Contains("mobile-navigation", StringComparison.OrdinalIgnoreCase) == true
                            && services.GetRequiredService<SavedRouteStore>().Load() is not null;
        if (wasNavigating)
        {
            return AppNavigation.Navigation;
        }

        return signedIn ? AppNavigation.Dashboard : AppNavigation.Login;
    }
}
