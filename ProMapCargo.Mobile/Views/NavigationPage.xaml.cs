using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Views;

public partial class MobileNavigationPage : ContentPage
{
    private const uint PanelEnterDurationMs = 220;
    private const uint PanelExitDurationMs = 180;

    private readonly NavigationViewModel viewModel;
    private readonly IMobileNotifier notifier;
    private readonly MobileServerEndpointService serverEndpointService;
    private readonly OfflineWebCache offlineWebCache;
    private bool pageActive;
    private int mapLoadAttempt;
    private bool mapReady;
    // The address the map was loaded from (null until it loaded); kept across tab switches.
    private string? loadedMapUrl;
    private bool routePopupOpen;
    private bool panelAnimating;
    private readonly NavigationMapState mapState = new();

    private string NavigationUrl => serverEndpointService.NavigationUrl;

    public MobileNavigationPage()
    {
        InitializeComponent();

        var services = Application.Current?.Handler?.MauiContext?.Services
            ?? IPlatformApplication.Current?.Services
            ?? throw new InvalidOperationException("MAUI service provider is unavailable.");

        viewModel = services
            .GetRequiredService<NavigationViewModel>();

        notifier = services
            .GetRequiredService<IMobileNotifier>();

        serverEndpointService = services
            .GetRequiredService<MobileServerEndpointService>();

        offlineWebCache = services
            .GetRequiredService<OfflineWebCache>();

        BindingContext = viewModel;

        NavigationMap.MapLoaded += OnMapLoaded;
        NavigationMap.PlaceTapped += OnPlaceTapped;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.RouteVisualizationChanged += OnRouteVisualizationChanged;

        RoutePopupPanel.IsVisible = false;
        RoutePopupPanel.Opacity = 0;
        RoutePopupPanel.TranslationY = 28;

        // An empty field shows the recent destinations as soon as it is tapped.
        StartEntry.Focused += (_, _) => viewModel.OnSearchFieldFocused("start");
        DestinationEntry.Focused += (_, _) => viewModel.OnSearchFieldFocused("destination");
        StartEntry.Completed += (_, _) => DestinationEntry.Focus();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        pageActive = true;
        mapState.ResetLocation();

        // Back from another tab: the map is still loaded, keep it (route, zoom, position)
        // instead of loading it again from the start.
        var keepMap = loadedMapUrl == NavigationUrl;
        if (keepMap)
        {
            mapReady = true;
            mapState.ForceRouteResend();
            LoadingOverlay.IsVisible = false;
        }
        else
        {
            mapReady = false;
            ShowMapLoading();

            // Several regional maps: serve the one covering the truck (or the planned route).
            var where = viewModel.CurrentLocation ?? viewModel.RouteStartPoint;
            offlineWebCache.PreferredPoint = where is null ? null : (where.Lat, where.Lon);
            offlineWebCache.InvalidateLocalMap();
            NavigationMap.Load(NavigationUrl);
        }

        StartThenFillAnimation();
        WatchRouteBans();

        var pendingRequest = NavigationRequests.Take();

        SafeUi.Run(async () =>
        {
            await viewModel.LoadInitialRouteAsync(hasPendingRequest: pendingRequest is not null);
            if (!pageActive)
            {
                // Left while loading: the GPS it took for guidance is given back.
                viewModel.StopGpsTracking();
                return;
            }

            await PushStateToMapAsync(force: true);

            // "Kuda idemo?" or a recent destination tapped on the home screen.
            // Keep the fresh request ahead of any stale saved route, so a newly assigned trip
            // never reuses the previous route from the device.
            if (pendingRequest is { } request)
            {
                await viewModel.ApplyRequestAsync(request);
            }
            else if (NavigationRequests.Peek() is { } laterRequest)
            {
                await viewModel.ApplyRequestAsync(laterRequest);
            }
        });
    }

    private static readonly TimeSpan BanCheckInterval = TimeSpan.FromMinutes(1);
    private bool watchingBans;

