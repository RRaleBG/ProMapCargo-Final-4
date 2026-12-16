using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;

namespace ProMapCargo.Mobile.ViewModels;

public partial class NavigationViewModel : ViewModelBase
{
    // Off route = farther than this from the route line for OffRouteFixesRequired fixes in a
    // row. 120 m let a truck on a parallel street or under an overpass count as "on route".
    private const double OffRouteThresholdMeters = 50;
    private const int OffRouteFixesRequired = 3;
    // A fix within this distance of the route line is matched onto it for guidance.
    private const double RouteMatchToleranceMeters = 50;
    private const double ManeuverArrivalThresholdMeters = 35;
    private const string MyLocationLabel = "Moja lokacija";
    // A maneuver counts as passed once the truck is this far beyond it along the route.
    private const double ManeuverPassedToleranceMeters = 10;
    private const string GpsHolder = "navigation";
    // Off route is judged against the part of the route from the truck to this far ahead.
    private const double RouteAheadWindowMeters = 2000;
    // Arrived: this close to the end of the route (along it, or in a straight line).
    private const double ArrivalMeters = 30;
    private bool lastFixPrecise = true;
    private bool hasArrived;
    private static readonly TimeSpan AutoRerouteCooldown = TimeSpan.FromSeconds(10);
    private readonly ApiClient apiClient;
    private readonly OfflineRoutingBundleService offlineRoutingBundleService;
    private readonly IMobileNotifier notifier;
    private readonly SavedRouteStore savedRouteStore;
    private readonly OfflineRoutingEngine offlineEngine;
    private readonly GpsTracker gpsTracker;
    private readonly TruckProfileProvider truckProfiles;
    private bool gpsHeld;
    private DateTimeOffset lastAutoRerouteAt = DateTimeOffset.MinValue;
    // Auto-reroute only after the truck has been on the route once: a route planned
    // from somewhere else (start typed in) must not be replaced from the GPS position.
    private bool hasBeenOnRoute;
    private int routeRequestVersion;
    private int routeCalculationsRunning;
    private int offRouteFixCount;
    private string startLatitude = string.Empty;
    private string startLongitude = string.Empty;
    private string destinationLatitude = string.Empty;
    private string destinationLongitude = string.Empty;
    private string profile = "truck";
    private bool avoidRestricted = true;
    private bool isBusy;
    private bool isRouteInputVisible;
    private bool autoRerouteEnabled = true;
    private bool voiceGuidanceEnabled = AppSettings.VoiceGuidance;
    private bool showRouteLayer = true;
    private bool showRestrictionsLayer = true;
    private bool showFleetLayer = true;
    private bool showPoiLayer = true;
    private bool isOffRoute;
    private bool isSpeakingPrompt;
    private double offRouteDistanceMeters;
    private int nextManeuverIndex;
    private double nextManeuverProgress;
    private double maneuverInitialDistanceMeters = 1;
    // Spoken guidance: once per maneuver at each of these distances (metres), like a car
    // navigator; the last one is "now". Between them the voice is silent.
    private static readonly double[] PromptDistances = [2000, 1000, 400, 150, 30];
    private int lastSpokenStage = -1;
    private int lastSpokenManeuverIndex = -1;
    private double nextManeuverDistanceMeters = double.NaN; // unknown until the first fix
    private CancellationTokenSource? speechCts;
    private Locale? serbianLocale;
    private string statusText = "Spremno za izračunavanje rute";
    private string? errorMessage;
    private string routeCode = "—";
    private string routeSummary = "Ruta još nije izračunata.";
    private string routeEngine = "Ruter: —";
    private string routeSafety = "Provera za kamion u toku";
    private string routeBanWarning = string.Empty;
    private string routeDiagnosticsSummary = "Nema dijagnostike.";
    private string routeStartSnap = "—";
    private string routeEndSnap = "—";
    private string routeFailureReason = "—";
    private string routeEstimatedArrival = "—";
    private string currentLocationText = "GPS: čeka se signal";
    private string selectedRoutingMode = "Auto";
    private string activeRoutingModeText = "Režim rutiranja: online";
    private bool offlineRoutingAvailable;
    private string offRouteStatusText = "Praćenje skretanja sa rute nije aktivno";
    private string nextManeuverInstruction = "Izračunajte rutu za početak navođenja";
    private string nextManeuverDistanceText = "—";
    private string nextManeuverType = "Nastavite pravo";
    private string nextManeuverKind = "continue";
    private string nextManeuverDistanceShort = "—";
    private string nextManeuverRoad = "Izračunajte rutu za početak navođenja";
    private string thenManeuverKind = "";
    private bool hasThenManeuver;
    private string remainingDistanceText = "—";
    private string remainingTimeText = "—";
    private string arrivalTimeText = "—";
    private double routeTotalDistanceMeters;
    private double routeTotalDurationSeconds;
    private string nextManeuverSymbol = "↑";
    private GeoPoint? routeStartPoint;
    private GeoPoint? routeDestinationPoint;
    private GeoPoint? currentLocation;
    private string startQuery = string.Empty;
    private string destinationQuery = string.Empty;
    private string activeField = "destination";
    // Field the shown suggestions were searched for (a tap must fill that field, not
    // whichever was edited last) and the name that belongs to the destination
    // coordinates (saved with the route and the recent destinations).
    private string suggestionsField = "destination";
    private string? destinationLabel;
    private bool suppressSearch;
    private CancellationTokenSource? searchCts;
    private string currentSpeedText = "0";
    private bool hasRoute;

