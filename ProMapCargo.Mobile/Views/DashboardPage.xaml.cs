using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Views;

public partial class DashboardPage : ContentPage
{
    private readonly DashboardViewModel viewModel;
    private bool isLifecycleHooked;

    public DashboardPage(DashboardViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        this.viewModel = viewModel;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        viewModel.SetHomeVisible(true);
        viewModel.ReloadRecents();
        SafeUi.Run(() => viewModel.RefreshMailAsync());

        if (!viewModel.IsBusy)
        {
            SafeUi.Run(() => viewModel.LoadAsync());
        }

        if (!isLifecycleHooked)
        {
            AppLifecycle.Resumed += OnAppResumed;
            isLifecycleHooked = true;
        }
    }

    protected override void OnDisappearing()
    {
        viewModel.SetHomeVisible(false);
        if (isLifecycleHooked)
        {
            AppLifecycle.Resumed -= OnAppResumed;
            isLifecycleHooked = false;
        }

        base.OnDisappearing();
    }

    // Back in the app: the trip may have changed meanwhile (new route, stop, message).
    private void OnAppResumed(object? sender, EventArgs e)
    {
        viewModel.SetHomeVisible(true); // tiles that changed while in the background
        if (!viewModel.IsBusy)
        {
            SafeUi.Run(() => viewModel.LoadAsync());
        }
    }

    private void OnOpenSettingsClicked(object? sender, EventArgs e)
        => SafeUi.Run(() => AppNavigation.GoToAsync(AppNavigation.Settings));

    // "Kuda idemo?": open navigation with the route planner already showing.
    private void OnSearchClicked(object? sender, EventArgs e)
    {
        NavigationRequests.OpenPlanner();
        SafeUi.Run(() => AppNavigation.GoToAsync(AppNavigation.Navigation));
    }

