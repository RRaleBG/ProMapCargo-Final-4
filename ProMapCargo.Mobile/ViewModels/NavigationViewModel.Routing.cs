using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;

namespace ProMapCargo.Mobile.ViewModels;

// Route: server or offline package, rerouting off the route, trip legs, saved route.
public partial class NavigationViewModel
{
    // The trip was opened before the first GPS fix: now that the truck's position is known,
    // guide it to the loading place first when it is not there (as if it had been known).
    private void DecideTripLegOnFirstFix(GeoPoint truck)
    {
        if (firstFixTripLeg is not { } leg)
        {
            return;
        }

        firstFixTripLeg = null;
        if (DistanceMeters(truck, leg.Loading) <= ApproachMinimumMeters)
        {
            return;
        }

        pendingTripLeg = leg;
        suppressSearch = true;
        StartQuery = MyLocationLabel;
        StartLatitude = truck.Lat.ToString("0.000000", CultureInfo.InvariantCulture);
        StartLongitude = truck.Lon.ToString("0.000000", CultureInfo.InvariantCulture);
        DestinationQuery = leg.LoadingLabel;
        destinationLabel = leg.LoadingLabel;
        DestinationLatitude = leg.Loading.Lat.ToString("0.000000", CultureInfo.InvariantCulture);
        DestinationLongitude = leg.Loading.Lon.ToString("0.000000", CultureInfo.InvariantCulture);
        suppressSearch = false;
        StatusText = "Ruta do utovara";
        SafeUi.Run(() => CalculateRouteAsync(truck));
    }

    /// <summary>
    /// Arrival: within <see cref="ArrivalMeters"/> of the end of the route, along it or in a
    /// straight line, on a precise fix. Guidance stops (no more rerouting back to the place the
    /// truck is at); the route stays on the map until the driver closes it.
    /// A trip's approach leg ends at the loading place, which <see cref="ContinueTripLegIfLoadingReached"/> handles.
    /// </summary>
    private void UpdateArrival(GeoPoint truck)
    {
        if (HasArrived || !HasRoute || pendingTripLeg is not null || !lastFixPrecise || RoutePolylinePoints.Count < 2)
        {
            return;
        }

        var end = RoutePolylinePoints[^1];
        var leftAlong = RouteProgressMeters(truck) is { } travelled
            ? routeCumulativeMeters[^1] - travelled
            : double.MaxValue;
        if (leftAlong > ArrivalMeters && DistanceMeters(truck, end) > ArrivalMeters)
        {
            return;
        }

        HasArrived = true;
        IsOffRoute = false;
        NextManeuverDistanceShort = "0 m";
        NextManeuverKind = "arrive";
        NextManeuverRoad = ArrivalTitle;
        RemainingDistanceText = "0 m";
        RemainingTimeText = "0 min";
        StatusText = "Stigli ste na odredište";
        savedRouteStore.Clear();
        RouteVisualizationChanged?.Invoke(this, EventArgs.Empty);
    }

    // At the loading place: the approach is done, the trip route loading → unloading takes over.
    private void ContinueTripLegIfLoadingReached(GeoPoint truck)
    {
        if (pendingTripLeg is not { } leg || IsBusy || DistanceMeters(truck, leg.Loading) > LoadingReachedMeters)
        {
            return;
        }

        pendingTripLeg = null;
        suppressSearch = true;
        StartQuery = leg.LoadingLabel;
        StartLatitude = leg.Loading.Lat.ToString("0.000000", CultureInfo.InvariantCulture);
        StartLongitude = leg.Loading.Lon.ToString("0.000000", CultureInfo.InvariantCulture);
        DestinationQuery = leg.DestinationLabel;
        destinationLabel = leg.DestinationLabel;
        DestinationLatitude = leg.Destination.Lat.ToString("0.000000", CultureInfo.InvariantCulture);
        DestinationLongitude = leg.Destination.Lon.ToString("0.000000", CultureInfo.InvariantCulture);
        suppressSearch = false;
        StatusText = "Stigli ste na utovar · ruta do istovara";
        SafeUi.Run(() => CalculateRouteAsync());
    }