    private void WatchRouteBans()
    {
        if (watchingBans)
        {
            return;
        }

        watchingBans = true;
        Dispatcher.StartTimer(BanCheckInterval, () =>
        {
            if (!pageActive)
            {
                return watchingBans = false;
            }

            SafeUi.Run(async () =>
            {
                if (await viewModel.RefreshRouteBansAsync())
                {
                    await PushStateToMapAsync(force: true);
                }
            });
            return true;
        });
    }

    private const string ThenFillAnimationName = "ThenFill";

    // The "zatim" tile fills with Brand from the bottom and drains again, in a loop,
    // so the following maneuver catches the eye without words.
    private void StartThenFillAnimation()
    {
        this.AbortAnimation(ThenFillAnimationName);

        const double tileHeight = 40;
        var loop = new Animation
        {
            { 0, 0.5, new Animation(v => ThenFill.HeightRequest = v, 0, tileHeight, Easing.SinInOut) },
            { 0.5, 1, new Animation(v => ThenFill.HeightRequest = v, tileHeight, 0, Easing.SinInOut) },
        };

        loop.Commit(this, ThenFillAnimationName, 16, 2400, repeat: () => pageActive);
    }

    protected override void OnDisappearing()
    {
        this.AbortAnimation(ThenFillAnimationName);
        pageActive = false;
        mapReady = false;

        // A route being driven keeps its GPS (and with it rerouting and arrival) while the
        // driver looks at Poruke or the trip; only an idle navigation screen lets it go.
        if (!viewModel.IsGuiding)
        {
            viewModel.StopGpsTracking();
        }

        base.OnDisappearing();
    }

    private void OnMapLoaded(object? sender, bool loaded)
    {
        mapReady = loaded;
        mapState.ForceRouteResend();
        loadedMapUrl = mapReady ? NavigationUrl : null;

        if (mapReady)
        {
            // A route restored while the page was loading: its map may be another file.
            var end = viewModel.HasRoute ? viewModel.RouteDestinationPoint : null;
            var start = viewModel.CurrentLocation ?? viewModel.RouteStartPoint;
            if (end is not null &&
                offlineWebCache.SelectMapForRoute(start is null ? null : (start.Lat, start.Lon), (end.Lat, end.Lon)))
            {
                OnRetryMapClicked(null, EventArgs.Empty);
                return;
            }

            LoadingOverlay.IsVisible = false;
            // While online, store the label fonts so names show offline too.
            _ = offlineWebCache.PrefetchGlyphsAsync();
            SafeUi.Run(async () =>
            {
                await NavigationMap.PrepareAsync();
                await notifier.ShowSuccessAsync("Mapa za navigaciju je spremna.");
                await PushStateToMapAsync(force: true);
            });
            return;
        }

        ShowMapLoadError();
    }

    // The full-screen loading overlay takes every tap; if the map never loads (e.g.
    // a phone still pointing at the emulator address 10.0.2.2) it must turn into an
    // error with a way out, or no button on this screen works.
    private static readonly TimeSpan MapLoadTimeout = TimeSpan.FromSeconds(20);

    private void ShowMapLoading()
    {
        LoadingOverlay.IsVisible = true;
        LoadingPanel.IsVisible = true;
        LoadErrorPanel.IsVisible = false;

        var attempt = ++mapLoadAttempt;
        Dispatcher.DispatchDelayed(MapLoadTimeout, () =>
        {
            if (pageActive && !mapReady && attempt == mapLoadAttempt)
            {
                ShowMapLoadError();
            }
        });
    }

    private void ShowMapLoadError()
    {
        LoadingOverlay.IsVisible = true;
        LoadingPanel.IsVisible = false;
        LoadErrorPanel.IsVisible = true;
        // Without signal the stored copy is used; it exists once the app was online after
        // installation (start-up stores it), so this is the first start without a connection.
        LoadErrorText.Text = offlineWebCache.IsOffline
            ? "Nema veze sa serverom, a navigacija još nije sačuvana na telefonu. Pokrenite aplikaciju jednom " +
              "dok ste na mreži (sačuva se sama), uz instalirane offline mape."
            : $"Server {serverEndpointService.CurrentApiBaseUrl} nije dostupan. Proverite da li server radi i da li je " +
              "telefon na istoj mreži. Na telefonu unesite IP adresu računara (npr. https://rajcicrados.rs/promapcargo/), " +
              "adresa 10.0.2.2 radi samo u emulatoru.";
    }

