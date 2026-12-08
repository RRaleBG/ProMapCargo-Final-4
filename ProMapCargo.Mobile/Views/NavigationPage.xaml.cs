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
    private bool webViewReady;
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

        NavigationWebView.Navigated += OnWebViewNavigated;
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
            webViewReady = true;
            mapState.ForceRouteResend();
            LoadingOverlay.IsVisible = false;
        }
        else
        {
            webViewReady = false;
            ShowMapLoading();

            // Several regional maps: serve the one covering the truck (or the planned route).
            var where = viewModel.CurrentLocation ?? viewModel.RouteStartPoint;
            offlineWebCache.PreferredPoint = where is null ? null : (where.Lat, where.Lon);
            offlineWebCache.InvalidateLocalMap();
            NavigationWebView.Source = NavigationUrl;
        }

        StartThenFillAnimation();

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

            await PushStateToWebAsync(force: true);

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
        webViewReady = false;

        // A route being driven keeps its GPS (and with it rerouting and arrival) while the
        // driver looks at Poruke or the trip; only an idle navigation screen lets it go.
        if (!viewModel.IsGuiding)
        {
            viewModel.StopGpsTracking();
        }

        base.OnDisappearing();
    }

    private void OnWebViewNavigated(object? sender, WebNavigatedEventArgs e)
    {
        webViewReady = e.Result == WebNavigationResult.Success;
        mapState.ForceRouteResend();
        loadedMapUrl = webViewReady ? NavigationUrl : null;

        if (webViewReady)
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
                await ApplyEmbeddedMobileLayoutTweaksAsync();
                await notifier.ShowSuccessAsync("Mapa za navigaciju je spremna.");
                await PushStateToWebAsync(force: true);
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
            if (pageActive && !webViewReady && attempt == mapLoadAttempt)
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
              "telefon na istoj mreži. Na telefonu unesite IP adresu računara (npr. http://192.168.1.10:8080/), " +
              "adresa 10.0.2.2 radi samo u emulatoru.";
    }

    private void OnRetryMapClicked(object? sender, EventArgs e)
    {
        webViewReady = false;
        loadedMapUrl = null;
        ShowMapLoading();
        // A new URL forces a real reload even when the address did not change.
        NavigationWebView.Source = $"{NavigationUrl}&t={DateTime.UtcNow.Ticks}";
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
        }
    }

    // TomTom-style recenter: snap the camera back to the truck and resume following
    // (a pan or pinch on the map pauses it). Rerouting stays automatic when off route.
    private void OnRecenterClicked(object? sender, EventArgs e) => SafeUi.Run(RecenterAsync);

    private async Task RecenterAsync()
    {
        if (!webViewReady)
        {
            return;
        }

        if (!await viewModel.EnsureCurrentLocationAsync(showWarnings: true))
        {
            return;
        }

        await PushStateToWebAsync(force: true);

        try
        {
            var result = await NavigationWebView.EvaluateJavaScriptAsync("window.proMapMobile?.recenter?.() ?? false;");
            if (!string.Equals(result, "true", StringComparison.OrdinalIgnoreCase) && viewModel.CurrentLocation is { } current)
            {
                await NavigationWebView.EvaluateJavaScriptAsync(
                    $"window.proMapMobile?.updateLocation?.({{ latitude: {current.Lat.ToString(System.Globalization.CultureInfo.InvariantCulture)}, longitude: {current.Lon.ToString(System.Globalization.CultureInfo.InvariantCulture)}, follow: true }}) ?? false;");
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
        await PushStateToWebAsync(force: true);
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
        await PushStateToWebAsync(force: true);
    }

    private void OnRouteVisualizationChanged(object? sender, EventArgs e)
    {
        // A new route (or none): serve the installed map that covers the whole route, and
        // reload the map when that is another file than the one shown.
        var end = viewModel.HasRoute ? viewModel.RouteDestinationPoint : null;
        var start = viewModel.CurrentLocation ?? viewModel.RouteStartPoint;
        if (webViewReady &&
            offlineWebCache.SelectMapForRoute(start is null ? null : (start.Lat, start.Lon), end is null ? null : (end.Lat, end.Lon)))
        {
            OnRetryMapClicked(null, EventArgs.Empty);
            return;
        }

        SafeUi.Run(async () =>
        {
            await PushStateToWebAsync(force: true);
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
            await viewModel.NavigateToPlaceAsync(place);
        }
    });

    private int banCheckVersion;
    private GeoPoint? lastMapCheckPoint;

    // The map knows the ban calendar and the country borders (promap-truck-bans.js): ask it
    // whether the new route reaches a country while a truck ban is in force there. The
    // calendar may still be loading right after the page opened, so ask a few times.
    private async Task WarnAboutBansOnRouteAsync(int version)
    {
        for (var attempt = 0; attempt < 5 && pageActive && version == banCheckVersion; attempt++)
        {
            string? text = null;
            try
            {
                text = await NavigationWebView.EvaluateJavaScriptAsync(
                    "(function(){var w=window.ProMapTruckBans&&window.ProMapTruckBans.routeWarning&&window.ProMapTruckBans.routeWarning();return w===null||w===undefined?'?':w;})()");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Ban check failed: {ex.Message}");
            }

            // EvaluateJavaScriptAsync returns JS strings escaped (\n as "\\n").
            text = text?.Replace("\\n", "\n").Trim('"');
            if (text is not null && text != "?")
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
            _ = PushStateToWebAsync();
        }

        // GPS or the route arrived after the page opened: if another installed region covers
        // it, reload the map from that region (else the map stays empty there).
        // Checked again only after about a kilometre: the lookup reads the manifest and every
        // map file's header, and ran on the UI thread with every GPS fix.
        if (e.PropertyName is nameof(NavigationViewModel.CurrentLocation) or nameof(NavigationViewModel.RouteStartPoint) &&
            webViewReady &&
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
        }

        // Route overview: the whole route from above; closing it follows the truck again.
        if (e.PropertyName == nameof(NavigationViewModel.IsRouteOverviewVisible) && webViewReady)
        {
            SafeUi.Run(async () =>
            {
                await PushStateToWebAsync(force: true);
                await NavigationWebView.EvaluateJavaScriptAsync(viewModel.IsRouteOverviewVisible
                    ? "window.proMapMobile?.overview?.() ?? false;"
                    : "window.proMapMobile?.recenter?.() ?? false;");
            });
        }
    }

    private async Task PushStateToWebAsync(bool force = false)
    {
        if (!pageActive || !webViewReady)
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
                var result = await NavigationWebView.EvaluateJavaScriptAsync(
                    $"window.proMapMobile?.applyState?.({update.Json}) ?? false;");

                if (string.Equals(result, "true", StringComparison.OrdinalIgnoreCase))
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

    private async Task ApplyEmbeddedMobileLayoutTweaksAsync()
    {
        if (!webViewReady)
        {
            return;
        }

        const string cleanupScript = "(function(){try{var selectors=['.route-planner','.route-input','.route-form','.route-card','.route-panel','.mobile-route-panel','.pm-route-panel','.panel-bottom','.navigation-bottom','.planner-card','.planner-panel'];selectors.forEach(function(sel){document.querySelectorAll(sel).forEach(function(el){if(el){el.style.display='none';el.style.visibility='hidden';el.style.opacity='0';el.style.pointerEvents='none';}});});var mapHosts=['#map','.map-container','.leaflet-container','.navigation-map'];mapHosts.forEach(function(sel){document.querySelectorAll(sel).forEach(function(el){if(el){el.style.bottom='0';el.style.height='100%';}});});return true;}catch(e){return false;}})();";

        try
        {
            await NavigationWebView.EvaluateJavaScriptAsync(cleanupScript);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Mobile embedded layout tweak failed: {ex.Message}");
        }
    }
}