    // A recent destination: route there from the current position right away.
    private void OnRecentClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is not RecentDestination destination)
        {
            return;
        }

        NavigationRequests.RouteTo(destination);
        SafeUi.Run(() => AppNavigation.GoToAsync(AppNavigation.Navigation));
    }

    // Brzi pristup: one handler for every tile of the role (DashboardViewModel.BuildHomeActions).
    private void OnHomeActionClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is not HomeAction action)
        {
            return;
        }

        switch (action.Key)
        {
            case "bans":
                OnTruckBansClicked(sender, e);
                return;
            case "driving":
                SafeUi.Run(() => DisplayAlertAsync("Vreme vožnje", viewModel.DrivingTimeDetails, "U redu"));
                return;
            case "call":
                viewModel.CallDispatchCommand.Execute(null);
                return;
            case "login":
                viewModel.SignInCommand.Execute(null);
                return;
            case var manage when manage.StartsWith("manage:", StringComparison.Ordinal):
                viewModel.OpenManageCommand.Execute(manage["manage:".Length..]);
                return;
        }

        var route = action.Key switch
        {
            "navigation" => AppNavigation.Navigation,
            "trip" => AppNavigation.Trip,
            "messages" => AppNavigation.Messages,
            "ees" => AppNavigation.Ees,
            "fleet-map" => AppNavigation.FleetMap,
            "new-trip" => AppNavigation.NewTrip,
            "history" => AppNavigation.History,
            "mail" => AppNavigation.Mail,
            "expenses" => AppNavigation.Expenses,
            "vehicle-check" => AppNavigation.VehicleCheck,
            "maps" => AppNavigation.InstallMaps,
            "settings" => AppNavigation.Settings,
            _ => null,
        };

        if (route is not null)
        {
            SafeUi.Run(() => AppNavigation.GoToAsync(route));
        }
    }

    private void OnTruckBansClicked(object? sender, EventArgs e)
        => SafeUi.Run(() => DisplayAlertAsync("Zabrane vožnje kamiona", viewModel.TruckBansDetails, "U redu"));

    // ---- Trip actions: confirmed first, a tap by mistake while driving must not count ----

    private void OnNextStopActionClicked(object? sender, EventArgs e) => SafeUi.Run(async () =>
    {
        var stop = viewModel.NextStop;
        var completing = stop?.Status is "Arrived" or "InService";
        if (await DisplayAlertAsync("Stanica", viewModel.NextStopConfirmText, viewModel.NextStopActionText, "Otkaži"))
        {
            await viewModel.NextStopActionAsync();

            // Unloading done: the proof of delivery while the recipient is still there.
            if (completing && stop is { Type: "Unloading" or "LoadingAndUnloading" } &&
                await DisplayAlertAsync("Dokaz isporuke", "Slikajte CMR / otpremnicu i uzmite potpis primaoca?", "Dodaj dokaz", "Kasnije"))
            {
                var title = string.IsNullOrWhiteSpace(stop.City) ? stop.Name : $"{stop.Name}, {stop.City}";
                await AppNavigation.GoToAsync($"{AppNavigation.DeliveryProof}?stopId={stop.Id:D}&title={Uri.EscapeDataString(title)}");
            }
        }
    });

    private void OnStartTripClicked(object? sender, EventArgs e) => SafeUi.Run(async () =>
    {
        // Once a day the vehicle is checked before leaving (M2); the driver may skip it.
        var checks = IPlatformApplication.Current?.Services.GetService<VehicleCheckQueue>();
        if (checks is { CheckedToday: false })
        {
            var choice = await DisplayActionSheetAsync("Pre polaska proverite vozilo", "Otkaži", null, "Proveri vozilo", "Započni bez provere");
            if (choice == "Proveri vozilo")
            {
                await AppNavigation.GoToAsync(AppNavigation.VehicleCheck);
                return;
            }

            if (choice != "Započni bez provere")
            {
                return;
            }
        }

        if (await DisplayAlertAsync("Započni turu", $"{viewModel.TripTitle}: {viewModel.TripRoute}", "Započni", "Otkaži"))
        {
            await viewModel.StartTripAsync();
        }
    });

    private void OnPauseClicked(object? sender, EventArgs e) => SafeUi.Run(async () =>
    {
        var title = viewModel.IsTripPaused ? "Nastaviti vožnju?" : "Započeti pauzu?";
        if (await DisplayAlertAsync(title, "Dispečer vidi promenu odmah.", viewModel.PauseButtonText, "Otkaži"))
        {
            await viewModel.TogglePauseAsync();
        }
    });

    private void OnIncidentClicked(object? sender, EventArgs e) => SafeUi.Run(async () =>
    {
        const string critical = "Hitno (kvar, nezgoda)";
        const string warning = "Upozorenje (kašnjenje, gužva)";
        var kind = await DisplayActionSheetAsync("Prijava incidenta", "Otkaži", null, critical, warning);
        if (kind is not (critical or warning))
        {
            return;
        }

        var message = await DisplayPromptAsync("Prijava incidenta", "Kratko opišite šta se desilo.", "Pošalji", "Otkaži", maxLength: 500);
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        await viewModel.ReportIncidentAsync(message.Trim(), kind == critical);
    });

    private void OnAcceptRouteClicked(object? sender, EventArgs e)
        => SafeUi.Run(() => viewModel.AcceptRouteAsync());

    private void OnRejectRouteClicked(object? sender, EventArgs e) => SafeUi.Run(async () =>
    {
        var reason = await DisplayPromptAsync("Odbijanje rute", "Razlog (nije obavezno):", "Odbij rutu", "Otkaži", maxLength: 300);
        if (reason is null)
        {
            return; // cancelled
        }

        await viewModel.RejectRouteAsync(string.IsNullOrWhiteSpace(reason) ? null : reason.Trim());
    });

    // One form page instead of a chain of dialogs (ExpensePage).
    private void OnAddExpenseClicked(object? sender, EventArgs e)
        => SafeUi.Run(() => AppNavigation.GoToAsync(AppNavigation.Expense));
}
