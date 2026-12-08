namespace ProMapCargo.Mobile.Services;

/// <summary>
/// Unlock of the app with the fingerprint, the face or the phone's PIN (M8, Podešavanja ·
/// "Otključavanje otiskom prsta"): when the app opens signed in and when it comes back after
/// 2 minutes or more in the background. A full-screen lock page stays until the phone confirms
/// the owner; the driver's data (trip, messages, costs) is not shown to whoever picks up the phone.
/// </summary>
public static class BiometricLock
{
    private static readonly TimeSpan Away = TimeSpan.FromMinutes(2);
    private static DateTimeOffset? sleptAt;
    private static bool locking;

    public static bool IsAvailable
    {
        get
        {
#if ANDROID
            if (Platform.CurrentActivity is not { } activity) return false;
            return AndroidX.Biometric.BiometricManager.From(activity).CanAuthenticate(Authenticators) == AndroidX.Biometric.BiometricManager.BiometricSuccess;
#else
            return false;
#endif
        }
    }

    public static void Sleep() => sleptAt = DateTimeOffset.UtcNow;

    /// <summary>On start (signed in) and on resume after 2 minutes away, when the setting is on.</summary>
    public static Task LockIfNeededAsync(bool starting)
    {
        if (!AppSettings.BiometricLock || locking || !IsAvailable)
        {
            return Task.CompletedTask;
        }

        if (!starting && (sleptAt is not { } at || DateTimeOffset.UtcNow - at < Away))
        {
            return Task.CompletedTask;
        }

        return LockAsync();
    }

    private static async Task LockAsync()
    {
        if (Application.Current?.Windows.FirstOrDefault()?.Page is not { } root)
        {
            return;
        }

        locking = true;
        var page = new LockPage();
        try
        {
            await root.Navigation.PushModalAsync(page, false);
            while (!await AuthenticateAsync())
            {
                await page.WaitForRetryAsync();
            }
        }
        finally
        {
            locking = false;
            if (root.Navigation.ModalStack.Contains(page))
            {
                await root.Navigation.PopModalAsync(false);
            }
        }
    }

    public static Task<bool> AuthenticateAsync()
    {
#if ANDROID
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (Platform.CurrentActivity is not AndroidX.Fragment.App.FragmentActivity activity)
            {
                result.TrySetResult(true);
                return;
            }

            var prompt = new AndroidX.Biometric.BiometricPrompt(activity, AndroidX.Core.Content.ContextCompat.GetMainExecutor(activity)!, new Callback(result));
            var builder = new AndroidX.Biometric.BiometricPrompt.PromptInfo.Builder()
                .SetTitle("ProMap Cargo")
                .SetSubtitle("Otključajte aplikaciju")
                .SetAllowedAuthenticators(Authenticators);
            if (!OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                builder.SetNegativeButtonText("Otkaži");
            }

            prompt.Authenticate(builder.Build());
        });
        return result.Task;
#else
        return Task.FromResult(true);
#endif
    }

#if ANDROID
    // Fingerprint or face; from Android 11 also the phone's PIN / pattern.
    private static int Authenticators => OperatingSystem.IsAndroidVersionAtLeast(30)
        ? AndroidX.Biometric.BiometricManager.Authenticators.BiometricWeak | AndroidX.Biometric.BiometricManager.Authenticators.DeviceCredential
        : AndroidX.Biometric.BiometricManager.Authenticators.BiometricWeak;

    private sealed class Callback(TaskCompletionSource<bool> result) : AndroidX.Biometric.BiometricPrompt.AuthenticationCallback
    {
        public override void OnAuthenticationSucceeded(AndroidX.Biometric.BiometricPrompt.AuthenticationResult result1) => result.TrySetResult(true);

        public override void OnAuthenticationError(int errorCode, Java.Lang.ICharSequence errString) => result.TrySetResult(false);
    }
#endif

    /// <summary>The page behind the prompt: the app's name and "Otključaj" to ask again.</summary>
    private sealed class LockPage : ContentPage
    {
        private TaskCompletionSource retry = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public LockPage()
        {
            Shell.SetNavBarIsVisible(this, false);
            BackgroundColor = Application.Current?.Resources.TryGetValue("SurfaceBase", out var color) == true && color is Color c ? c : Colors.Black;
            var button = new Button { Text = "Otključaj", HorizontalOptions = LayoutOptions.Center, Padding = new Thickness(32, 12) };
            button.Clicked += (_, _) => retry.TrySetResult();
            Content = new VerticalStackLayout
            {
                VerticalOptions = LayoutOptions.Center,
                Spacing = 18,
                Children =
                {
                    new Label { Text = "ProMap Cargo", FontSize = 26, FontAttributes = FontAttributes.Bold, HorizontalOptions = LayoutOptions.Center, TextColor = Colors.White },
                    new Label { Text = "Aplikacija je zaključana", HorizontalOptions = LayoutOptions.Center, TextColor = Colors.LightGray },
                    button,
                },
            };
        }

        public async Task WaitForRetryAsync()
        {
            await retry.Task;
            retry = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        // Back does not get around the lock.
        protected override bool OnBackButtonPressed() => true;
    }
}