    public NavigationViewModel(ApiClient apiClient, OfflineRoutingBundleService offlineRoutingBundleService, IMobileNotifier notifier, SavedRouteStore savedRouteStore, OfflineRoutingEngine offlineEngine, GpsTracker gpsTracker, TruckProfileProvider truckProfiles)
    {
        this.offlineEngine = offlineEngine;
        this.gpsTracker = gpsTracker;
        this.truckProfiles = truckProfiles;
        this.apiClient = apiClient;
        this.offlineRoutingBundleService = offlineRoutingBundleService;
        this.notifier = notifier;
        this.savedRouteStore = savedRouteStore;

        RouteHighlights = [];
        RouteManeuvers = [];
        RouteViolations = [];
        RoutePolylinePoints = [];
        LaneRibbon = [];

        CalculateRouteCommand = new Command(() => SafeUi.Run(() => CalculateRouteAsync()), () => !IsBusy);
        ToggleRouteInputCommand = new Command(ToggleRouteInput);
        RerouteCommand = new Command(() => SafeUi.Run(RerouteFromCurrentLocationAsync), () => !IsBusy);
        SpeakNextPromptCommand = new Command(async () => await SpeakNextPromptAsync(force: true));
        ToggleVoiceCommand = new Command(ToggleVoice);
        ToggleSimulationCommand = new Command(ToggleSimulation);

        RoutingModes = ["Auto", "Online", "Offline"];

        Suggestions = [];
        SelectSuggestionCommand = new Command<GeocodeResult>(SelectSuggestion);
        UseMyLocationCommand = new Command(() => SafeUi.Run(UseMyLocationAsync));
        SwapPointsCommand = new Command(SwapPoints);
    }

    public ObservableCollection<GeocodeResult> Suggestions { get; }

    public ICommand SelectSuggestionCommand { get; }

    public ICommand UseMyLocationCommand { get; }

    public ICommand SwapPointsCommand { get; }

    public bool HasSuggestions => Suggestions.Count > 0;

    public bool HasRoute
    {
        get => hasRoute;
        private set
        {
            if (SetProperty(ref hasRoute, value))
            {
                RaisePropertyChanged(nameof(IsGuiding));
                BiometricLock.NavigationActive = IsGuiding;
            }
        }
    }

    private bool isOverSpeedLimit;
    // Read once when navigation opens (the fleet record does not change while driving).
    private double maxSpeedKmh = TruckProfileProvider.DefaultMaxSpeedKmh;

    private string currentRoadName = string.Empty;

    /// <summary>Road being driven now (TomTom-style chip above the trip bar).</summary>
    public string CurrentRoadName
    {
        get => currentRoadName;
        private set
        {
            if (SetProperty(ref currentRoadName, value))
            {
                RaisePropertyChanged(nameof(HasCurrentRoadName));
            }
        }
    }

    public bool HasCurrentRoadName => !string.IsNullOrWhiteSpace(CurrentRoadName);

