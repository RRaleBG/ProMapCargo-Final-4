namespace ProMapCargo.Mobile.Services;

/// <summary>
/// Shell navigation that never takes the app down: an unknown route throws
/// ArgumentException inside an async void handler, which closed the app.
/// </summary>
public static class AppNavigation
{
    // Routes defined in AppShell.xaml.
    public const string Dashboard = "//dashboard";
    public const string Navigation = "//dashboard/mobile-navigation";
    public const string Settings = "//settings";
    public const string InstallMaps = "//install-maps";
    public const string Login = "//login";
    public const string TripDetails = "trip-details";
    public const string Expense = "expense";
    public const string Expenses = "expenses";
    public const string Ees = "ees";
    // Dispatch: company vehicles on the map, live.
    public const string FleetMap = "fleet-map";
    public const string Trip = "//dashboard/trip";
    public const string Messages = "//dashboard/messages";
    // Administrator / dispatch: Upravljanje (?mode=fleet|drivers|finance|users).
    public const string Manage = "manage";
    // Dispatch: a new trip for a driver, from the phone.
    public const string NewTrip = "new-trip";
    // Driver: finished trips with places and earning.
    public const string History = "history";
    public const string Mail = "mail";
    public const string MailRead = "mail-read";
    public const string MailCompose = "mail-compose";
    // Driver: photos, signature and recipient of an unloading stop (?stopId=&title=).
    public const string DeliveryProof = "delivery-proof";
    public const string VehicleCheck = "vehicle-check";

    public static string GetManageRoute(string mode) => $"{Manage}?mode={mode}";

    public static string GetTripDetailsRoute(Guid tripId)
        => $"{TripDetails}?tripId={tripId:D}";

    // Podešavanja and Offline mape are screens of their own (not pushed pages), so "..", the
    // shell's back stack, does not lead anywhere from them. The screen they were opened from is
    // remembered here, and their arrow and Android "Nazad" return to it (Profil, Navigacija,
    // Podešavanja, sign-in), not always to the home screen.
    private static readonly Stack<string> returnRoutes = new();

    /// <summary>True on a screen whose back goes through <see cref="BackAsync"/>.</summary>
    public static bool IsReturnScreen(string? location)
        => location is not null &&
           (location.StartsWith(Settings, StringComparison.OrdinalIgnoreCase) ||
            location.StartsWith(InstallMaps, StringComparison.OrdinalIgnoreCase));

    /// <summary>Back from Podešavanja / Offline mape: to the screen they were opened from.</summary>
    public static async Task<bool> BackAsync()
    {
        while (returnRoutes.TryPop(out var route))
        {
            if (await TryGoToAsync(route))
            {
                return true;
            }
        }

        return await GoToAsync(Dashboard);
    }

    // Going back: no bookkeeping, and a screen that no longer opens is skipped without a message.
    private static async Task<bool> TryGoToAsync(string route)
    {
        try
        {
            if (Shell.Current is not { } shell)
            {
                return false;
            }

            await MainThread.InvokeOnMainThreadAsync(() => shell.GoToAsync(route));
            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Back to '{route}' failed: {ex}");
            return false;
        }
    }

    public static async Task<bool> GoToAsync(string route)
    {
        try
        {
            var shell = Shell.Current;
            if (shell is null)
            {
                return false;
            }

            if (IsReturnScreen(route))
            {
                var from = shell.CurrentState?.Location.OriginalString;
                if (!string.IsNullOrEmpty(from) && from.StartsWith("//", StringComparison.Ordinal) &&
                    !from.StartsWith(route, StringComparison.OrdinalIgnoreCase))
                {
                    returnRoutes.Push(from);
                }
            }
            else if (route.StartsWith("//", StringComparison.Ordinal))
            {
                // Any other screen by its full address: the way back starts over.
                returnRoutes.Clear();
            }

            await MainThread.InvokeOnMainThreadAsync(() => shell.GoToAsync(route));
            return true;
        }
        catch (Exception ex)
        {
            // Never silent: a button that does nothing looks broken. Tell the driver.
            System.Diagnostics.Debug.WriteLine($"Navigation to '{route}' failed: {ex}");
            try
            {
                if (Shell.Current is { } shell)
                {
                    await MainThread.InvokeOnMainThreadAsync(() =>
                        shell.DisplayAlertAsync("Ekran nije otvoren", $"Prelazak na „{route}“ nije uspeo: {ex.Message}", "U redu"));
                }
            }
            catch (Exception)
            {
                // Showing the message must not throw either.
            }

            return false;
        }
    }
}
