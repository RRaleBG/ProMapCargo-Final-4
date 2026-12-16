using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Windows.Input;
using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile.ViewModels;

/// <summary>A stop of the driver's trip as shown on the home screen.</summary>
public sealed record TripStopItem(
    Guid Id,
    int Sequence,
    string Title,
    string Detail,
    string StatusText,
    bool IsDone,
    bool IsNext,
    bool IsLast);

/// <summary>A tile of the home screen (Brzi pristup); Key is handled by DashboardPage.</summary>
public sealed record HomeAction(string Key, string Title, string Detail, string Icon, bool Highlight = false);

public sealed record DriverTripListItem(
    Guid Id,
    string Title,
    string Route,
    string StatusText,
    string TimelineText,
    string FinancialText,
    bool IsCurrent,
    DriverPortalTripSummary Source,
    ICommand OpenTripDetailsCommand);

/// <summary>
/// Home screen: search, the driver's trip (stops, arrival and completion, break, incident,
/// a route sent by dispatch), recent destinations, truck profile and driving bans. The trip
/// is kept on the phone, so it is shown without signal; actions need the server.
/// </summary>
public sealed class DashboardViewModel : ViewModelBase
{
    private readonly ApiClient apiClient;
    private readonly OfflineWebCache offlineWebCache;
    private readonly OfflineRoutingBundleService offlineBundles;
    private readonly MobileSessionService sessionService;
    private readonly IMobileNotifier notifier;
    private readonly DriverPortalStore portalStore;
    private readonly SavedRouteStore savedRouteStore;
    private readonly GpsTelemetryUploader telemetry;
    private readonly StopArrivalMonitor arrivalMonitor;
    private readonly TruckProfileProvider truckProfiles;
    private readonly DocumentReminders documentReminders;
    private readonly ChatClient chat;
    private readonly DrivingTimeTracker drivingTime;
    private readonly StopActionQueue stopActions;
    private readonly DeliveryProofQueue proofs;
    private string? announcedBundleVersion;

    private CancellationTokenSource? loadCancellationTokenSource;
    private readonly SemaphoreSlim loadGate = new(1, 1);
    private bool isBusy;
    private bool isActionRunning;
    private bool isOffline;
    private bool isNotDriver;
    private string statusText = "Spremno";
    private string fleetSummary = string.Empty;
    private DriverPortal? portal;
    private DateTimeOffset? portalSavedAt;
    private TruckBanSummary.Result truckBans = TruckBanSummary.Build(TruckBanSummary.LoadSaved(), DateTimeOffset.Now);

    public DashboardViewModel(
        ApiClient apiClient,
        MobileSessionService sessionService,
        IMobileNotifier notifier,
        OfflineWebCache offlineWebCache,
        OfflineRoutingBundleService offlineBundles,
        DriverPortalStore portalStore,
        SavedRouteStore savedRouteStore,
        GpsTelemetryUploader telemetry,
        StopArrivalMonitor arrivalMonitor,
        TruckProfileProvider truckProfiles,
        DocumentReminders documentReminders,
        ChatClient chat,
        DrivingTimeTracker drivingTime,
        StopActionQueue stopActions,
        DeliveryProofQueue proofs)
    {
        this.proofs = proofs;
        this.offlineBundles = offlineBundles;
        this.offlineWebCache = offlineWebCache;
        this.apiClient = apiClient;
        this.sessionService = sessionService;
        this.notifier = notifier;
        this.portalStore = portalStore;
        this.savedRouteStore = savedRouteStore;
        this.telemetry = telemetry;
        this.arrivalMonitor = arrivalMonitor;
        this.truckProfiles = truckProfiles;
        this.documentReminders = documentReminders;
        this.chat = chat;
        this.drivingTime = drivingTime;
        this.stopActions = stopActions;
        // Actions kept without signal were sent: the server's trip again.
        stopActions.Sent += (_, _) => SafeUi.Run(() => LoadPortalAsync(CancellationToken.None));
        drivingTime.Changed += (_, _) => MainThread.BeginInvokeOnMainThread(BuildHomeActions);
        // Arrived automatically at 200 m: show the stop as reached.
        arrivalMonitor.ArrivalRecorded += (_, _) => SafeUi.Run(() => LoadPortalAsync(CancellationToken.None));

        RefreshCommand = new Command(async () =>
        {
            await LoadAsync();
            IsPullRefreshing = false;
        }, () => !IsBusy);
        SignInCommand = new Command(async () => await AppNavigation.GoToAsync(AppNavigation.Login));
        NavigateToNextStopCommand = new Command(NavigateToNextStop, () => NextStop?.Latitude is not null && NextStop.Longitude is not null);
        CallDispatchCommand = new Command(CallDispatch);
        OpenTripDetailsCommand = new Command<DriverTripListItem>(OpenTripDetails);
        BuildHomeActions();

        telemetry.StatusChanged += (_, _) => RaisePropertyChanged(nameof(GpsStatusText));
    }

    public ICommand RefreshCommand { get; }

    public ICommand SignInCommand { get; }

    public ICommand NavigateToNextStopCommand { get; }

    public ICommand CallDispatchCommand { get; }

    public ICommand OpenTripDetailsCommand { get; }

    /// <summary>Places the driver routed to, newest first (TomTom-style recents).</summary>
    public ObservableCollection<RecentDestination> Recents { get; } = new();

    public ObservableCollection<TripStopItem> Stops { get; } = new();

    public ObservableCollection<DriverTripListItem> DriverTrips { get; } = new();

    public bool HasRecents => Recents.Count > 0;

    public bool HasDriverTrips => DriverTrips.Count > 0;

    // The app sends no truck profile, so routing uses the server default
    // (RoutingController: 40 t, 4.0 m high, 2.55 m wide, 16.5 m long).
    // Routes are planned for the trip's vehicle (TruckProfileProvider), else the default truck.
    public string TruckProfileText => truckProfiles.Get().Text;