    /// <summary>
    /// The speed sign by the speedometer: the posted truck limit of the road being driven when the
    /// package has it (never above the truck's own maximum), else the truck's maximum from its profile.
    /// </summary>
    public string MaxSpeedText => $"{EffectiveSpeedLimitKmh:0}";

    /// <summary>The sign shows the road's posted limit (not only the truck's maximum).</summary>
    public bool HasRoadSpeedLimit => roadSpeedLimitKmh > 0;

    private double EffectiveSpeedLimitKmh => roadSpeedLimitKmh > 0 ? Math.Min(roadSpeedLimitKmh, maxSpeedKmh) : maxSpeedKmh;

    public bool IsOverSpeedLimit
    {
        get => isOverSpeedLimit;
        private set => SetProperty(ref isOverSpeedLimit, value);
    }

    public string CurrentSpeedText
    {
        get => currentSpeedText;
        private set => SetProperty(ref currentSpeedText, value);
    }

    public string StartQuery
    {
        get => startQuery;
        set
        {
            if (!SetProperty(ref startQuery, value)) return;
            if (suppressSearch) return;
            StartLatitude = string.Empty;
            StartLongitude = string.Empty;
            activeField = "start";
            _ = SearchAsync(value);
        }
    }

    public string DestinationQuery
    {
        get => destinationQuery;
        set
        {
            if (!SetProperty(ref destinationQuery, value)) return;
            if (suppressSearch) return;
            DestinationLatitude = string.Empty;
            DestinationLongitude = string.Empty;
            destinationLabel = null;
            activeField = "destination";
            _ = SearchAsync(value);
        }
    }

    public event EventHandler? RouteVisualizationChanged;

    public ObservableCollection<string> RouteHighlights { get; }

    public ObservableCollection<RouteManeuver> RouteManeuvers { get; }

    public ObservableCollection<RestrictionViolation> RouteViolations { get; }

    public ObservableCollection<GeoPoint> RoutePolylinePoints { get; }

    public ObservableCollection<LaneCue> LaneRibbon { get; }

    public IReadOnlyList<string> RoutingModes { get; }

    public ICommand CalculateRouteCommand { get; }

    public ICommand ToggleRouteInputCommand { get; }

    public ICommand RerouteCommand { get; }

    public ICommand SpeakNextPromptCommand { get; }

    /// <summary>The voice button on the map: guidance on / off (kept in Podešavanja too).</summary>
    public ICommand ToggleVoiceCommand { get; }

    public string VoiceButtonIcon => VoiceGuidanceEnabled ? "nav_voice.svg" : "nav_voice_off.svg";

    public string VoiceButtonText => VoiceGuidanceEnabled ? "Isključi glasovno navođenje" : "Uključi glasovno navođenje";

    public ICommand ToggleSimulationCommand { get; }

    // ---- Drive simulation (testing without driving) ----
    // Feeds positions along the calculated route once per second, like a GPS fix;
    // real GPS fixes are ignored while it runs.
    private const double SimulationSpeedMps = 50 / 3.6;
    private CancellationTokenSource? simulationCts;

    public bool IsSimulating => simulationCts is not null;

    public string SimulationButtonText => IsSimulating ? "Zaustavi simulaciju" : "Simuliraj vožnju";

    public string SimulationButtonIcon => IsSimulating ? "nav_simulate_stop.svg" : "nav_simulate.svg";

    /// <summary>
    /// Drops the current route (the "Reset" button on the map): guidance, destination,
    /// simulation and the saved trip, so the app does not bring it back on the next start.
    /// </summary>
    public void ResetRoute()
    {
        if (simulationCts is { } running)
        {
            running.Cancel();
            simulationCts = null;
            RaiseSimulationChanged();
        }

        ReplaceItems(RoutePolylinePoints, []);
        ReplaceItems(RouteManeuvers, []);
        ReplaceItems(RouteHighlights, []);
        ReplaceItems(RouteViolations, []);
        RouteDestinationPoint = null;
        HasRoute = false;
        HasArrived = false;
        IsRouteOverviewVisible = false;
        IsOffRoute = false;
        pendingTripLeg = null;
        firstFixTripLeg = null;
        savedRouteStore.Clear();
        UpdateTurnByTurnCard();
        RaisePropertyChanged(nameof(NextManeuverStepText));
        RouteVisualizationChanged?.Invoke(this, EventArgs.Empty);
        StatusText = "Ruta je poništena.";
    }

