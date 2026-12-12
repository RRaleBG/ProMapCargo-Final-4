namespace ProMapCargo.Mobile.Services;

/// <summary>App-only lock after two idle minutes, suspended while route guidance runs.</summary>
public static class BiometricLock
{
    private static readonly IdleLockPolicy idle = new(Environment.TickCount64);
    private static Func<bool> signedIn = () => false;
    private static IDispatcherTimer? timer;
    private static bool locking;
    private static bool navigationActive;

    public static bool NavigationActive
    {
        get => navigationActive;
        set
        {
            if (navigationActive == value) return;
            navigationActive = value;
            idle.Reset(Environment.TickCount64);
            AppSettings.ApplyKeepScreenOn();
        }
    }

    public static bool IsAvailable
    {
        get
        {
#if ANDROID
            return Platform.CurrentActivity is { } activity &&
                AndroidX.Biometric.BiometricManager.From(activity).CanAuthenticate(Authenticators) ==
                AndroidX.Biometric.BiometricManager.BiometricSuccess;
#else
            return false;
#endif
        }
    }

    public static void Start(Func<bool> isSignedIn, IDispatcher dispatcher)
    {
        signedIn = isSignedIn;
        idle.Reset(Environment.TickCount64);
        if (timer is not null) return;
        timer = dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(1);
        timer.Tick += (_, _) => SafeUi.Run(() => LockIfNeededAsync(false));
        timer.Start();
    }

    // Check the expired deadline BEFORE recording a new tap, including the first tap after resume.
    public static void UserInteraction()
    {
        if (locking || !AppLifecycle.InForeground) return;
        if (IsDue()) SafeUi.Run(() => LockIfNeededAsync(false));
        else idle.Reset(Environment.TickCount64);
    }

    private static bool IsDue() => idle.IsDue(Environment.TickCount64,
        AppSettings.BiometricLock, signedIn(), NavigationActive);

    public static Task LockIfNeededAsync(bool starting)
    {
        var due = starting
            ? AppSettings.BiometricLock && signedIn() && !NavigationActive
            : IsDue();
        if (locking || !AppLifecycle.InForeground || !due || !IsAvailable)
            return Task.CompletedTask;
        return LockAsync();
    }

    private static async Task LockAsync()
    {
        if (Application.Current?.Windows.FirstOrDefault()?.Page is not { } root) return;
        locking = true;
        var page = new LockPage();
        var unlocked = false;
        try
        {
            await root.Navigation.PushModalAsync(page, false);
            // Some recreated Android handlers miss Loaded; native host readiness below still
            // guards the prompt. Never leave the retry button disabled waiting for that event.
            await Task.WhenAny(page.Ready, Task.Delay(1500));
            do
            {
                page.SetBusy(true);
                unlocked = await AuthenticateAsync(page.ShowMessage);
                page.SetBusy(false);
                if (!unlocked) await page.WaitForRetryAsync();
            } while (!unlocked);
            await root.Navigation.PopModalAsync(false);
        }
        finally
        {
            // Never dismiss the privacy screen on an exception or an unsuccessful attempt.
            if (unlocked || !root.Navigation.ModalStack.Contains(page))
            {
                idle.Reset(Environment.TickCount64);
                locking = false;
            }
        }
    }

    private static async Task<bool> AuthenticateAsync(Action<string> showMessage)
    {
#if ANDROID
        // A modal push and OnResume can still be inside FragmentManager transactions.
        // Yield to Android, and do not submit a prompt while the host is paused/state-saved.
        await Task.Delay(200);
        if (Platform.CurrentActivity is not MainActivity activity || !activity.IsResumed ||
            activity.IsFinishing || activity.SupportFragmentManager.IsStateSaved)
        {
            showMessage("Vratite se u aplikaciju i dodirnite Otključaj.");
            return false;
        }

        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        AndroidX.Biometric.BiometricPrompt? prompt = null;
        try
        {
            // The prompt and its callback stay referenced (lastPrompt/lastCallback) until the next
            // attempt: Android can still call back after a timeout or cancel, and a disposed
            // callback crashed the app ("Unable to activate instance of BiometricLock+Callback").
            var callback = new Callback(result, showMessage);
            lastCallback = callback;
            prompt = new AndroidX.Biometric.BiometricPrompt(activity,
                AndroidX.Core.Content.ContextCompat.GetMainExecutor(activity)!, callback);
            lastPrompt = prompt;
            var builder = new AndroidX.Biometric.BiometricPrompt.PromptInfo.Builder()
                .SetTitle("ProMap Cargo")
                .SetSubtitle("Potvrdite identitet za nastavak")
                .SetAllowedAuthenticators(Authenticators);
            if (!OperatingSystem.IsAndroidVersionAtLeast(30)) builder.SetNegativeButtonText("Otkaži");
            showMessage("Potvrdite otisak prsta ili PIN u sistemskom dijalogu.");
            prompt.Authenticate(builder.Build());
            return await result.Task.WaitAsync(TimeSpan.FromSeconds(45));
        }
        catch (TimeoutException)
        {
            prompt?.CancelAuthentication();
            showMessage("Provera je istekla. Dodirnite Otključaj za novi pokušaj.");
            return false;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Biometric unlock failed: {ex}");
            showMessage("Provera nije pokrenuta. Dodirnite Otključaj da pokušate ponovo.");
            return false;
        }
        finally
        {
            // Late native callbacks from an expired attempt must not change the next attempt
            // (each attempt has its own result); the wrappers are not disposed, see above.
            result.TrySetResult(false);
        }
#else
        await Task.CompletedTask;
        return false;
#endif
    }

#if ANDROID
    private static int Authenticators => OperatingSystem.IsAndroidVersionAtLeast(30)
        ? AndroidX.Biometric.BiometricManager.Authenticators.BiometricStrong | AndroidX.Biometric.BiometricManager.Authenticators.DeviceCredential
        : AndroidX.Biometric.BiometricManager.Authenticators.BiometricStrong;

