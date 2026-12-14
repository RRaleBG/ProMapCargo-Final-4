using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.Views;

namespace ProMapCargo.Mobile;

public partial class AppShell : Shell
{
    // The tab shown when the app was last used; after a restart the driver comes back there
    // (navigation with the saved route instead of the home screen).
    private const string LastRouteKey = "shell.last_route";

    // Index of the Poruke tab in AppShell.xaml.
    private const int MessagesTabIndex = 3;

    private readonly MobileSessionService session;
    private readonly ChatClient chat;
    private static bool routesRegistered;

    public AppShell(ChatClient chat, MobileSessionService session)
    {
        this.session = session;
        this.chat = chat;
        InitializeComponent();
        RegisterRoutes();

        // Unread messages from dispatch as a number on the Poruke tab.
        chat.UnreadChanged += OnUnreadChanged;
    }

    // A new shell is built when Android recreates the activity: routes are global, register once.
    private static void RegisterRoutes()
    {
        if (routesRegistered) return;
        routesRegistered = true;
        Routing.RegisterRoute(AppNavigation.TripDetails, typeof(TripDetailsPage));
        Routing.RegisterRoute(AppNavigation.Expense, typeof(ExpensePage));
        Routing.RegisterRoute(AppNavigation.DeliveryProof, typeof(DeliveryProofPage));
        Routing.RegisterRoute(AppNavigation.VehicleCheck, typeof(VehicleCheckPage));
        Routing.RegisterRoute(AppNavigation.Expenses, typeof(ExpensesPage));
        Routing.RegisterRoute(AppNavigation.Ees, typeof(EesPage));
        Routing.RegisterRoute(AppNavigation.FleetMap, typeof(FleetMapPage));
        Routing.RegisterRoute(AppNavigation.Manage, typeof(ManagePage));
        Routing.RegisterRoute(AppNavigation.NewTrip, typeof(NewTripPage));
        Routing.RegisterRoute(AppNavigation.History, typeof(HistoryPage));
        Routing.RegisterRoute(AppNavigation.Mail, typeof(MailPage));
        Routing.RegisterRoute(AppNavigation.MailRead, typeof(MailReadPage));
        Routing.RegisterRoute(AppNavigation.MailCompose, typeof(MailComposePage));
    }

    private void OnUnreadChanged(object? sender, EventArgs e) => ShowUnread(chat.UnreadCount);

    /// <summary>The window of this shell is gone: stop listening to the shared chat client.</summary>
    public void Detach() => chat.UnreadChanged -= OnUnreadChanged;

    private static void ShowUnread(int count)
    {
#if ANDROID
        TabBadges.Set(MessagesTabIndex, count);
#endif
    }

    /// <summary>
    /// Without a session only the sign-in screen and the server address open: there is no
    /// "continue without sign-in". Any other target is replaced by sign-in.
    /// </summary>
    protected override void OnNavigating(ShellNavigatingEventArgs args)
    {
        base.OnNavigating(args);
        var target = args.Target?.Location.OriginalString ?? string.Empty;
        if (session.IsSignedIn ||
            target.Contains("login", StringComparison.OrdinalIgnoreCase) ||
            target.Contains("settings", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (args.CanCancel)
        {
            args.Cancel();
        }

        Dispatcher.Dispatch(() => SafeUi.Run(() => AppNavigation.GoToAsync(AppNavigation.Login)));
    }

    public static string? LastRoute => Preferences.Default.Get<string?>(LastRouteKey, null);

    protected override void OnNavigated(ShellNavigatedEventArgs args)
    {
        base.OnNavigated(args);
        var location = args.Current?.Location.OriginalString;
        if (!string.IsNullOrEmpty(location) && !location.Contains("login", StringComparison.OrdinalIgnoreCase))
        {
            Preferences.Default.Set(LastRouteKey, location);
        }
    }

    /// <summary>
    /// Android "Nazad": a pushed page goes back, Podešavanja and Offline mape return to the
    /// screen they were opened from, another tab or screen goes to the home
    /// screen, and on the home screen the app only moves to the background, so navigation
    /// and the trip keep their state (the activity is not finished).
    /// </summary>
    protected override bool OnBackButtonPressed()
    {
        if (Navigation.NavigationStack.Count > 1 || Navigation.ModalStack.Count > 0)
        {
            return base.OnBackButtonPressed();
        }

        // A page may close its own panel first (route planner on the navigation screen).
        if (CurrentPage?.SendBackButtonPressed() == true)
        {
            return true;
        }

        var location = CurrentState?.Location.OriginalString ?? string.Empty;
        // Podešavanja / Offline mape: back to the screen they were opened from, like their arrow.
        if (AppNavigation.IsReturnScreen(location))
        {
            SafeUi.Run(() => AppNavigation.BackAsync());
            return true;
        }

        var onHome = location.EndsWith("dashboard-home", StringComparison.OrdinalIgnoreCase)
                     || location.Contains("login", StringComparison.OrdinalIgnoreCase);
        if (!onHome)
        {
            SafeUi.Run(() => AppNavigation.GoToAsync(AppNavigation.Dashboard));
            return true;
        }

#if ANDROID
        Platform.CurrentActivity?.MoveTaskToBack(true);
        return true;
#else
        return base.OnBackButtonPressed();
#endif
    }
}