    public string StartLatitude
    {
        get => startLatitude;
        set => SetProperty(ref startLatitude, value);
    }

    public string StartLongitude
    {
        get => startLongitude;
        set => SetProperty(ref startLongitude, value);
    }

    public string DestinationLatitude
    {
        get => destinationLatitude;
        set => SetProperty(ref destinationLatitude, value);
    }

    public string DestinationLongitude
    {
        get => destinationLongitude;
        set => SetProperty(ref destinationLongitude, value);
    }

    public string Profile
    {
        get => profile;
        set => SetProperty(ref profile, value);
    }

    public bool AvoidRestricted
    {
        get => avoidRestricted;
        set => SetProperty(ref avoidRestricted, value);
    }

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (!SetProperty(ref isBusy, value))
            {
                return;
            }

            if (CalculateRouteCommand is Command calculateCommand)
            {
                calculateCommand.ChangeCanExecute();
            }

            if (RerouteCommand is Command rerouteCommand)
            {
                rerouteCommand.ChangeCanExecute();
            }
        }
    }

    public bool IsRouteInputVisible
    {
        get => isRouteInputVisible;
        private set
        {
            if (SetProperty(ref isRouteInputVisible, value))
            {
                RaisePropertyChanged(nameof(RouteInputButtonText));
            }
        }
    }

    public string RouteInputButtonText => IsRouteInputVisible ? "Sakrij planer" : "Planiraj rutu";

    // Trip: truck → loading first, then loading → unloading (the trip's own route).
    private sealed record TripLeg(GeoPoint Loading, string LoadingLabel, GeoPoint Destination, string DestinationLabel);

    private const double ApproachMinimumMeters = 300;
    private const double LoadingReachedMeters = 150;
    private TripLeg? pendingTripLeg;
    // A trip opened before the first GPS fix: decided on that fix (approach leg or not).
    private TripLeg? firstFixTripLeg;

    /// <summary>
    /// Runs a request from the home screen: open the planner, or route from the
    /// current position to a recent destination.
    /// </summary>
    public async Task ApplyRequestAsync(HomeNavigationRequest request)
    {
        if (request.Destination is { } destination)
        {
            savedRouteStore.Clear();
            suppressSearch = true;

            var destinationAddress = !string.IsNullOrWhiteSpace(destination.Address)
                ? destination.Address
                : destination.Title;
            var hasCoords = Math.Abs(destination.Latitude) > 0.000001 || Math.Abs(destination.Longitude) > 0.000001;

            DestinationQuery = destinationAddress;
            destinationLabel = destinationAddress;
            DestinationLatitude = hasCoords ? destination.Latitude.ToString("0.000000", CultureInfo.InvariantCulture) : string.Empty;
            DestinationLongitude = hasCoords ? destination.Longitude.ToString("0.000000", CultureInfo.InvariantCulture) : string.Empty;
            pendingTripLeg = null;
            firstFixTripLeg = null;
            if (request.Start is { } start)
            {
                // Trip from dispatch: the route starts at the loading address of the order.
                // Without coordinates (older orders) the address is looked up when calculating.
                var startHasCoords = Math.Abs(start.Latitude) > 0.000001 || Math.Abs(start.Longitude) > 0.000001;
                var startLabel = !string.IsNullOrWhiteSpace(start.Address) ? start.Address : start.Title;
                StartQuery = startLabel;
                StartLatitude = startHasCoords ? start.Latitude.ToString("0.000000", CultureInfo.InvariantCulture) : string.Empty;
                StartLongitude = startHasCoords ? start.Longitude.ToString("0.000000", CultureInfo.InvariantCulture) : string.Empty;

                // Where the truck is decides the first leg: wait a few seconds for a fix
                // (the trip is often opened right after the app starts).
                if (CurrentLocation is null && startHasCoords && hasCoords)
                {
                    suppressSearch = false;
                    // Plain await: the fields below are bound and must be set on the UI thread.
                    await EnsureCurrentLocationAsync(showWarnings: false);
                    suppressSearch = true;
                    if (CurrentLocation is null)
                    {
                        // Still no fix: the trip route goes ahead, and the first fix decides
                        // whether the truck must be guided to the loading place first.
                        firstFixTripLeg = new TripLeg(
                            new GeoPoint(start.Latitude, start.Longitude), startLabel,
                            new GeoPoint(destination.Latitude, destination.Longitude), destinationAddress);
                    }
                }

                // The truck is not at the loading place yet: guide it there first (from the GPS
                // position, with rerouting), then continue loading → unloading by itself.
                if (startHasCoords && hasCoords && CurrentLocation is { } truck &&
                    DistanceMeters(truck, new GeoPoint(start.Latitude, start.Longitude)) > ApproachMinimumMeters)
                {
                    pendingTripLeg = new TripLeg(
                        new GeoPoint(start.Latitude, start.Longitude), startLabel,
                        new GeoPoint(destination.Latitude, destination.Longitude), destinationAddress);
                    DestinationQuery = startLabel;
                    destinationLabel = startLabel;
                    DestinationLatitude = StartLatitude;
                    DestinationLongitude = StartLongitude;
                    StartQuery = MyLocationLabel;
                    StartLatitude = string.Empty;
                    StartLongitude = string.Empty;
                }
            }
            else
            {
                StartQuery = MyLocationLabel;
                StartLatitude = string.Empty;
                StartLongitude = string.Empty;
            }

            suppressSearch = false;

            await CalculateRouteAsync();

            // No route (e.g. no GPS fix indoors): show the planner with the destination
            // filled in and the error, so the driver can type a start instead.
            if (RoutePolylinePoints.Count == 0)
            {
                await MainThread.InvokeOnMainThreadAsync(() => IsRouteInputVisible = true);
            }

            return;
        }

        if (request.OpenPlanner)
        {
            IsRouteInputVisible = true;
        }
    }

    public bool AutoRerouteEnabled
    {
        get => autoRerouteEnabled;
        set => SetProperty(ref autoRerouteEnabled, value);
    }

    public string SelectedRoutingMode
    {
        get => selectedRoutingMode;
        set
        {
            if (SetProperty(ref selectedRoutingMode, value))
            {
                var effectiveMode = ResolveEffectiveRoutingMode();
                ActiveRoutingModeText = OfflineRoutingAvailable
                    ? $"Režim rutiranja: {effectiveMode} (offline paket spreman)"
                    : $"Režim rutiranja: {effectiveMode} (offline paket nije instaliran)";
            }
        }
    }

    public string ActiveRoutingModeText
    {
        get => activeRoutingModeText;
        private set => SetProperty(ref activeRoutingModeText, value);
    }

    public bool OfflineRoutingAvailable
    {
        get => offlineRoutingAvailable;
        private set => SetProperty(ref offlineRoutingAvailable, value);
    }

    public bool VoiceGuidanceEnabled
    {
        get => voiceGuidanceEnabled;
        set
        {
            if (!SetProperty(ref voiceGuidanceEnabled, value))
            {
                return;
            }

            AppSettings.VoiceGuidance = value;
            if (!value)
            {
                speechCts?.Cancel(); // stop the sentence being spoken
            }

            RaisePropertyChanged(nameof(VoiceButtonIcon));
            RaisePropertyChanged(nameof(VoiceButtonText));
        }
    }

    public bool ShowRouteLayer
    {
        get => showRouteLayer;
        set
        {
            if (SetProperty(ref showRouteLayer, value))
            {
                RouteVisualizationChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool ShowRestrictionsLayer
    {
        get => showRestrictionsLayer;
        set
        {
            if (SetProperty(ref showRestrictionsLayer, value))
            {
                RouteVisualizationChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool ShowFleetLayer
    {
        get => showFleetLayer;
        set
        {
            if (SetProperty(ref showFleetLayer, value))
            {
                RouteVisualizationChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool ShowPoiLayer
    {
        get => showPoiLayer;
        set
        {
            if (SetProperty(ref showPoiLayer, value))
            {
                RouteVisualizationChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public bool IsOffRoute
    {
        get => isOffRoute;
        private set => SetProperty(ref isOffRoute, value);
    }

    public double OffRouteDistanceMeters
    {
        get => offRouteDistanceMeters;
        private set => SetProperty(ref offRouteDistanceMeters, value);
    }

    public string OffRouteStatusText
    {
        get => offRouteStatusText;
        private set => SetProperty(ref offRouteStatusText, value);
    }

    public string CurrentLocationText
    {
        get => currentLocationText;
        private set => SetProperty(ref currentLocationText, value);
    }

    public string NextManeuverInstruction
    {
        get => nextManeuverInstruction;
        private set => SetProperty(ref nextManeuverInstruction, value);
    }

    public string NextManeuverDistanceText
    {
        get => nextManeuverDistanceText;
        private set => SetProperty(ref nextManeuverDistanceText, value);
    }

    public string NextManeuverType
    {
        get => nextManeuverType;
        private set => SetProperty(ref nextManeuverType, value);
    }

    // ---- TomTom-style guidance banner ----

    /// <summary>Raw maneuver type (left, slight-right, roundabout, arrive…) used to pick the banner icon.</summary>
    public string NextManeuverKind
    {
        get => nextManeuverKind;
        private set => SetProperty(ref nextManeuverKind, value);
    }

    /// <summary>Distance to the next maneuver without the "Za" prefix, e.g. "350 m" or "1,2 km".</summary>
    public string NextManeuverDistanceShort
    {
        get => nextManeuverDistanceShort;
        private set => SetProperty(ref nextManeuverDistanceShort, value);
    }

    /// <summary>Road the next maneuver leads onto; falls back to the instruction text.</summary>
    public string NextManeuverRoad
    {
        get => nextManeuverRoad;
        private set => SetProperty(ref nextManeuverRoad, value);
    }

    /// <summary>The maneuver after the next one, shown small as "zatim".</summary>
    public string ThenManeuverKind
    {
        get => thenManeuverKind;
        private set => SetProperty(ref thenManeuverKind, value);
    }

    public bool HasThenManeuver
    {
        get => hasThenManeuver;
        private set => SetProperty(ref hasThenManeuver, value);
    }

    public string RemainingDistanceText
    {
        get => remainingDistanceText;
        private set => SetProperty(ref remainingDistanceText, value);
    }

    public string RemainingTimeText
    {
        get => remainingTimeText;
        private set => SetProperty(ref remainingTimeText, value);
    }

    public string ArrivalTimeText
    {
        get => arrivalTimeText;
        private set => SetProperty(ref arrivalTimeText, value);
    }

    public string NextManeuverSymbol
    {
        get => nextManeuverSymbol;
        private set => SetProperty(ref nextManeuverSymbol, value);
    }

    public int NextManeuverIndex
    {
        get => nextManeuverIndex;
        private set => SetProperty(ref nextManeuverIndex, value);
    }

    public double NextManeuverProgress
    {
        get => nextManeuverProgress;
        private set => SetProperty(ref nextManeuverProgress, value);
    }

    public bool IsSpeakingPrompt
    {
        get => isSpeakingPrompt;
        private set => SetProperty(ref isSpeakingPrompt, value);
    }

    public string NextManeuverStepText => RouteManeuvers.Count == 0
        ? "Korak 0/0"
        : $"Korak {Math.Min(NextManeuverIndex, RouteManeuvers.Count)}/{RouteManeuvers.Count}";

    /// <summary>The truck reached the end of the route: guidance and rerouting stop, the arrival card shows.</summary>
    public bool HasArrived
    {
        get => hasArrived;
        private set
        {
            if (SetProperty(ref hasArrived, value))
            {
                RaisePropertyChanged(nameof(ArrivalTitle));
                RaisePropertyChanged(nameof(IsGuiding));
                BiometricLock.NavigationActive = IsGuiding;
            }
        }
    }

    private bool isRouteOverviewVisible;

    /// <summary>
    /// Route overview after a new route is planned (distance, time, arrival, truck check, then
    /// "Kreni"), like a truck navigator before departure. Closes by itself once the truck drives.
    /// </summary>
    public bool IsRouteOverviewVisible
    {
        get => isRouteOverviewVisible;
        private set => SetProperty(ref isRouteOverviewVisible, value);
    }

    public void DismissRouteOverview() => IsRouteOverviewVisible = false;

    /// <summary>A route is being driven (not yet arrived): the guidance banner shows.</summary>
    public bool IsGuiding => HasRoute && !HasArrived;

    public string ArrivalTitle => string.IsNullOrWhiteSpace(destinationLabel) ? "Stigli ste na odredište" : destinationLabel!;

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    public string? ErrorMessage
    {
        get => errorMessage;
        private set => SetProperty(ref errorMessage, value);
    }

    public string RouteCode
    {
        get => routeCode;
        private set => SetProperty(ref routeCode, value);
    }

    public string RouteSummary
    {
        get => routeSummary;
        private set => SetProperty(ref routeSummary, value);
    }

    public string RouteEngine
    {
        get => routeEngine;
        private set => SetProperty(ref routeEngine, value);
    }

    public string RouteSafety
    {
        get => routeSafety;
        private set => SetProperty(ref routeSafety, value);
    }

    /// <summary>"Zabrana vožnje · Hrvatska sub 12.12. 07:00–22:00 · ulazite oko 09:40": empty when the route meets no ban.</summary>
    public string RouteBanWarning
    {
        get => routeBanWarning;
        private set
        {
            if (SetProperty(ref routeBanWarning, value))
            {
                RaisePropertyChanged(nameof(HasRouteBanWarning));
            }
        }
    }

    public bool HasRouteBanWarning => !string.IsNullOrEmpty(RouteBanWarning);

    public string RouteDiagnosticsSummary
    {
        get => routeDiagnosticsSummary;
        private set => SetProperty(ref routeDiagnosticsSummary, value);
    }

    public string RouteStartSnap
    {
        get => routeStartSnap;
        private set => SetProperty(ref routeStartSnap, value);
    }

    public string RouteEndSnap
    {
        get => routeEndSnap;
        private set => SetProperty(ref routeEndSnap, value);
    }

    public string RouteFailureReason
    {
        get => routeFailureReason;
        private set => SetProperty(ref routeFailureReason, value);
    }

    public string RouteEstimatedArrival
    {
        get => routeEstimatedArrival;
        private set => SetProperty(ref routeEstimatedArrival, value);
    }

    public GeoPoint? RouteStartPoint
    {
        get => routeStartPoint;
        private set => SetProperty(ref routeStartPoint, value);
    }

    public GeoPoint? RouteDestinationPoint
    {
        get => routeDestinationPoint;
        private set => SetProperty(ref routeDestinationPoint, value);
    }

    public GeoPoint? CurrentLocation
    {
        get => currentLocation;
        private set => SetProperty(ref currentLocation, value);
    }

    /// <param name="hasPendingRequest">
    /// A new destination was already taken from <see cref="NavigationRequests"/> by the page:
    /// the saved route of the previous trip must not be restored under it.
    /// </param>
    public async Task LoadInitialRouteAsync(bool hasPendingRequest = false)
    {
        maxSpeedKmh = truckProfiles.Get().MaxSpeedKmh;
        RaisePropertyChanged(nameof(MaxSpeedText));

        // Load the offline package in the background, so the first search or route
        // without signal does not wait for it (reading it takes a few seconds).
        _ = Task.Run(() => offlineEngine.EnsureLoadedAsync(CurrentLocation));

        // Guidance survives an app restart without signal, but a brand-new destination
        // requested from the trip/dashboard must always win over the stale last route.
        if (!HasRoute && !hasPendingRequest && NavigationRequests.Peek() is null && savedRouteStore.Load() is { } saved)
        {
            await MainThread.InvokeOnMainThreadAsync(() => RestoreSavedRoute(saved));
        }

        await RefreshRoutingModeAsync();
        await StartGpsTrackingAsync();

        if (CurrentLocation is null)
        {
            await EnsureCurrentLocationAsync(showWarnings: false).ConfigureAwait(false);
        }

        if (CurrentLocation is not null && string.IsNullOrEmpty(StartLatitude))
        {
            await UseMyLocationAsync().ConfigureAwait(false);
        }
    }

    private double[] routeCumulativeMeters = [];
    private int routeCumulativeForCount = -1;
    private int lastProgressSegment;
    private double[] maneuverAlongMeters = [];

    private double smoothedSpeedKph;
    private GeoPoint? speedSamplePoint;
    private DateTimeOffset speedSampleAt;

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

/// <summary>One lane in the lane bar: arrow and colours (recommended lanes in the brand colour).</summary>
public sealed record LaneCue(string Symbol, Color FillColor, Color StrokeColor, Color TextColor)
{
    public LaneCue(string symbol, string fill, string stroke, string text)
        : this(symbol, Color.FromArgb(fill), Color.FromArgb(stroke), Color.FromArgb(text))
    {
    }
}