    private void OnRetryMapClicked(object? sender, EventArgs e)
    {
        mapReady = false;
        loadedMapUrl = null;
        ShowMapLoading();
        // A new URL forces a real reload even when the address did not change.
        NavigationMap.Load($"{NavigationUrl}&t={DateTime.UtcNow.Ticks}");
    }

    private async void OnOpenServerSettingsClicked(object? sender, EventArgs e)
        => await AppNavigation.GoToAsync(AppNavigation.Settings);

    private void OnSuggestionClicked(object? sender, EventArgs e)
    {
        var suggestion = (sender as BindableObject)?.BindingContext as GeocodeResult;

        if (suggestion is null)
        {
            return;
        }

        if (viewModel.SelectSuggestionCommand.CanExecute(suggestion))
        {
            viewModel.SelectSuggestionCommand.Execute(suggestion);
            // Seen on the map before the route is calculated: the right one of several with the same name.
            NavigationMap.ShowTarget(new Maps.MapPlace("target", suggestion.Title, suggestion.Lat, suggestion.Lon), moveCamera: true);
        }
    }

    // TomTom-style recenter: snap the camera back to the truck and resume following
    // (a pan or pinch on the map pauses it). Rerouting stays automatic when off route.
    private void OnRecenterClicked(object? sender, EventArgs e) => SafeUi.Run(RecenterAsync);

