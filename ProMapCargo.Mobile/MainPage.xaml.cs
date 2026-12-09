using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile;

/// <summary>
/// Start-up screen. The progress bar follows the real start-up steps (saved sign-in,
/// installed offline maps and routing packages, the server), all of which only read;
/// a slow or failing step is skipped after a few seconds and never blocks the start.
/// Then <see cref="Completed"/> opens sign-in or the home screen.
/// </summary>
public partial class MainPage : ContentPage
{
    private const string ProgressAnimation = "StartupProgress";
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(5);
    private string? sceneHtml;

    private readonly MobileSessionService session;
    private readonly OfflineMapService offlineMaps;
    private readonly OfflineRoutingBundleService offlineRouting;
    private readonly ApiClient apiClient;
    private readonly OfflineWebCache webCache;
    private readonly GpsTelemetryUploader telemetry;
    private readonly ExpenseQueue expenses;
    private readonly ErrorReporter errors;
    private bool started;
    private bool visible;
    private double shown;

    /// <summary>Raised once when start-up is done; true when a driver is signed in.</summary>
    public event EventHandler<bool>? Completed;

    public MainPage(
        MobileSessionService session,
        OfflineMapService offlineMaps,
        OfflineRoutingBundleService offlineRouting,
        ApiClient apiClient,
        OfflineWebCache webCache,
        GpsTelemetryUploader telemetry,
        ExpenseQueue expenses,
        ErrorReporter errors)
    {
        InitializeComponent();
        this.session = session;
        this.offlineMaps = offlineMaps;
        this.offlineRouting = offlineRouting;
        this.apiClient = apiClient;
        this.webCache = webCache;
        this.telemetry = telemetry;
        this.expenses = expenses;
        this.errors = errors;
        // Crash hooks: MainApplication (first thing in the process).
        VersionLabel.Text = $"Verzija {AppInfo.Current.VersionString}";
        SetProgress(0);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        visible = true;
        SafeUi.Run(LoadSceneAsync);
        if (started) return;
        started = true;
        SafeUi.Run(RunAsync);
    }

    protected override void OnDisappearing()
    {
        visible = false;
        WelcomeScene.Source = new HtmlWebViewSource { Html = "<html></html>" };
        this.AbortAnimation(ProgressAnimation);
        base.OnDisappearing();
    }

    private async Task RunAsync()
    {
        var signedIn = false;
        var online = false;

        await StepAsync("Pokretanje aplikacije…", 12, _ => Task.CompletedTask);
        await StepAsync("Provera prijave…", 32, async ct => signedIn = await session.RestoreAsync(ct));
        await StepAsync("Offline mape…", 52, ct => offlineMaps.GetInstalledManifestAsync(ct));
        await StepAsync("Paketi za rutiranje…", 70, ct => offlineRouting.GetInstalledManifestAsync(ct));
        await StepAsync("Veza sa serverom…", 90, async ct =>
        {
            online = await apiClient.IsServerReachableAsync(TimeSpan.FromSeconds(3), ct);
            if (!online)
            {
                webCache.MarkOffline();
            }
        });
        await StepAsync(online ? "Spremno" : "Spremno · rad bez veze", 100, _ => Task.CompletedTask);

        if (online)
        {
            // In the background: the navigation page for dead zones, positions queued offline.
            _ = Task.Run(webCache.WarmUpNavigationAsync);
            _ = Task.Run(telemetry.FlushAsync);
            _ = Task.Run(() => expenses.FlushAsync());
            _ = Task.Run(errors.FlushAsync);
        }

        await Task.Delay(260);
        Completed?.Invoke(this, signedIn);
    }

    // Progress reflects the startup steps; the decorative scene loads independently.
    private async Task StepAsync(string text, double target, Func<CancellationToken, Task> work)
    {
        StatusLabel.Text = text;
        var animation = AnimateProgressAsync(target, 360);

        using var timeout = new CancellationTokenSource(StepTimeout);
        try
        {
            await work(timeout.Token).WaitAsync(timeout.Token);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Start-up step '{text}' skipped: {ex.Message}");
        }

        await animation;
    }

    private Task AnimateProgressAsync(double target, uint durationMs)
    {
        var done = new TaskCompletionSource();
        this.AbortAnimation(ProgressAnimation);
        new Animation(SetProgress, shown, target, Easing.CubicOut)
            .Commit(this, ProgressAnimation, 16, durationMs, finished: (_, _) => done.TrySetResult());
        return done.Task;
    }

    private void SetProgress(double value)
    {
        shown = value;
        ProgressFill.ScaleX = value / 100;
        PercentLabel.Text = $"{Math.Round(value)}%";

    }

    private async Task LoadSceneAsync()
    {
        try
        {
            if (sceneHtml is null)
            {
                using var htmlStream = await FileSystem.OpenAppPackageFileAsync("welcome-scene.html");
                using var htmlReader = new StreamReader(htmlStream);
                using var jsStream = await FileSystem.OpenAppPackageFileAsync("cargo-scene.js");
                using var jsReader = new StreamReader(jsStream);
                sceneHtml = (await htmlReader.ReadToEndAsync()).Replace("<!--SCENE_SCRIPT-->",
                    "<script>" + await jsReader.ReadToEndAsync() + "</script>");
            }
            if (visible) WelcomeScene.Source = new HtmlWebViewSource { Html = sceneHtml };
        }
        catch (Exception ex)
        {
            // The native brand and actual startup progress remain available offline/on renderer failure.
            System.Diagnostics.Debug.WriteLine($"Welcome scene unavailable: {ex.Message}");
            WelcomeScene.IsVisible = false;
        }
    }
}