    /// <summary>
    /// Route from the server (it also knows turn restrictions and live closures); when
    /// the server cannot be reached, or offline mode is chosen, from the offline package
    /// on the phone. Throws like the API call when neither works.
    /// </summary>
    private async Task<RouteResponse?> GetRouteWithFallbackAsync(RouteRequest request)
    {
        var mode = SelectedRoutingMode?.Trim();
        var offlineOnly = string.Equals(mode, "offline", StringComparison.OrdinalIgnoreCase);
        var onlineOnly = string.Equals(mode, "online", StringComparison.OrdinalIgnoreCase);

        // Auto: the route is calculated on the phone whenever an installed region covers it
        // (like a truck navigator: no network needed, no waiting for a weak signal); the
        // server only when no region does.
        if (!onlineOnly && !offlineOnly &&
            await offlineEngine.EnsureLoadedAsync(request.Start).ConfigureAwait(false) &&
            await offlineEngine.RouteAsync(request.Start, request.Destination, CancellationToken.None, truckProfiles.Get().Dimensions, StartHeadingFor(request.Start)).ConfigureAwait(false) is { } onPhone)
        {
            await MainThread.InvokeOnMainThreadAsync(() => ActiveRoutingModeText = "Režim rutiranja: telefon (offline)");
            return onPhone;
        }

        // With a package installed, do not wait for a server that does not answer.
        if (!offlineOnly &&
            await offlineEngine.EnsureLoadedAsync(request.Start).ConfigureAwait(false) &&
            !await apiClient.IsServerReachableAsync(TimeSpan.FromSeconds(4)).ConfigureAwait(false))
        {
            offlineOnly = true;
        }

        if (!offlineOnly)
        {
            try
            {
                var online = await apiClient.GetRouteAsync(request, CancellationToken.None).ConfigureAwait(false);

                // The server only covers its own region (Serbia and the Western Balkans): a route that does not
                // reach the requested points (Belgrade-Budapest ending at the border) is not
                // a route. Use an installed offline region that covers both ends instead.
                if (!ReachesEnds(online, request))
                {
                    if (await offlineEngine.RouteAsync(request.Start, request.Destination, CancellationToken.None, truckProfiles.Get().Dimensions, StartHeadingFor(request.Start)).ConfigureAwait(false) is { } covering)
                    {
                        await MainThread.InvokeOnMainThreadAsync(() => ActiveRoutingModeText = "Režim rutiranja: telefon (offline region)");
                        return covering;
                    }

                    throw new InvalidOperationException(
                        "Ruta izlazi iz oblasti koju server pokriva. Preuzmite region koji obuhvata celu rutu " +
                        "(Offline mape → Regioni, npr. Zapadni Balkan).");
                }

                return online;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.UnprocessableEntity)
            {
                // The server answered: the route leaves its region (Serbia and the Western Balkans),
                // e.g. Beograd - Budimpešta. That is not "no connection": only an installed region
                // covering both ends can route it, so say which one to download.
                if (await offlineEngine.RouteAsync(request.Start, request.Destination, CancellationToken.None, truckProfiles.Get().Dimensions, StartHeadingFor(request.Start)).ConfigureAwait(false) is { } covering)
                {
                    await MainThread.InvokeOnMainThreadAsync(() => ActiveRoutingModeText = "Režim rutiranja: telefon (offline region)");
                    return covering;
                }

                var problem = offlineEngine.LoadProblem
                    ?? await offlineEngine.DescribeMissingRegionAsync(request.Start, request.Destination).ConfigureAwait(false);
                throw new InvalidOperationException("Server računa rute samo za Srbiju i Zapadni Balkan. " + problem);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                if (!await offlineEngine.EnsureLoadedAsync(request.Start).ConfigureAwait(false))
                {
                    throw;
                }
            }
        }

        var offline = await offlineEngine.RouteAsync(request.Start, request.Destination, CancellationToken.None, truckProfiles.Get().Dimensions, StartHeadingFor(request.Start)).ConfigureAwait(false);
        if (offline is null)
        {
            throw new InvalidOperationException(offlineEngine.LoadProblem
                ?? (await offlineEngine.EnsureLoadedAsync(request.Start).ConfigureAwait(false)
                    ? "Offline ruta nije pronađena (tačka je predaleko od puta za kamione ili su delovi rute povezani samo trajektom koji nije u paketu)."
                    : "Offline paket za rutiranje nije instaliran (Offline mape → Regioni)."));
        }

        await MainThread.InvokeOnMainThreadAsync(() => ActiveRoutingModeText = "Režim rutiranja: telefon (offline)");
        return offline;
    }