    private async Task RecenterAsync()
    {
        if (!mapReady)
        {
            return;
        }

        if (!await viewModel.EnsureCurrentLocationAsync(showWarnings: true))
        {
            return;
        }

        await PushStateToMapAsync(force: true);

        try
        {
            if (!await NavigationMap.RecenterAsync() && viewModel.CurrentLocation is { } current)
            {
                await NavigationMap.ShowLocationAsync(current.Lat, current.Lon);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Recenter failed: {ex.Message}");
            await notifier.ShowInfoAsync("Centriranje nije uspelo. Sačekajte GPS lokaciju i pokušajte ponovo.");
        }
    }

    // Arrived: "Završi" closes the route without asking (the trip is done).
    private void OnFinishRouteClicked(object? sender, EventArgs e) => SafeUi.Run(async () =>
    {
        viewModel.ResetRoute();
        await PushStateToMapAsync(force: true);
    });

    // Route overview: "Kreni" hides the summary and follows the truck.
    private void OnStartGuidanceClicked(object? sender, EventArgs e) => SafeUi.Run(async () =>
    {
        viewModel.DismissRouteOverview();
        await RecenterAsync();
    });

    // Confirmed first: a tap by mistake while driving must not drop the guidance.
    private void OnResetRouteClicked(object? sender, EventArgs e) => SafeUi.Run(ResetRouteAsync);

    private async Task ResetRouteAsync()
    {
        if (!viewModel.HasRoute ||
            !await DisplayAlertAsync("Poništiti rutu?", "Navođenje se zaustavlja, a odredište se briše sa mape.", "Poništi", "Otkaži"))
        {
            return;
        }

        viewModel.ResetRoute();
        await PushStateToMapAsync(force: true);
    }

    private void OnRouteVisualizationChanged(object? sender, EventArgs e)
    {
        ClosePlaceCard();
        if (viewModel.HasRoute)
        {
            SafeUi.Run(ShowPlacesOnRouteAsync);
        }

        // A new route (or none): serve the installed map that covers the whole route, and
        // reload the map when that is another file than the one shown.
        var end = viewModel.HasRoute ? viewModel.RouteDestinationPoint : null;
        var start = viewModel.CurrentLocation ?? viewModel.RouteStartPoint;
        if (mapReady &&
            offlineWebCache.SelectMapForRoute(start is null ? null : (start.Lat, start.Lon), end is null ? null : (end.Lat, end.Lon)))
        {
            OnRetryMapClicked(null, EventArgs.Empty);
            return;
        }

        SafeUi.Run(async () =>
        {
            await PushStateToMapAsync(force: true);
            await WarnAboutBansOnRouteAsync(++banCheckVersion);
        });
    }

    // "Duž rute": what is ahead (fuel, truck stops and parking, border crossings); a pick drives there.
    private void OnAlongRouteClicked(object? sender, EventArgs e) => SafeUi.Run(async () =>
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var places = await viewModel.PlacesAheadAsync(timeout.Token);
        if (places.Count == 0)
        {
            await notifier.ShowInfoAsync("Duž rute nema pumpi ni parkinga za kamione u instaliranim offline regionima (Offline mape → Regioni).");
            return;
        }

        var lines = places.Select(item =>
        {
            var glyph = item.Place.Kind switch
            {
                ProMapCargo.OfflineRouting.PlaceKind.Fuel => "⛽",
                ProMapCargo.OfflineRouting.PlaceKind.TruckStop => "🚛",
                ProMapCargo.OfflineRouting.PlaceKind.TruckParking => "🅿️",
                _ => "🛂",
            };
            var ahead = item.AheadMeters < 1000 ? $"{item.AheadMeters:0} m" : $"{item.AheadMeters / 1000:0} km";
            // Time at a truck's average of 70 km/h on the way (M4).
            var minutes = (int)Math.Round(item.AheadMeters / 1000 / 70 * 60);
            var time = minutes < 60 ? $"~{Math.Max(1, minutes)} min" : $"~{minutes / 60} h {minutes % 60:00} min";
            return $"{glyph} {item.Place.Name} · za {ahead} ({time})";
        }).ToArray();

        var choice = await DisplayActionSheetAsync("Duž rute", "Zatvori", null, lines);
        var index = Array.IndexOf(lines, choice);
        if (index < 0)
        {
            return;
        }

        var place = places[index].Place;
        if (await DisplayAlertAsync(place.Name, "Voziti do ove tačke? Posle toga ponovo izaberite odredište ture.", "Vozi", "Otkaži"))
        {
            await viewModel.NavigateToPlaceAsync(place.Name, place.Lat, place.Lon);
        }
    });

    // ---- Places on the map ----

    private static readonly TimeSpan PlaceCardTime = TimeSpan.FromSeconds(15);
    private Maps.MapPlace? tappedPlace;
    private int placeCardVersion;
    private int placesVersion;

    // After the route is drawn: reading the place index must not hold it up.
    private async Task ShowPlacesOnRouteAsync()
    {
        var version = ++placesVersion;
        var places = await viewModel.PlacesOnRouteAsync(CancellationToken.None);
        if (version == placesVersion)
        {
            await MainThread.InvokeOnMainThreadAsync(() => NavigationMap.ShowPlaces(places));
        }
    }

    private void OnPlaceTapped(object? sender, Maps.MapPlace place)
    {
        // The planner is open: the map behind it is only looked at.
        if (viewModel.IsRouteInputVisible)
        {
            return;
        }

        tappedPlace = place;
        PlaceName.Text = string.IsNullOrWhiteSpace(place.Name) ? place.KindLabel : place.Name;
        PlaceDetail.Text = PlaceDistanceText(place) is { Length: > 0 } far ? $"{place.KindLabel} · {far}" : place.KindLabel;
        PlaceIcon.Source = $"place_{place.Kind switch
        {
            "fuel" or "parking" or "truckstop" or "border" or "warehouse" or "ban" => place.Kind,
            "limit" => "warning",
            _ => "pin",
        }}.png";
        PlaceDriveButton.IsVisible = !place.IsRestriction;
        PlaceCard.IsVisible = true;
        if (!place.IsRestriction)
        {
            NavigationMap.ShowTarget(place with { Kind = "target", Name = "" });
        }