    public string TruckProfileBadge => truckProfiles.Get().Badge;

    // ---- Header ----

    public string WelcomeText => sessionService.CurrentSession?.User.DisplayName is { Length: > 0 } displayName
        ? $"Zdravo, {displayName.Split(' ')[0]}"
        : "Dobrodošli";

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    public bool IsOffline
    {
        get => isOffline;
        private set
        {
            if (SetProperty(ref isOffline, value))
            {
                RaisePropertyChanged(nameof(ConnectionText));
            }
        }
    }

    public string ConnectionText => IsOffline ? "Bez veze" : "Na mreži";

    // ---- Trip card ----

    public bool IsSignedIn => sessionService.IsSignedIn;

    public bool ShowSignIn => !sessionService.IsSignedIn;

    public bool ShowNotDriver => sessionService.IsSignedIn && isNotDriver;

    public bool HasTrip => sessionService.IsSignedIn && portal?.Trip is not null;

    public bool ShowNoTrip => sessionService.IsSignedIn && !isNotDriver && portal is not null && portal.Trip is null;

    private DriverPortalTrip? Trip => portal?.Trip;

    public string TripTitle => Trip is { } trip ? $"Tura {trip.TripNumber}" : string.Empty;

    public string TripRoute => Trip?.Route is { Length: > 0 } route ? route : "Ruta nije određena";

    public string TripStatusText => Trip is null ? string.Empty : Trip.Status switch
    {
        "Planned" => "Planirana",
        "Active" => DescribeState(Trip.State),
        "Paused" => "Pauza",
        "Completed" => "Završena",
        "Cancelled" => "Otkazana",
        _ => Trip.Status,
    };

    public bool IsTripActive => Trip?.Status == "Active";

    public bool IsTripPaused => Trip?.Status == "Paused";

    public bool IsTripPlanned => Trip?.Status == "Planned";

    public bool CanPause => IsTripActive || IsTripPaused;

    public string PauseButtonText => IsTripPaused ? "Nastavi vožnju" : "Pauza";

    public double TripProgress => Math.Clamp((Trip?.RouteProgressPercent ?? 0) / 100, 0, 1);

    public string TripProgressText
    {
        get
        {
            var stops = portal?.Stops ?? [];
            var done = stops.Count(stop => stop.Status is "Completed" or "Skipped");
            return stops.Count == 0 ? $"{Math.Round(TripProgress * 100)}%" : $"{done} od {stops.Count} stanica";
        }
    }

    public string TripDetailText
    {
        get
        {
            var parts = new List<string>();
            if (Trip?.Vehicle is { Length: > 0 } vehicle) parts.Add(Trip.Trailer is { Length: > 0 } trailer ? $"{vehicle} + {trailer}" : vehicle);
            if (Trip?.PlannedArrivalAt is { } eta) parts.Add($"dolazak {eta.ToLocalTime():dd.MM. HH:mm}");
            // The trip budget is for dispatch (hidden from drivers on the web too); the driver sees his earning and advance.
            return string.Join(" · ", parts);
        }
    }

    /// <summary>The number the driver shows at a Polish roadside check, or that there is none yet.</summary>
    public string TripRmpdText => Trip?.Rmpd is not { } rmpd ? string.Empty
        : rmpd.Number is { Length: > 0 } number ? $"RMPD (Poljska): {number}"
        : "RMPD (Poljska): prijava još nije registrovana";

    public string TripNotesText => string.IsNullOrWhiteSpace(portal?.Notes) ? "Nema posebnih napomena za vozača." : portal.Notes!;

    public string TripFinancialSummary
    {
        get
        {
            var financial = portal?.Financial;
            if (financial is null)
            {
                return "Troškovi nisu dostupni.";
            }

            return $"Troškovi {FormatMoney(financial.SpentAmount, financial.Currency)} · vozač platio {FormatMoney(financial.DriverPaidAmount, financial.Currency)}";
        }
    }

    public string TripEarningsSummary
    {
        get
        {
            var financial = portal?.Financial;
            if (financial is null)
            {
                return "Zarada nije dostupna.";
            }

            var earning = (financial.TransportPrice is decimal price ? $"Cena ture {FormatMoney(price, financial.Currency)} · " : "") +
                          (financial.DriverEarningAmount is decimal amount ? $"Zarada {FormatMoney(amount, financial.Currency)} · " : "");
            return $"{earning}Dnevnice {FormatMoney(financial.AllowanceAmount, financial.Currency)} · isplaćeno {FormatMoney(financial.PaidOutAmount, financial.Currency)} · na čekanju {FormatMoney(financial.PendingAmount, financial.Currency)}{Environment.NewLine}{AdvanceText(financial)}";
        }
    }

    // The advance against the business expenses the driver paid himself.
    private static string AdvanceText(DriverPortalFinancial financial)
    {
        var advances = new[]
        {
            AdvanceCurrencyText(financial.AdvanceAmountEur, financial.AdvanceSpentAmountEur, financial.AdvanceBalanceEur, "EUR"),
            AdvanceCurrencyText(financial.AdvanceAmountRsd, financial.AdvanceSpentAmountRsd, financial.AdvanceBalanceRsd, "RSD"),
        }.Where(x => x is not null).ToList();
        if (advances.Count > 0) return string.Join(Environment.NewLine, advances);

        if (financial.AdvanceAmount is not decimal advance)
        {
            return $"Bez akontacije · vaši poslovni troškovi {FormatMoney(financial.AdvanceSpentAmount, financial.Currency)}";
        }

        var balance = financial.AdvanceBalance ?? 0;
        var settlement = balance > 0
            ? $"vraćate {FormatMoney(balance, financial.Currency)}"
            : balance < 0 ? $"firma vam duguje {FormatMoney(-balance, financial.Currency)}" : "izmireno";
        return $"Akontacija {FormatMoney(advance, financial.Currency)} · opravdano {FormatMoney(financial.AdvanceSpentAmount, financial.Currency)} · {settlement}";
    }