    /// <summary>True when the route starts and ends within 2 km of the requested points.</summary>
    private static bool ReachesEnds(RouteResponse? response, RouteRequest request)
    {
        var route = response?.Routes.Count > 0
            ? response.Routes[Math.Clamp(response.SelectedRouteIndex, 0, response.Routes.Count - 1)]
            : null;
        var points = ExtractGeometryPoints(route?.Geometry);
        if (points.Count < 2)
        {
            return true; // nothing to judge by; keep the server's answer
        }

        static double Gap(GeoPoint a, GeoPoint b)
        {
            var lat = (a.Lat + b.Lat) / 2 * Math.PI / 180;
            var dx = (b.Lon - a.Lon) * 111_320 * Math.Cos(lat);
            var dy = (b.Lat - a.Lat) * 110_540;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        return Gap(points[0], request.Start) <= 2000 && Gap(points[^1], request.Destination) <= 2000;
    }

    private async Task CalculateRouteAsync(GeoPoint? overrideStart = null, bool autoReroute = false)
    {
        // Every request gets a number; only the newest may apply and save its route. An
        // auto-reroute to the old destination that finishes after a new trip's route
        // (offline routing is slower) must not put the driver back on the old route.
        var version = Interlocked.Increment(ref routeRequestVersion);
        bool IsCurrent() => Volatile.Read(ref routeRequestVersion) == version;

        await MainThread.InvokeOnMainThreadAsync(() => ErrorMessage = null);

        if (overrideStart is null && !await ResolveMissingPointsAsync())
        {
            return;
        }

        double startLat, startLon;
        if (overrideStart is { } start)
        {
            // Reroute from the truck: the start fields do not matter (edited text cleared them).
            (startLat, startLon) = (start.Lat, start.Lon);
        }
        else if (!TryParseCoordinate(StartLatitude, out startLat) || !TryParseCoordinate(StartLongitude, out startLon))
        {
            await ShowRouteProblemAsync("Polazna tačka nije ispravna.").ConfigureAwait(false);
            return;
        }

        if (!TryParseCoordinate(DestinationLatitude, out var destinationLat) || !TryParseCoordinate(DestinationLongitude, out var destinationLon))
        {
            await ShowRouteProblemAsync("Odredište nije ispravno.").ConfigureAwait(false);
            return;
        }

        if (!IsValidLatitude(startLat) || !IsValidLatitude(destinationLat) || !IsValidLongitude(startLon) || !IsValidLongitude(destinationLon))
        {
            await ShowRouteProblemAsync("Koordinate su van dozvoljenog opsega.").ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrWhiteSpace(Profile))
        {
            await ShowRouteProblemAsync("Profil vozila je obavezan.").ConfigureAwait(false);
            return;
        }

        var requestStart = overrideStart ?? new GeoPoint(startLat, startLon);
        var effectiveMode = ResolveEffectiveRoutingMode();

        if (string.Equals(effectiveMode, "offline", StringComparison.OrdinalIgnoreCase) && !OfflineRoutingAvailable)
        {
            await ShowRouteProblemAsync("Izabran je offline režim, ali nijedan paket za rutiranje nije instaliran.").ConfigureAwait(false);
            return;
        }

        // Busy until the last running calculation ends (an older one must not clear it).
        Interlocked.Increment(ref routeCalculationsRunning);
        try
        {
            await SetBusyAsync(true);
            await MainThread.InvokeOnMainThreadAsync(() =>
                StatusText = autoReroute
                    ? $"Automatsko preračunavanje rute ({effectiveMode})…"
                    : $"Izračunavanje rute ({effectiveMode})…");

            var response = await GetRouteWithFallbackAsync(
                new RouteRequest(
                    requestStart,
                    new GeoPoint(destinationLat, destinationLon),
                    Profile.Trim(),
                    AvoidRestricted,
                    // The trip's vehicle (or the default truck): server and phone route for it.
                    truckProfiles.Get().Request)).ConfigureAwait(false);

            if (!IsCurrent())
            {
                return; // a newer request (new trip, newer reroute) replaced this one
            }

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                ApplyRoute(response, requestStart.Lat, requestStart.Lon, destinationLat, destinationLon);
                // A route that starts at the truck (reroute, or "Moja lokacija" whose start snaps
                // to the nearest road, often more than 50 m from a parking lot) is watched for
                // deviations right away. Before, only an exact match switched rerouting on, so a
                // route started in a yard was never recalculated after a wrong turn.
                if (overrideStart is not null ||
                    (CurrentLocation is { } truck && DistanceMeters(truck, requestStart) <= ApproachMinimumMeters))
                {
                    hasBeenOnRoute = true;
                }
                // Once the route is ready the planner gets out of the way; a route the driver
                // asked for is shown whole first (not a reroute or the next leg of a trip).
                IsRouteInputVisible = false;
                IsRouteOverviewVisible = !autoReroute && overrideStart is null && HasRoute;
            });

            if (response?.Routes.Count > 0)
            {
                savedRouteStore.Save(new SavedRoute(
                    response,
                    requestStart.Lat,
                    requestStart.Lon,
                    destinationLat,
                    destinationLon,
                    destinationLabel ?? (string.IsNullOrWhiteSpace(DestinationQuery) ? "Odredište" : DestinationQuery),
                    DateTime.UtcNow));
            }

            if (!autoReroute)
            {
                RecentDestinations.Add(destinationLabel ?? DestinationQuery, destinationLat, destinationLon);
            }
            await notifier.ShowSuccessAsync(autoReroute ? "Ruta je preračunata od trenutne lokacije." : "Ruta je izračunata.").ConfigureAwait(false);
        }
        catch (Exception) when (!IsCurrent())
        {
            // A newer request is running: its outcome is what the driver sees.
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            // No signal / server unreachable. The current (saved) route keeps guiding;
            // a new route needs the server until on-device routing exists.
            const string offlineMessage = "Nema veze sa serverom. Nova ruta može da se izračuna kad se veza vrati.";
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                StatusText = autoReroute
                    ? "Van rute — preračunavanje čim se veza vrati."
                    : "Zahtev za rutu nije uspeo.";
                if (!autoReroute)
                {
                    ErrorMessage = HasRoute ? offlineMessage : $"{offlineMessage} ({ex.Message})";
                }
            });

            if (!autoReroute)
            {
                await notifier.ShowErrorAsync(offlineMessage).ConfigureAwait(false);
            }
        }
        catch (InvalidOperationException ex)
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                ErrorMessage = ex.Message;
                StatusText = "Ruta nije izračunata.";
            });

            await notifier.ShowErrorAsync(ex.Message).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Anything else (a proxy answering HTML, a broken package, out of memory while
            // loading a graph) ended the app: the commands run as async void.
            ErrorReporter.Current?.Report(ex, "Ruta");
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                ErrorMessage = "Ruta nije izračunata zbog neočekivane greške.";
                StatusText = "Ruta nije izračunata.";
            });

            await notifier.ShowErrorAsync("Ruta nije izračunata zbog neočekivane greške. Pokušajte ponovo.").ConfigureAwait(false);
        }
        finally
        {
            if (Interlocked.Decrement(ref routeCalculationsRunning) == 0)
            {
                await SetBusyAsync(false);
            }
        }
    }

    private async Task ShowRouteProblemAsync(string message)
    {
        await MainThread.InvokeOnMainThreadAsync(() => ErrorMessage = message);
        await notifier.ShowWarningAsync(message).ConfigureAwait(false);
    }

    private void RestoreSavedRoute(SavedRoute saved)
    {
        suppressSearch = true;
        DestinationQuery = saved.DestinationTitle;
        destinationLabel = saved.DestinationTitle;
        DestinationLatitude = saved.DestinationLat.ToString("0.000000", CultureInfo.InvariantCulture);
        DestinationLongitude = saved.DestinationLon.ToString("0.000000", CultureInfo.InvariantCulture);
        StartLatitude = saved.StartLat.ToString("0.000000", CultureInfo.InvariantCulture);
        StartLongitude = saved.StartLon.ToString("0.000000", CultureInfo.InvariantCulture);
        suppressSearch = false;

        ApplyRoute(saved.Response, saved.StartLat, saved.StartLon, saved.DestinationLat, saved.DestinationLon);
        StatusText = $"Sačuvana ruta ({saved.SavedAtUtc.ToLocalTime():dd.MM. HH:mm}) — radi i bez signala.";
    }

    private async Task RerouteFromCurrentLocationAsync()
    {
        if (CurrentLocation is null)
        {
            ErrorMessage = "Trenutna GPS lokacija nije dostupna za preračunavanje.";
            await notifier.ShowInfoAsync(ErrorMessage).ConfigureAwait(false);
            return;
        }

        await RefreshRoutingModeAsync();
        await CalculateRouteAsync(CurrentLocation);
    }

    /// <summary>
    /// Distance from the truck to the part of the route it is on and the next ~2 km: a route
    /// that comes back near itself (out and back, the other carriageway) no longer hides a
    /// wrong turn. Before the truck has been on the route, the whole line counts.
    /// </summary>
    private double DistanceToRouteAheadMeters(GeoPoint position)
    {
        var points = RoutePolylinePoints;
        if (!hasBeenOnRoute || points.Count < 2)
        {
            return CalculateDistanceToPolylineMeters(position, points);
        }

        EnsureCumulativeMeters(points);
        var from = Math.Clamp(lastProgressSegment - 2, 0, points.Count - 2);
        var until = routeCumulativeMeters[from] + RouteAheadWindowMeters;
        var minimum = double.MaxValue;
        for (var i = from; i < points.Count - 1 && routeCumulativeMeters[i] <= until; i++)
        {
            minimum = Math.Min(minimum, DistancePointToSegmentMeters(position, points[i], points[i + 1]));
        }

        return minimum;
    }

    private void ApplyRoute(RouteResponse? route, double startLat, double startLon, double destinationLat, double destinationLon)
    {
        HasArrived = false;
        hasBeenOnRoute = false;
        offRouteFixCount = 0;
        // New geometry: rebuild the cumulative distances (they were cached by point count
        // only, so a new route with the same number of points reused the old distances).
        routeCumulativeForCount = -1;
        lastProgressSegment = 0;
        var selectedRoute = route?.Routes.Count > 0
            ? route.Routes[Math.Clamp(route.SelectedRouteIndex, 0, route.Routes.Count - 1)]
            : null;

        var diagnostics = route?.Diagnostics;
        var debug = selectedRoute?.Analysis?.Debug;
        var violations = selectedRoute?.Analysis?.Violations?.Count > 0
            ? selectedRoute.Analysis.Violations
            : route?.Violations ?? [];
        var highlights = debug?.Highlights?.Count > 0
            ? debug.Highlights
            : diagnostics?.Highlights ?? [];

        RouteCode = route?.Code ?? "NoResponse";

        var distanceMeters = selectedRoute?.Distance ?? route?.Summary?.DistanceMeters ?? 0;
        var durationSeconds = selectedRoute?.Duration ?? route?.Summary?.DurationSeconds ?? 0;
        routeTotalDistanceMeters = distanceMeters;
        routeTotalDurationSeconds = durationSeconds;
        RemainingDistanceText = distanceMeters > 0 ? FormatDistance(distanceMeters) : "—";
        RemainingTimeText = durationSeconds > 0 ? FormatDuration(durationSeconds) : "—";
        ArrivalTimeText = durationSeconds > 0
            ? DateTime.Now.AddSeconds(durationSeconds).ToString("HH:mm", CultureInfo.InvariantCulture)
            : "—";

        RouteSummary = selectedRoute is null
            ? "Servis za rute nije vratio izabranu rutu."
            : $"{distanceMeters / 1000:0.#} km · {durationSeconds / 60:0} min";

        RouteEngine = diagnostics is null
            ? "Ruter: —"
            : diagnostics.UsedFallback
                ? $"Ruter: {diagnostics.Engine} · REZERVNI"
                : $"Ruter: {diagnostics.Engine}";

        RouteSafety = route is null
            ? "Provera za kamion u toku"
            : route.IsTruckSafe
                ? "Bezbedna za kamion"
                : violations.Count > 0
                    ? $"Upozorenja o ograničenjima: {violations.Count}"
                    : "Rutu treba proveriti";

        RouteEstimatedArrival = route?.Summary?.EstimatedArrival?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? "—";

        var diagnosticsParts = new List<string>();
        if (diagnostics is not null && diagnostics.ExpandedStates > 0)
        {
            diagnosticsParts.Add($"{diagnostics.ExpandedStates} stanja pretrage");
        }

        var traversalCount = debug?.TraversalCount > 0 ? debug.TraversalCount : diagnostics?.TraversalCount ?? 0;
        if (traversalCount > 0)
        {
            diagnosticsParts.Add($"{traversalCount} deonica");
        }

        if (diagnostics?.GraphVersion is not null)
        {
            diagnosticsParts.Add($"graf {diagnostics.GraphVersion}");
        }

        if (diagnostics?.UsedFallback == true)
        {
            diagnosticsParts.Add("rezervni ruter");
        }

        RouteDiagnosticsSummary = diagnosticsParts.Count > 0
            ? string.Join(" · ", diagnosticsParts)
            : debug?.Summary ?? "Nema dijagnostike.";

        RouteStartSnap = debug?.StartSnap ?? diagnostics?.StartSnap ?? "—";
        RouteEndSnap = debug?.EndSnap ?? diagnostics?.EndSnap ?? "—";
        RouteFailureReason = diagnostics?.FailureReason ?? "—";

        ReplaceItems(RouteHighlights, highlights);
        ReplaceItems(RouteManeuvers, route?.Maneuvers ?? []);
        ReplaceItems(RouteViolations, violations);
        RaisePropertyChanged(nameof(NextManeuverStepText));

        var routePoints = BuildRoutePoints(
            startLat,
            startLon,
            destinationLat,
            destinationLon,
            selectedRoute?.Geometry,
            route?.Maneuvers ?? []);
        ReplaceItems(RoutePolylinePoints, routePoints);
        (RouteBanWarning, routeBanStretches) = BansOnRoute(routePoints, durationSeconds);
        ComputeManeuverPositions();
        PrepareRoadAhead(route);

        RouteStartPoint = routePoints.Count > 0 ? routePoints[0] : new GeoPoint(startLat, startLon);
        RouteDestinationPoint = routePoints.Count > 0 ? routePoints[^1] : new GeoPoint(destinationLat, destinationLon);

        UpdateTurnByTurnCard();
        UpdateOffRouteState();

        HasRoute = selectedRoute is not null;
        RouteVisualizationChanged?.Invoke(this, EventArgs.Empty);
        StatusText = $"Ruta ažurirana u {DateTime.Now:HH:mm}";
    }

    // The direction of travel counts only when the route starts where the truck is (not from a
    // place typed as the start): there it keeps the router from sending the truck back first.
    private double? StartHeadingFor(GeoPoint start)
        => CurrentHeading is { } heading && CurrentLocation is { } here && DistanceMeters(here, start) < 150 ? heading : null;

    // Truck bans the truck would drive into on this route, leaving now (saved ban calendar, works offline):
    // the text for the driver and the parts of the route the map draws red.
    private static (string Warning, IReadOnlyList<Maps.RouteAlert> Stretches) BansOnRoute(IReadOnlyList<GeoPoint> points, double durationSeconds)
    {
        var windows = TruckBanSummary.Windows(TruckBanSummary.LoadSaved());
        if (windows.Count == 0 || points.Count < 2 || durationSeconds <= 0)
        {
            return (string.Empty, []);
        }

        var legs = ProMapCargo.OfflineRouting.RouteBans.Legs(points.Select(p => (p.Lat, p.Lon)).ToList(), durationSeconds);
        var departure = DateTimeOffset.UtcNow;
        var bans = ProMapCargo.OfflineRouting.RouteBans.Find(legs, departure, windows);
        if (bans.Count == 0)
        {
            return (string.Empty, []);
        }

        var warning = "Zabrana vožnje na ruti: " + string.Join("; ", bans.Take(3).Select(b =>
            $"{b.Ban.CountryName} {b.Ban.Label}, ulazite oko {b.EnterAt.ToLocalTime():HH:mm}"))
            + (bans.Count > 3 ? $" (+{bans.Count - 3})" : string.Empty);
        // A ban for a part of the roads only may not concern this road: amber on the map, not red.
        var stretches = bans.SelectMany(ban => ProMapCargo.OfflineRouting.RouteBans.Stretches([ban], departure, durationSeconds)
            .Select(part => new Maps.RouteAlert(part.From, part.To,
                Hard: !ban.Ban.Label.Contains("deo puteva", StringComparison.Ordinal), "ban", $"{ban.Ban.CountryName} {ban.Ban.Label}")))
            .ToList();
        return (warning, stretches);
    }

    private async Task RefreshRoutingModeAsync()
    {
        try
        {
            var hasBundle = await offlineRoutingBundleService.HasAnyBundleAsync(CancellationToken.None).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                OfflineRoutingAvailable = hasBundle;
                var effectiveMode = ResolveEffectiveRoutingMode();
                ActiveRoutingModeText = hasBundle
                    ? $"Režim rutiranja: {effectiveMode} (offline paket spreman)"
                    : $"Režim rutiranja: {effectiveMode} (offline paket nije instaliran)";
            });
        }
        catch
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                OfflineRoutingAvailable = false;
                ActiveRoutingModeText = "Režim rutiranja: online (status offline paketa nije dostupan)";
            });
        }
    }

    private string ResolveEffectiveRoutingMode()
    {
        var mode = SelectedRoutingMode?.Trim();

        if (string.Equals(mode, "offline", StringComparison.OrdinalIgnoreCase))
        {
            return "offline";
        }

        if (string.Equals(mode, "online", StringComparison.OrdinalIgnoreCase))
        {
            return "online";
        }

        // Auto: the phone first (installed regions), the server when no region covers the route.
        return OfflineRoutingAvailable ? "telefon, server kao rezerva" : "server";
    }

    private void UpdateOffRouteState()
    {
        if (CurrentLocation is null || RoutePolylinePoints.Count < 2 || HasArrived)
        {
            // At the destination nothing is "off route": driving on (into the yard, back out)
            // must not send the driver back to where he already is.
            OffRouteDistanceMeters = 0;
            IsOffRoute = false;
            offRouteFixCount = 0;
            OffRouteStatusText = HasArrived ? "Stigli ste na odredište" : "Praćenje skretanja sa rute je aktivno";
            return;
        }

        var distanceMeters = DistanceToRouteAheadMeters(CurrentLocation);
        OffRouteDistanceMeters = distanceMeters;

        // An imprecise fix (tunnel, city canyon) neither counts towards nor resets "off route".
        if (!lastFixPrecise)
        {
            return;
        }

        // A single bad fix (multipath between buildings) must not reroute; a few in a row do.
        offRouteFixCount = distanceMeters > OffRouteThresholdMeters ? offRouteFixCount + 1 : 0;
        IsOffRoute = offRouteFixCount >= OffRouteFixesRequired;
        OffRouteStatusText = IsOffRoute
            ? $"VAN RUTE · {distanceMeters:0} m"
            : $"NA RUTI · odstupanje {distanceMeters:0} m";

        if (distanceMeters <= OffRouteThresholdMeters)
        {
            hasBeenOnRoute = true;
        }
        else if (!hasBeenOnRoute)
        {
            OffRouteStatusText = $"Vozilo nije na planiranoj ruti ({distanceMeters / 1000:0.#} km od nje)";
            return;
        }

        if (!IsOffRoute || !AutoRerouteEnabled || IsBusy || CurrentLocation is null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (now - lastAutoRerouteAt < AutoRerouteCooldown)
        {
            return;
        }

        lastAutoRerouteAt = now;
        _ = CalculateRouteAsync(CurrentLocation, autoReroute: true);
    }
}