        // It goes away by itself: while driving nobody should have to close it.
        var version = ++placeCardVersion;
        Dispatcher.DispatchDelayed(PlaceCardTime, () =>
        {
            if (version == placeCardVersion)
            {
                ClosePlaceCard();
            }
        });
    }

    private string PlaceDistanceText(Maps.MapPlace place)
    {
        if (place.AlongMeters is { } along && viewModel.MetersAhead(along) is { } ahead)
        {
            return ahead < -50 ? "prošli ste" : ahead < 50 ? "ovde" : $"za {Far(ahead)}";
        }

        return viewModel.CurrentLocation is { } here
            ? $"{Far(Location.CalculateDistance(here.Lat, here.Lon, place.Latitude, place.Longitude, DistanceUnits.Kilometers) * 1000)} vazdušno"
            : "";

        static string Far(double meters) => meters < 1000 ? $"{Math.Round(meters / 10) * 10:0} m" : $"{meters / 1000:0.#} km";
    }

    private void ClosePlaceCard()
    {
        placeCardVersion++;
        tappedPlace = null;
        PlaceCard.IsVisible = false;
        NavigationMap.ShowTarget(null);
    }

    private void OnPlaceCloseClicked(object? sender, EventArgs e) => ClosePlaceCard();

    private void OnPlaceDriveClicked(object? sender, EventArgs e) => SafeUi.Run(async () =>
    {
        if (tappedPlace is not { } place)
        {
            return;
        }

        var name = string.IsNullOrWhiteSpace(place.Name) ? place.KindLabel : place.Name;
        ClosePlaceCard();
        // Only a running route is lost by this, so only then it is asked.
        if (!viewModel.HasRoute ||
            await DisplayAlertAsync(name, "Voziti do ove tačke? Posle toga ponovo izaberite odredište ture.", "Vozi", "Otkaži"))
        {
            await viewModel.NavigateToPlaceAsync(name, place.Latitude, place.Longitude);
        }
    });

    private int banCheckVersion;
    private GeoPoint? lastMapCheckPoint;

    // The map knows the ban calendar and the country borders: ask it
    // whether the new route reaches a country while a truck ban is in force there. The
    // calendar may still be loading right after the page opened, so ask a few times.
    private async Task WarnAboutBansOnRouteAsync(int version)
    {
        for (var attempt = 0; attempt < 5 && pageActive && version == banCheckVersion; attempt++)
        {
            string? text = null;
            try
            {
                text = await NavigationMap.RouteBanWarningAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ban check failed: {ex.Message}");
            }

            if (text is not null)
            {
                if (text.Length > 0 && version == banCheckVersion)
                {
                    await notifier.ShowWarningAsync("Zabrana vožnje kamiona na ruti:\n" + text);
                }

                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(3));
        }
    }

    private void OnViewModelPropertyChanged(
        object? sender,
        System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is
            nameof(NavigationViewModel.CurrentLocation)
            or nameof(NavigationViewModel.RouteStartPoint)
            or nameof(NavigationViewModel.RouteDestinationPoint)
            or nameof(NavigationViewModel.NextManeuverIndex)
            or nameof(NavigationViewModel.NextManeuverDistanceText)
            or nameof(NavigationViewModel.StatusText)
            or nameof(NavigationViewModel.ErrorMessage))
        {
            _ = PushStateToMapAsync();
        }

        // GPS or the route arrived after the page opened: if another installed region covers
        // it, reload the map from that region (else the map stays empty there).
        // Checked again only after about a kilometre: the lookup reads the manifest and every
        // map file's header, and ran on the UI thread with every GPS fix.
        if (e.PropertyName is nameof(NavigationViewModel.CurrentLocation) or nameof(NavigationViewModel.RouteStartPoint) &&
            mapReady &&
            (viewModel.CurrentLocation ?? viewModel.RouteStartPoint) is { } where &&
            (lastMapCheckPoint is null || Location.CalculateDistance(lastMapCheckPoint.Lat, lastMapCheckPoint.Lon, where.Lat, where.Lon, DistanceUnits.Kilometers) > 1))
        {
            lastMapCheckPoint = where;
            if (offlineWebCache.SelectMapFor(where.Lat, where.Lon))
            {
                OnRetryMapClicked(null, EventArgs.Empty);
            }
        }

        if (e.PropertyName == nameof(NavigationViewModel.IsRouteInputVisible))
        {
            _ = ToggleRoutePopupAsync(viewModel.IsRouteInputVisible);
            if (!viewModel.IsRouteInputVisible)
            {
                // The place looked at while planning; with a new route the overview comes right after.
                NavigationMap.ShowTarget(null);
                if (!viewModel.IsRouteOverviewVisible)
                {
                    SafeUi.Run(async () => await NavigationMap.RecenterAsync());
                }
            }
            else
            {
                ClosePlaceCard();
            }
        }

        // Route overview: the whole route from above; closing it follows the truck again.
        if (e.PropertyName == nameof(NavigationViewModel.IsRouteOverviewVisible) && mapReady)
        {
            SafeUi.Run(async () =>
            {
                await PushStateToMapAsync(force: true);
                await (viewModel.IsRouteOverviewVisible ? NavigationMap.ShowOverviewAsync() : NavigationMap.RecenterAsync());
            });
        }
    }

    private async Task PushStateToMapAsync(bool force = false)
    {
        if (!pageActive || !mapReady)
        {
            return;
        }

        if (mapState.Next(viewModel, force) is not { } update)
        {
            return;
        }

        for (var attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (await NavigationMap.ApplyStateAsync(update))
                {
                    mapState.Delivered(update);
                    return;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Mobile navigation bridge error: {ex.Message}");
            }

            if (!pageActive)
            {
                return;
            }

            await Task.Delay(150);
        }
    }

    // "Nazad" closes the route planner first; the shell handles it otherwise.
    protected override bool OnBackButtonPressed()
    {
        if (viewModel.IsRouteInputVisible && viewModel.ToggleRouteInputCommand.CanExecute(null))
        {
            viewModel.ToggleRouteInputCommand.Execute(null);
            return true;
        }

        return false;
    }

    private async Task ToggleRoutePopupAsync(bool open)
    {
        if (panelAnimating || routePopupOpen == open)
        {
            return;
        }

        panelAnimating = true;

        try
        {
            if (open)
            {
                routePopupOpen = true;
                // The speed bubble and buttons would show through and catch taps next to the sheet.
                FloatingControls.IsVisible = false;
                RoutePopupPanel.IsVisible = true;
                RoutePopupPanel.InputTransparent = false;
                RoutePopupPanel.TranslationY = 28;
                RoutePopupPanel.Opacity = 0;

                await Task.WhenAll(
                    RoutePopupPanel.TranslateToAsync(0, 0, PanelEnterDurationMs, Easing.CubicOut),
                    RoutePopupPanel.FadeToAsync(1, PanelEnterDurationMs, Easing.CubicOut));

                return;
            }

            // Closing the sheet (also after a route is calculated) hides the keyboard.
            foreach (var entry in new[] { StartEntry, DestinationEntry })
            {
                if (entry.IsSoftInputShowing())
                {
                    await entry.HideSoftInputAsync(CancellationToken.None);
                }

                entry.Unfocus();
            }

            await Task.WhenAll(
                RoutePopupPanel.TranslateToAsync(0, 28, PanelExitDurationMs, Easing.CubicIn),
                RoutePopupPanel.FadeToAsync(0, PanelExitDurationMs, Easing.CubicIn));

            RoutePopupPanel.InputTransparent = true;
            RoutePopupPanel.IsVisible = false;
            FloatingControls.IsVisible = true;
            routePopupOpen = false;
        }
        finally
        {
            panelAnimating = false;
        }
    }

}