    private static string? AdvanceCurrencyText(decimal? amount, decimal spent, decimal? balance, string currency)
    {
        if (amount is not decimal value) return null;
        var remaining = balance ?? value - spent;
        var settlement = remaining > 0
            ? $"vraćate {FormatMoney(remaining, currency)}"
            : remaining < 0 ? $"firma vam duguje {FormatMoney(-remaining, currency)}" : "izmireno";
        return $"Akontacija {FormatMoney(value, currency)} · opravdano {FormatMoney(spent, currency)} · {settlement}";
    }

    public string EuStaySummary => portal?.EuStay?.StatusText ?? "EU 90/180 pregled nije dostupan.";

    public string EuStayDetailText
    {
        get
        {
            var euStay = portal?.EuStay;
            if (euStay is null)
            {
                return string.Empty;
            }

            var countries = euStay.Countries is { Count: > 0 } list ? string.Join(", ", list) : "bez EU segmenata";
            return $"{euStay.DaysUsed}/90 dana · preostaje {euStay.DaysRemaining} · period {euStay.WindowStart:dd.MM.yyyy} - {euStay.WindowEnd:dd.MM.yyyy} · {countries}";
        }
    }

    public string CostLedgerSummary => portal?.Financial?.Costs is { Count: > 0 } costs
        ? string.Join(Environment.NewLine, costs.Take(4).Select(cost => $"{cost.Category}: {FormatMoney(cost.Amount, cost.Currency)} · {cost.PaymentMethod ?? "nepoznato"}{(string.IsNullOrWhiteSpace(cost.Location) ? string.Empty : $" · {cost.Location}")}"))
        : "Još nema unetih troškova za ovu turu.";

    public string VehicleRepairsSummary => portal?.VehicleRepairs is { Count: > 0 } repairs
        ? string.Join(Environment.NewLine, repairs.Take(5).Select(repair => $"{repair.Title ?? repair.Kind ?? "Stavka"}: {repair.Status ?? "—"}{(repair.Cost is { } cost ? $" · {FormatMoney(cost, repair.Currency ?? "EUR")}" : string.Empty)}"))
        : "Nema prijavljenih popravki ili beleški za vozilo.";

    /// <summary>When the trip was loaded; says so when it is the saved copy (no signal).</summary>
    public string PortalUpdatedText => portalSavedAt is not { } at
        ? string.Empty
        : IsOffline
            ? $"Sačuvano {at.ToLocalTime():dd.MM. HH:mm} · bez veze"
            : $"Osveženo {at.ToLocalTime():HH:mm}";

    public DriverPortalStop? NextStop => portal?.Stops?.FirstOrDefault(stop => stop.Id == portal.NextStopId);

    public bool HasNextStop => HasTrip && NextStop is not null;

    public string NextStopTitle => NextStop is { } stop ? StopTitle(stop) : string.Empty;

    public string NextStopDetail => NextStop is { } stop ? StopDetail(stop) : string.Empty;

    public string NextStopActionText => NextStop?.Status is "Arrived" or "InService" ? "Završi stanicu" : "Stigao sam";

    public bool CanNavigateToNextStop => NextStop?.Latitude is not null && NextStop.Longitude is not null;

    public bool HasPendingRoute => portal?.PendingRoute is not null;

    public string PendingRouteText => portal?.PendingRoute is { } pending
        ? $"Dispečer je poslao rutu {(pending.SentAt ?? pending.CreatedAt).ToLocalTime():dd.MM. HH:mm}. Prihvatate li je?"
        : string.Empty;

    public bool HasDispatchPhone => !string.IsNullOrWhiteSpace(portal?.DispatchPhone);

    public string GpsStatusText => telemetry.StatusText;

    public bool IsActionRunning
    {
        get => isActionRunning;
        private set => SetProperty(ref isActionRunning, value);
    }

    // ---- Other cards ----

    /// <summary>Fleet numbers for dispatchers and administrators (a driver sees the trip instead).</summary>
    public string FleetSummary
    {
        get => fleetSummary;
        private set
        {
            if (SetProperty(ref fleetSummary, value))
            {
                RaisePropertyChanged(nameof(HasFleetSummary));
            }
        }
    }

    public bool HasFleetSummary => !string.IsNullOrEmpty(FleetSummary);

    public string TruckBansSummary => truckBans.Summary;

    public string TruckBansBadge => truckBans.Badge;

    public bool TruckBanActiveNow => truckBans.ActiveNow;

    public string DrivingTimeDetails => drivingTime.Details;

    public string TruckBansDetails => truckBans.Details;

    // Only pull-to-refresh shows the RefreshView spinner: while a RefreshView is
    // refreshing, Android blocks every tap on the page, so the automatic load on
    // opening the screen must not use it (buttons seemed dead for seconds).
    private bool isPullRefreshing;