    private static AndroidX.Biometric.BiometricPrompt? lastPrompt;
    private static Callback? lastCallback;

    private sealed class Callback : AndroidX.Biometric.BiometricPrompt.AuthenticationCallback
    {
        private readonly TaskCompletionSource<bool>? result;
        private readonly Action<string>? showMessage;

        public Callback(TaskCompletionSource<bool> result, Action<string> showMessage)
        {
            this.result = result;
            this.showMessage = showMessage;
        }

        // Android may call a callback whose managed wrapper is gone: then this one answers and
        // does nothing, instead of the app crashing for a missing constructor.
        public Callback(IntPtr handle, Android.Runtime.JniHandleOwnership transfer) : base(handle, transfer)
        {
        }

        public override void OnAuthenticationSucceeded(AndroidX.Biometric.BiometricPrompt.AuthenticationResult value)
            => result?.TrySetResult(true);
        public override void OnAuthenticationFailed()
        {
            if (result is { Task.IsCompleted: false }) showMessage?.Invoke("Otisak nije prepoznat. Pokušajte ponovo u sistemskom dijalogu.");
        }
        public override void OnAuthenticationError(int code, Java.Lang.ICharSequence message)
        {
            if (result is null || result.Task.IsCompleted) return;
            showMessage?.Invoke(message.ToString());
            result.TrySetResult(false);
        }
    }
#endif

    private sealed class LockPage : ContentPage
    {
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource retry = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Label status = new() { HorizontalTextAlignment = TextAlignment.Center, TextColor = Color.FromArgb("#9BAEAD"), FontSize = 14 };
        private readonly Button button = new() { Text = "Otključaj", IsEnabled = false, BackgroundColor = Color.FromArgb("#34D399"), TextColor = Color.FromArgb("#080F12"), CornerRadius = 18, HeightRequest = 56 };
        public Task Ready => ready.Task;

        public LockPage()
        {
            Shell.SetNavBarIsVisible(this, false);
            SetDynamicResource(BackgroundColorProperty, "SurfaceBase");
            status.SetDynamicResource(Label.TextColorProperty, "TextSecondary");
            button.SetDynamicResource(Button.TextColorProperty, "BrandOn");
            button.SetDynamicResource(Button.BackgroundColorProperty, "Brand");
            Loaded += (_, _) => ready.TrySetResult();
            button.Clicked += (_, _) => { button.IsEnabled = false; retry.TrySetResult(); };
            Content = new VerticalStackLayout
            {
                VerticalOptions = LayoutOptions.Center, Padding = new Thickness(32), Spacing = 22,
                Children =
                {
                    new Label { Text = "PROMAP / CARGO", CharacterSpacing = 4, FontSize = 12, TextColor = Color.FromArgb("#34D399"), HorizontalTextAlignment = TextAlignment.Center },
                    new Label { Text = "Dobro došli nazad.", FontSize = 30, FontAttributes = FontAttributes.Bold, TextColor = Colors.White, HorizontalTextAlignment = TextAlignment.Center },
                    new Label { Text = "Otključajte aplikaciju za bezbedan nastavak.", TextColor = Colors.LightGray, HorizontalTextAlignment = TextAlignment.Center },
                    status, button,
                }
            };
        }
        public void SetBusy(bool busy)
        {
            button.IsEnabled = !busy;
            button.Text = busy ? "Provera identiteta…" : "Otključaj";
        }
        public void ShowMessage(string text) => MainThread.BeginInvokeOnMainThread(() => status.Text = text);
        public async Task WaitForRetryAsync()
        {
            await retry.Task;
            retry = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        protected override bool OnBackButtonPressed() => true;
    }
}