    public bool IsPullRefreshing
    {
        get => isPullRefreshing;
        set => SetProperty(ref isPullRefreshing, value);
    }

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (SetProperty(ref isBusy, value) && RefreshCommand is Command command)
            {
                command.ChangeCanExecute();
            }
        }
    }

    public void ReloadRecents()
    {
        ReplaceItems(Recents, RecentDestinations.Load());
        RaisePropertyChanged(nameof(HasRecents));
    }

    public async Task LoadAsync()
    {
        // A newer load (page shown again) replaces this one; the replaced load
        // must neither report "cancelled" nor clean up the newer one's state.
        loadCancellationTokenSource?.Cancel();
        var loadCts = new CancellationTokenSource();
        loadCancellationTokenSource = loadCts;

        try
        {
            await loadGate.WaitAsync(loadCts.Token).ConfigureAwait(false);
            try
            {
                await SetBusyAsync(true).ConfigureAwait(false);
                var cancellationToken = loadCts.Token;
                await sessionService.RestoreAsync(cancellationToken).ConfigureAwait(false);
                var currentUser = sessionService.CurrentSession?.User;

                // What is on the phone first: the saved trip and ban calendar (no signal needed).
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    StatusText = "Učitavanje…";
                    ApplyTruckBans(TruckBanSummary.LoadSaved());
                    if (portal is null && currentUser?.Id is { } userId && portalStore.Load(userId) is { } saved)
                    {
                        ApplyPortal(saved.Portal, saved.SavedAt);
                    }

                    RaiseSessionProperties();
                });

                // Without signal every request would hang until its timeout (and keep
                // threads busy); check once, quickly, and skip the sync when there is no server.
                if (!await apiClient.IsServerReachableAsync(TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false))
                {
                    offlineWebCache.MarkOffline();
                    await MainThread.InvokeOnMainThreadAsync(() =>
                    {
                        IsOffline = true;
                        RaisePropertyChanged(nameof(PortalUpdatedText));
                        StatusText = "Bez veze sa serverom · prikazani su sačuvani podaci";
                    });
                    return;
                }

                await MainThread.InvokeOnMainThreadAsync(() => IsOffline = false);

                if (currentUser is not null)
                {
                    await LoadPortalAsync(cancellationToken).ConfigureAwait(false);
                }

                await LoadTruckBansAsync(cancellationToken).ConfigureAwait(false);

                // Documents running out: a phone notification (once a day at most).
                _ = Task.Run(documentReminders.CheckAsync);

                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    RaiseSessionProperties();
                    StatusText = sessionService.IsSignedIn
                        ? $"Sinhronizovano u {DateTime.Now:HH:mm}"
                        : "Niste prijavljeni · navigacija i mape rade i bez naloga";
                });

                // The offline routing package is rebuilt on the server after a map update;
                // remind once per version to download it while there is a connection.
                if (await offlineBundles.FindNewerOnServerAsync(cancellationToken).ConfigureAwait(false) is { } newer &&
                    newer.Version != announcedBundleVersion)
                {
                    announcedBundleVersion = newer.Version;
                    await notifier.ShowInfoAsync($"Nova verzija offline paketa „{newer.DisplayName}“ (Offline mape → Regioni).").ConfigureAwait(false);
                }
            }
            finally
            {
                if (ReferenceEquals(loadCancellationTokenSource, loadCts))
                {
                    loadCancellationTokenSource = null;
                    await SetBusyAsync(false).ConfigureAwait(false);
                }

                loadGate.Release();
            }
        }
        catch (OperationCanceledException) when (loadCts.IsCancellationRequested)
        {
            // Superseded by a newer load: nothing to report.
        }
        catch (Exception ex)
        {
            await MainThread.InvokeOnMainThreadAsync(() => StatusText = $"Sinhronizacija nije uspela: {ApiClient.DescribeError(ex)}");
        }
        finally
        {
            loadCts.Dispose();
        }
    }

    private async Task LoadPortalAsync(CancellationToken cancellationToken)
    {
        // Proofs of delivery kept without signal go as soon as the server answers again.
        _ = proofs.FlushAsync();
        try
        {
            var loaded = await apiClient.GetDriverPortalAsync(cancellationToken).ConfigureAwait(false);
            if (loaded is not null && sessionService.CurrentSession?.User.Id is { } userId)
            {
                portalStore.Save(loaded, userId);
            }

            isNotDriver = false;
            await MainThread.InvokeOnMainThreadAsync(() => ApplyPortal(loaded, DateTimeOffset.Now));
            await ApplyTrackingAsync().ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(() => FleetSummary = string.Empty);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
        {
            // Dispatcher or administrator: no trip of their own, the fleet in one line instead.
            isNotDriver = true;
            await telemetry.SetTripAsync(null, null, running: false).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(() => ApplyPortal(null, null));
            if (sessionService.IsDispatch)
            {
                // Messages of all drivers live (badge on Poruke, notifications) from the home screen on.
                _ = chat.StartDispatchAsync();
                _ = chat.RefreshUnreadAsync(CancellationToken.None);
            }
            else
            {
                // Any other account: its private messages live (badge on Poruke, notifications).
                _ = chat.StartPlainAsync();
                _ = chat.RefreshUnreadAsync(CancellationToken.None);
            }

            await LoadFleetSummaryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Administrator / dispatcher on the phone: the whole company instead of one driver's trip.</summary>
    public bool IsDispatch => sessionService.IsDispatch;

    // Upravljanje tiles, each only with its permission (the server checks again).
    public bool ShowManage => sessionService.IsSignedIn && (sessionService.CanManageFleet || sessionService.CanManageFinance || sessionService.CanManageUsers);

    public bool CanManageFleet => sessionService.CanManageFleet;

    public bool CanManageFinance => sessionService.CanManageFinance;

    public bool CanManageUsers => sessionService.CanManageUsers;

    /// <summary>Brzi pristup: the tiles this role can use, in the order a driver or dispatcher needs them.</summary>
    public ObservableCollection<HomeAction> HomeActions { get; } = [];

    public string HomeActionsTitle => !sessionService.IsSignedIn ? "Bez prijave"
        : sessionService.IsAdministrator ? "Administrator"
        : sessionService.IsDispatch ? "Dispečer"
        : "Vozač";

    private bool homeVisible = true;
    private int mailUnread;

    /// <summary>Unread mail for the "Mail" tile (accounts connected on the web).</summary>
    public async Task RefreshMailAsync()
    {
        if (!sessionService.IsSignedIn || !sessionService.Can("mail.use"))
        {
            return;
        }

        try
        {
            var count = await apiClient.GetMailUnreadAsync(CancellationToken.None).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                if (count == mailUnread) return;
                mailUnread = count;
                BuildHomeActions();
            });
        }
        catch (Exception)
        {
            // No signal: the tile keeps the last count.
        }
    }

    private HomeAction MailAction() => new("mail", Localization.Loc.T("Mail"),
        mailUnread > 0 ? $"{mailUnread} {Localization.Loc.T("nepročitano")}" : Localization.Loc.T("Pošta firme"), "ic_mail.svg", mailUnread > 0);
    private bool homeActionsPending;

    /// <summary>
    /// The home page tells when it is on screen. Off screen (another page, app in the background)
    /// Android may already have released the tiles' views; rebuilding them then crashed the app
    /// (ObjectDisposedException in BorderHandler, once a minute from the driving-time update).
    /// </summary>
    public void SetHomeVisible(bool visible)
    {
        homeVisible = visible;
        if (visible && homeActionsPending)
        {
            BuildHomeActions();
        }
    }

    private void BuildHomeActions()
    {
        // The first fill always runs (an empty grid has no views to release).
        if (HomeActions.Count > 0 && (!homeVisible || !AppLifecycle.InForeground))
        {
            homeActionsPending = true;
            return;
        }

        homeActionsPending = false;
        var actions = new List<HomeAction>();
        var ees = portal?.EuStay;
        var eesDetail = ees is null ? "90/180 dana" : $"{ees.DaysUsed}/90 dana";
        var eesAlert = ees is not null && ees.DaysRemaining <= 30;

        if (!sessionService.IsSignedIn)
        {
            actions.Add(new("navigation", Localization.Loc.T("Navigacija"), Localization.Loc.T("Ruta za kamion"), "ic_tab_navigation.svg", true));
            actions.Add(new("maps", Localization.Loc.T("Mape"), Localization.Loc.T("Offline, bez signala"), "ic_map.svg"));
            actions.Add(new("bans", Localization.Loc.T("Zabrane"), TruckBansBadge, "ic_ban.svg"));
            actions.Add(new("login", Localization.Loc.T("Prijava"), Localization.Loc.T("Tura i dispečer"), "ic_tab_profile.svg"));
            actions.Add(new("settings", Localization.Loc.T("Podešavanja"), Localization.Loc.T("Server, glas"), "ic_settings.svg"));
        }
        else if (sessionService.IsDispatch && !sessionService.IsDriver)
        {
            actions.Add(new("trip", Localization.Loc.T("Ture firme"), Localization.Loc.T("Sve ture"), "ic_tab_trip.svg", true));
            if (sessionService.CanCreateTrips)
            {
                actions.Add(new("new-trip", Localization.Loc.T("Nova tura"), Localization.Loc.T("Dodeli vozaču"), "ic_tab_trip.svg"));
            }

            actions.Add(new("fleet-map", Localization.Loc.T("Flota uživo"), Localization.Loc.T("Vozila na mapi"), "ic_map.svg"));
            actions.Add(new("messages", Localization.Loc.T("Poruke"), Localization.Loc.T("Svi korisnici"), "ic_tab_messages.svg"));
            if (sessionService.Can("mail.use")) actions.Add(MailAction());
            actions.Add(new("ees", Localization.Loc.T("EES vozača"), Localization.Loc.T("90/180 po vozaču"), "ic_truck.svg"));
            if (sessionService.CanManageFleet)
            {
                actions.Add(new("manage:fleet", Localization.Loc.T("Flota"), Localization.Loc.T("Vozila"), "ic_truck.svg"));
                actions.Add(new("manage:drivers", Localization.Loc.T("Vozači"), Localization.Loc.T("Profili"), "ic_tab_profile.svg"));
            }

            if (sessionService.CanManageFinance)
            {
                actions.Add(new("manage:finance", Localization.Loc.T("Finansije"), Localization.Loc.T("Troškovi"), "ic_receipt.svg"));
            }

            if (sessionService.CanManageUsers)
            {
                actions.Add(new("manage:users", Localization.Loc.T("Korisnici"), Localization.Loc.T("Uloge i prava"), "ic_tab_profile.svg"));
            }

            actions.Add(new("navigation", Localization.Loc.T("Navigacija"), Localization.Loc.T("Ruta za kamion"), "ic_tab_navigation.svg"));
            actions.Add(new("bans", Localization.Loc.T("Zabrane"), TruckBansBadge, "ic_ban.svg"));
            actions.Add(new("maps", Localization.Loc.T("Mape"), Localization.Loc.T("Offline, bez signala"), "ic_map.svg"));
            actions.Add(new("settings", Localization.Loc.T("Podešavanja"), Localization.Loc.T("Server, glas"), "ic_settings.svg"));
        }
        else
        {
            actions.Add(new("navigation", Localization.Loc.T("Navigacija"), HasNextStop ? Localization.Loc.T("Do sledeće stanice") : Localization.Loc.T("Ruta za kamion"), "ic_tab_navigation.svg", true));
            actions.Add(new("trip", Localization.Loc.T("Moja tura"), HasTrip ? TripStatusText : Localization.Loc.T("Nema ture"), "ic_tab_trip.svg"));
            actions.Add(new("driving", Localization.Loc.T("Vožnja"), drivingTime.Summary, "ic_tab_navigation.svg"));
            actions.Add(new("ees", Localization.Loc.T("EES 90/180"), eesDetail, "ic_truck.svg", eesAlert));
            actions.Add(new("expenses", Localization.Loc.T("Troškovi"), Localization.Loc.T("Slikaj račun"), "ic_receipt.svg"));
            actions.Add(new("vehicle-check", Localization.Loc.T("Provera vozila"), Localization.Loc.T("Pre polaska"), "ic_truck.svg"));
            actions.Add(new("messages", Localization.Loc.T("Poruke"), Localization.Loc.T("Svi korisnici"), "ic_tab_messages.svg"));
            if (sessionService.Can("mail.use")) actions.Add(MailAction());
            actions.Add(new("history", Localization.Loc.T("Istorija"), Localization.Loc.T("Ture i zarada"), "ic_tab_trip.svg"));
            actions.Add(new("maps", Localization.Loc.T("Mape"), Localization.Loc.T("Offline, bez signala"), "ic_map.svg"));
            actions.Add(new("call", Localization.Loc.T("Pozovi"), Localization.Loc.T("Dispečera"), "ic_phone.svg"));
            actions.Add(new("settings", Localization.Loc.T("Podešavanja"), Localization.Loc.T("Server, glas"), "ic_settings.svg"));
        }

        // Clear and refill: replacing one item inside the FlexLayout (build 37) left the grid empty.
        if (!actions.SequenceEqual(HomeActions))
        {
            ReplaceItems(HomeActions, actions);
        }

        RaisePropertyChanged(nameof(HomeActionsTitle));
    }

    public ICommand OpenManageCommand { get; } = new Command<string>(mode =>
        SafeUi.Run(() => AppNavigation.GoToAsync(AppNavigation.GetManageRoute(mode))));

    public string NotDriverTitle => sessionService.IsDispatch
        ? (sessionService.IsAdministrator ? "Administrator · cela firma" : "Dispečer · cela firma")
        : "Nalog nije povezan sa vozačem";

    public string NotDriverText => sessionService.IsDispatch
        ? "Tura: sve ture firme sa detaljima. Poruke: razgovor sa svakim vozačem. Navigacija i offline mape rade kao i za vozača."
        : "Ovaj nalog nema profil vozača. Profil pravi dispečer na webu (Vozači → Novi vozač).";

    private async Task LoadFleetSummaryAsync(CancellationToken cancellationToken)
    {
        try
        {
            var vehicles = apiClient.CountAsync("api/business/vehicles", cancellationToken);
            var orders = apiClient.CountAsync("api/business/orders", cancellationToken);
            var trips = apiClient.CountAsync("api/business/trips", cancellationToken);
            await Task.WhenAll(vehicles, orders, trips).ConfigureAwait(false);
            var summary = $"{vehicles.Result} vozila · {orders.Result} naloga · {trips.Result} tura";
            await MainThread.InvokeOnMainThreadAsync(() => FleetSummary = summary);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException && !cancellationToken.IsCancellationRequested)
        {
            // Optional line: left out when the lists cannot be read (never fails the whole screen).
        }
    }

    // A running trip keeps the GPS on and sends the truck's position to dispatch; the next
    // planned stop is watched for the automatic arrival at 200 m.
    private async Task ApplyTrackingAsync()
    {
        var trip = portal?.Trip;
        var vehicleId = trip?.VehicleId ?? portal?.Driver?.CurrentVehicleId;
        var running = trip?.Status is "Active" or "Paused";
        await telemetry.SetTripAsync(trip is null ? null : vehicleId, trip?.Id, running).ConfigureAwait(false);

        // Messages from dispatch arrive live (and as a notification) on every screen.
        if (portal?.Driver?.Id is { } driverId)
        {
            _ = chat.StartAsync(driverId);
            _ = chat.RefreshUnreadAsync(CancellationToken.None);
        }

        // Planned: arrival at 200 m; already there: completion when the truck leaves.
        var stop = running && NextStop is { Status: "Planned" or "Arrived" or "InService" } next ? next : null;
        await arrivalMonitor.WatchAsync(stop?.Id, stop?.Latitude, stop?.Longitude, stop is null ? null : StopTitle(stop), arrived: stop?.Status is "Arrived" or "InService").ConfigureAwait(false);
    }

    private void ApplyPortal(DriverPortal? value, DateTimeOffset? savedAt)
    {
        // Stops done without signal show as done until the server has them.
        value = stopActions.Apply(value);
        portal = value;
        portalSavedAt = savedAt;

        var stops = value?.Stops ?? [];
        ReplaceItems(Stops, stops.Select((stop, index) => new TripStopItem(
            stop.Id,
            stop.Sequence,
            StopTitle(stop),
            StopDetail(stop),
            StopStatus(stop),
            stop.Status is "Completed" or "Skipped",
            stop.Id == value?.NextStopId,
            index == stops.Count - 1)));

        var allTrips = value?.Trips ?? [];
        ReplaceItems(DriverTrips, allTrips.Select(MapDriverTrip));

        (NavigateToNextStopCommand as Command)?.ChangeCanExecute();
        foreach (var name in new[]
                 {
                     nameof(HasTrip), nameof(ShowNoTrip), nameof(ShowNotDriver), nameof(TripTitle), nameof(TripRoute),
                     nameof(TripStatusText), nameof(IsTripActive), nameof(IsTripPaused), nameof(IsTripPlanned),
                     nameof(CanPause), nameof(PauseButtonText), nameof(TripProgress), nameof(TripProgressText),
                     nameof(TripDetailText), nameof(TripRmpdText), nameof(TripNotesText), nameof(TripFinancialSummary), nameof(TripEarningsSummary), nameof(EuStaySummary), nameof(EuStayDetailText), nameof(CostLedgerSummary), nameof(HasDriverTrips), nameof(VehicleRepairsSummary), nameof(PortalUpdatedText), nameof(HasNextStop), nameof(NextStopTitle),
                     nameof(NextStopDetail), nameof(NextStopActionText), nameof(CanNavigateToNextStop),
                     nameof(HasPendingRoute), nameof(PendingRouteText), nameof(HasDispatchPhone), nameof(GpsStatusText),
                     nameof(TruckProfileText), nameof(TruckProfileBadge),
                  })
        {
            RaisePropertyChanged(name);
        }

        BuildHomeActions();
    }

    private void RaiseSessionProperties()
    {
        RaisePropertyChanged(nameof(WelcomeText));
        RaisePropertyChanged(nameof(IsSignedIn));
        RaisePropertyChanged(nameof(ShowSignIn));
        RaisePropertyChanged(nameof(ShowNotDriver));
        RaisePropertyChanged(nameof(NotDriverTitle));
        RaisePropertyChanged(nameof(NotDriverText));
        RaisePropertyChanged(nameof(ShowManage));
        RaisePropertyChanged(nameof(CanManageFleet));
        RaisePropertyChanged(nameof(CanManageFinance));
        RaisePropertyChanged(nameof(CanManageUsers));
        RaisePropertyChanged(nameof(ShowNoTrip));
        RaisePropertyChanged(nameof(HasTrip));
        RaisePropertyChanged(nameof(GpsStatusText));
        BuildHomeActions();
    }

    // ---- Driver actions (need the server; the page asks for confirmation first) ----

    public Task NextStopActionAsync()
    {
        if (NextStop is not { } stop)
        {
            return Task.CompletedTask;
        }

        var arrive = stop.Status is not ("Arrived" or "InService");
        return StopActionAsync(stop, arrive);
    }

    // Arrival and completion also work without signal: kept on the phone with their time and
    // sent when the connection is back (StopActionQueue); the trip shows them done at once.
    private async Task StopActionAsync(DriverPortalStop stop, bool arrive)
    {
        if (IsActionRunning)
        {
            return;
        }

        try
        {
            await MainThread.InvokeOnMainThreadAsync(() => IsActionRunning = true);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var sent = await stopActions.SendOrQueueAsync(stop.Id, arrive, timeout.Token).ConfigureAwait(false);
            var done = arrive ? $"Dolazak na „{StopTitle(stop)}“ je evidentiran." : $"Stanica „{StopTitle(stop)}“ je završena.";
            if (sent)
            {
                await notifier.ShowSuccessAsync(done).ConfigureAwait(false);
                await LoadPortalAsync(CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                await notifier.ShowInfoAsync($"{done} Nema signala: sačuvano na telefonu, šalje se dispečeru kad se veza vrati.").ConfigureAwait(false);
                await MainThread.InvokeOnMainThreadAsync(() => ApplyPortal(portal, portalSavedAt));
            }
        }
        catch (Exception ex)
        {
            await notifier.ShowErrorAsync(ApiClient.DescribeError(ex)).ConfigureAwait(false);
        }
        finally
        {
            await MainThread.InvokeOnMainThreadAsync(() => IsActionRunning = false);
        }
    }

    public Task StartTripAsync()
        => Trip is { } trip
            ? RunActionAsync(async ct =>
            {
                await apiClient.StartTripAsync(trip.Id, ct).ConfigureAwait(false);
                savedRouteStore.Clear();
            }, "Tura je započeta. Srećan put!")
            : Task.CompletedTask;

    public Task TogglePauseAsync()
        => RunActionAsync(ct => apiClient.TogglePauseAsync(ct), IsTripPaused ? "Pauza je završena." : "Pauza je započeta.");

    public Task AcceptRouteAsync()
        => portal?.PendingRoute is { } pending
            ? RunActionAsync(ct => apiClient.AcceptRouteAsync(pending.Id, ct), "Ruta je prihvaćena.")
            : Task.CompletedTask;

    public Task RejectRouteAsync(string? reason)
        => portal?.PendingRoute is { } pending
            ? RunActionAsync(ct => apiClient.RejectRouteAsync(pending.Id, reason, ct), "Ruta je odbijena. Dispečer je obavešten.")
            : Task.CompletedTask;

    public Task ReportIncidentAsync(string message, bool critical)
        => RunActionAsync(ct => apiClient.ReportIncidentAsync(message, critical ? "Critical" : "Warning", ct), "Incident je prijavljen dispečeru.");

    public Task SubmitExpenseAsync(string category, decimal amount, string paymentMethod, string? cardLabel, string? location, string? notes, byte[]? receiptBytes, string? receiptFileName, string? receiptContentType)
    {
        if (Trip is null)
        {
            return Task.CompletedTask;
        }

        return RunActionAsync(async ct =>
        {
            await apiClient.AddTripCostAsync(new DriverExpenseDraft(
                category,
                Trip.Id,
                amount,
                DateTimeOffset.Now,
                location,
                NextStop?.CountryCode,
                paymentMethod,
                string.Equals(paymentMethod, "cash", StringComparison.OrdinalIgnoreCase) ? null : cardLabel,
                null,
                null,
                null,
                portal?.Driver?.CurrentVehicleId ?? Trip.VehicleId,
                notes,
                receiptBytes,
                receiptFileName,
                receiptContentType), ct).ConfigureAwait(false);
        }, "Trošak je poslat dispečeru na proveru.");
    }

    public string NextStopConfirmText => NextStop is { } stop ? $"{NextStopActionText}: {StopTitle(stop)}?" : string.Empty;

    private async Task RunActionAsync(Func<CancellationToken, Task> action, string successMessage)
    {
        if (IsActionRunning)
        {
            return;
        }

        if (IsOffline)
        {
            await notifier.ShowWarningAsync("Nema veze sa serverom. Pokušajte kad se veza vrati.").ConfigureAwait(false);
            return;
        }

        try
        {
            await MainThread.InvokeOnMainThreadAsync(() => IsActionRunning = true);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await action(timeout.Token).ConfigureAwait(false);
            await notifier.ShowSuccessAsync(successMessage).ConfigureAwait(false);
            await LoadPortalAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await notifier.ShowErrorAsync(ApiClient.DescribeError(ex)).ConfigureAwait(false);
        }
        finally
        {
            await MainThread.InvokeOnMainThreadAsync(() => IsActionRunning = false);
        }
    }

    private void NavigateToNextStop()
    {
        // Until loading: from the loading address of the order to the next stop (unloading).
        var (start, destination) = TripRoutePoints.For(portal?.Stops ?? [], NextStop);
        if (destination is not { Latitude: { } lat, Longitude: { } lon } stop)
        {
            return;
        }

        savedRouteStore.Clear();
        NavigationRequests.RouteTo(
            new RecentDestination(StopTitle(stop), lat, lon, DateTimeOffset.Now, StopAddress(stop)),
            start is null
                ? null
                : new RecentDestination(StopTitle(start), start.Latitude ?? 0, start.Longitude ?? 0, DateTimeOffset.Now, StopAddress(start)));
        SafeUi.Run(() => AppNavigation.GoToAsync(AppNavigation.Navigation));
    }

    private void OpenTripDetails(DriverTripListItem? trip)
    {
        if (trip is null)
        {
            return;
        }

        SafeUi.Run(() => AppNavigation.GoToAsync(AppNavigation.GetTripDetailsRoute(trip.Id)));
    }

    private void CallDispatch()
    {
        if (portal?.DispatchPhone is not { Length: > 0 } phone)
        {
            SafeUi.Run(() => notifier.ShowInfoAsync("Broj dispečera nije unet u podešavanjima firme."));
            return;
        }

        try
        {
            if (PhoneDialer.Default.IsSupported)
            {
                PhoneDialer.Default.Open(phone);
            }
        }
        catch (Exception)
        {
            SafeUi.Run(() => notifier.ShowInfoAsync($"Dispečer: {phone}"));
        }
    }

    // ---- Truck bans ----

    private void ApplyTruckBans(TruckBanCalendar? calendar)
    {
        truckBans = TruckBanSummary.Build(calendar, DateTimeOffset.Now);
        RaisePropertyChanged(nameof(TruckBansSummary));
        RaisePropertyChanged(nameof(TruckBansBadge));
        BuildHomeActions();
        RaisePropertyChanged(nameof(TruckBanActiveNow));
        RaisePropertyChanged(nameof(TruckBansDetails));
    }

    private async Task LoadTruckBansAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (await apiClient.GetTruckBansAsync(cancellationToken).ConfigureAwait(false) is { } calendar)
            {
                TruckBanSummary.Save(calendar);
                await MainThread.InvokeOnMainThreadAsync(() => ApplyTruckBans(calendar));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            // Keep the saved calendar; it is re-evaluated against the clock.
            await MainThread.InvokeOnMainThreadAsync(() => ApplyTruckBans(TruckBanSummary.LoadSaved()));
        }
    }

    // ---- Texts ----

    private static string StopTitle(DriverPortalStop stop)
        => !string.IsNullOrWhiteSpace(stop.Name) ? stop.Name : stop.City ?? $"Stanica {stop.Sequence}";

    private static string StopAddress(DriverPortalStop stop) => !string.IsNullOrWhiteSpace(stop.Address) ? stop.Address! : !string.IsNullOrWhiteSpace(stop.Name) ? stop.Name : stop.City ?? $"Stanica {stop.Sequence}";

    private static string StopDetail(DriverPortalStop stop)
    {
        var parts = new List<string> { StopType(stop.Type) };
        if (!string.IsNullOrWhiteSpace(stop.City) && !string.Equals(stop.City, stop.Name, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(stop.CountryCode is { Length: > 0 } country ? $"{stop.City}, {country}" : stop.City);
        }

        if (stop.CompletedAt is { } completed) parts.Add($"završeno {completed.ToLocalTime():HH:mm}");
        else if (stop.ArrivedAt is { } arrived) parts.Add($"stigao {arrived.ToLocalTime():HH:mm}");
        else if (stop.PlannedAt is { } planned) parts.Add($"plan {planned.ToLocalTime():dd.MM. HH:mm}");
        return string.Join(" · ", parts);
    }

    private static string StopType(string type) => type switch
    {
        "Loading" => "Utovar",
        "Unloading" => "Istovar",
        "LoadingAndUnloading" => "Utovar i istovar",
        "Border" => "Granica",
        "Rest" => "Odmor",
        "Fuel" => "Gorivo",
        _ => "Stanica",
    };

    private static string StopStatus(DriverPortalStop stop) => stop.Status switch
    {
        "Arrived" => "Na stanici",
        "InService" => "U toku",
        "Completed" => "Završeno",
        "Skipped" => "Preskočeno",
        _ => "Planirano",
    };

    private DriverTripListItem MapDriverTrip(DriverPortalTripSummary trip)
    {
        var status = string.IsNullOrWhiteSpace(trip.Status)
            ? "Nepoznato"
            : trip.Status switch
            {
                "Planned" => "Planirana",
                "Active" => DescribeState(trip.State),
                "Paused" => "Pauza",
                "Completed" => "Završena",
                "Cancelled" => "Otkazana",
                _ => trip.Status
            };

        var timeline = trip.StartedAt ?? trip.PlannedStartAt;
        var timelineText = timeline is { } at
            ? $"{(trip.StartedAt is null ? "Polazak" : "Krenuo")} {at.ToLocalTime():dd.MM. HH:mm}"
            : "Vreme nije definisano";

        var currentTripId = Trip?.Id;
        return new DriverTripListItem(
            trip.Id,
            string.IsNullOrWhiteSpace(trip.TripNumber) ? "Tura" : $"Tura {trip.TripNumber}",
            string.IsNullOrWhiteSpace(trip.Route) ? "Ruta nije definisana" : trip.Route,
            status,
            timelineText,
            $"Trošak {FormatMoney(trip.Spent, portal?.Financial?.Currency ?? "EUR")}",
            currentTripId.HasValue && currentTripId.Value == trip.Id,
            trip,
            OpenTripDetailsCommand);
    }

    private static string DescribeState(string? state) => state switch
    {
        "Loading" => "Utovar",
        "Loaded" => "Utovareno",
        "Unloading" => "Istovar",
        "ApproachingStop" => "Prilazi stanici",
        "AtStop" => "Na stanici",
        "Waiting" => "Čeka",
        "BorderCrossing" => "Granični prelaz",
        _ => "U vožnji",
    };

    private static string FormatMoney(decimal amount, string? currency)
        => $"{amount.ToString("N2", CultureInfo.GetCultureInfo("sr-Latn-RS"))} {currency ?? "EUR"}";

    private Task SetBusyAsync(bool value) => MainThread.InvokeOnMainThreadAsync(() => IsBusy = value);

    private static void ReplaceItems<T>(ObservableCollection<T> target, IEnumerable<T> source)
    {
        target.Clear();
        foreach (var item in source)
        {
            target.Add(item);
        }
    }
}
