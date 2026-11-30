using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;

namespace ProMapCargo.Mobile.ViewModels;

// GPS: tracking, current position and speed.
public partial class NavigationViewModel
{
    private static readonly TimeSpan MaxLastKnownAge = TimeSpan.FromMinutes(2);

    public void StopGpsTracking()
    {
        simulationCts?.Cancel();
        simulationCts = null;
        RaiseSimulationChanged();

        if (gpsHeld)
        {
            gpsHeld = false;
            gpsTracker.LocationUpdated -= OnGpsLocationChanged;
            // The trip may still hold the GPS (position for dispatch); it stops when nobody does.
            _ = gpsTracker.ReleaseAsync(GpsHolder);
        }
    }

    /// <summary>
    /// Ensures that a usable current GPS fix is available for mobile navigation actions.
    /// </summary>
    public async Task<bool> EnsureCurrentLocationAsync(bool showWarnings)
    {
        if (CurrentLocation is not null)
        {
            return true;
        }

        var permissionStatus = await Permissions.CheckStatusAsync<Permissions.LocationWhenInUse>().ConfigureAwait(false);
        if (permissionStatus != PermissionStatus.Granted)
        {
            // The permission prompt must be shown from the main thread (after the
            // ConfigureAwait(false) above this runs on a background thread).
            permissionStatus = await MainThread.InvokeOnMainThreadAsync(Permissions.RequestAsync<Permissions.LocationWhenInUse>);
        }

        if (permissionStatus != PermissionStatus.Granted)
        {
            const string deniedMessage = "Pristup lokaciji je odbijen. Uključite dozvolu za lokaciju.";
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                ErrorMessage = deniedMessage;
                OffRouteStatusText = "Pristup lokaciji je odbijen. Praćenje skretanja sa rute je isključeno.";
            });

            if (showWarnings)
            {
                await notifier.ShowWarningAsync(deniedMessage).ConfigureAwait(false);
            }

            return false;
        }

        try
        {
            // A last-known fix can be hours old and from another city: a route planned from
            // there never matches the truck, so rerouting would never start.
            var lastKnown = await Geolocation.Default.GetLastKnownLocationAsync().ConfigureAwait(false);
            if (lastKnown is not null && DateTimeOffset.UtcNow - lastKnown.Timestamp < MaxLastKnownAge)
            {
                await MainThread.InvokeOnMainThreadAsync(() => UpdateCurrentLocation(lastKnown.Latitude, lastKnown.Longitude, lastKnown.Speed, lastKnown.Accuracy, lastKnown.Course));
                return true;
            }

            var location = await Geolocation.Default.GetLocationAsync(
                new GeolocationRequest(GeolocationAccuracy.Best, TimeSpan.FromSeconds(10))).ConfigureAwait(false);

            if (location is not null)
            {
                await MainThread.InvokeOnMainThreadAsync(() => UpdateCurrentLocation(location.Latitude, location.Longitude, location.Speed, location.Accuracy, location.Course));
                return true;
            }
        }
        catch (FeatureNotEnabledException)
        {
            // Bound properties: set on the main thread (this runs on a background thread
            // after ConfigureAwait(false); Android throws for UI changes from there).
            const string locationOffMessage = "Uključite lokaciju na uređaju za navigaciju uživo.";
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                ErrorMessage = locationOffMessage;
                OffRouteStatusText = locationOffMessage;
            });

            if (showWarnings)
            {
                await notifier.ShowWarningAsync(locationOffMessage).ConfigureAwait(false);
            }

            return false;
        }
        catch (Exception)
        {
            // Continuous listening / polling remains the fallback; this method only tries
            // to get a usable fix faster for buttons that act immediately.
        }

        const string noFixMessage = "GPS lokacija trenutno nije dostupna.";
        await MainThread.InvokeOnMainThreadAsync(() => ErrorMessage = noFixMessage);
        if (showWarnings)
        {
            await notifier.ShowInfoAsync(noFixMessage).ConfigureAwait(false);
        }

        return CurrentLocation is not null;
    }

    // The shared GpsTracker: navigation and the running trip use the same listener, and its
    // foreground service keeps guidance going with the screen off.
    private async Task StartGpsTrackingAsync()
    {
        if (gpsHeld)
        {
            return;
        }

        gpsHeld = true;
        gpsTracker.LocationUpdated += OnGpsLocationChanged;
        if (!await gpsTracker.AcquireAsync(GpsHolder).ConfigureAwait(false))
        {
            gpsHeld = false;
            gpsTracker.LocationUpdated -= OnGpsLocationChanged;
            var problem = gpsTracker.Problem ?? "Pristup lokaciji je odbijen. Praćenje skretanja sa rute je isključeno.";
            await MainThread.InvokeOnMainThreadAsync(() => OffRouteStatusText = problem);
            await notifier.ShowWarningAsync(problem).ConfigureAwait(false);
            return;
        }

        if (gpsTracker.LastLocation is { } last && CurrentLocation is null)
        {
            MainThread.BeginInvokeOnMainThread(() => UpdateCurrentLocation(last.Latitude, last.Longitude, last.Speed, last.Accuracy, last.Course));
        }
    }

    private void OnGpsLocationChanged(object? sender, Location location)
    {
        if (IsSimulating)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
            UpdateCurrentLocation(location.Latitude, location.Longitude, location.Speed, location.Accuracy, location.Course));
    }

    /// <summary>
    /// GPS speed when the fix carries one; otherwise derived from the distance and
    /// time since the previous fix (emulators and some devices report no speed).
    /// Implausible jumps (above 160 km/h for a truck) are ignored.
    /// </summary>
    private double ResolveSpeedKph(double latitude, double longitude, double? speedMps)
    {
        var now = DateTimeOffset.UtcNow;
        var previous = speedSamplePoint;
        var previousAt = speedSampleAt;
        speedSamplePoint = new GeoPoint(latitude, longitude);
        speedSampleAt = now;

        // The receiver's own speed, 0 included: standing at a red light is 0, not a speed
        // made up from the position wandering by a few metres.
        if (speedMps is >= 0)
        {
            return speedMps.Value * 3.6;
        }

        if (previous is null)
        {
            return 0;
        }

        var seconds = (now - previousAt).TotalSeconds;
        if (seconds < 0.5)
        {
            return -1; // too close to measure: keep the current speed
        }

        var meters = Location.CalculateDistance(previous.Lat, previous.Lon, latitude, longitude, DistanceUnits.Kilometers) * 1000;
        var kph = meters / seconds * 3.6;
        return kph is > 1 and <= 160 ? kph : 0;
    }

    // A fix less precise than this (urban canyon, tunnel, cold start) moves the arrow but is
    // not used to decide "off route" or "arrived".
    private const double MaxDecisionAccuracyMeters = 40;

    // Heading for the map: the receiver's course while moving, else from positions far enough
    // apart; kept while standing (GPS wander made the map spin at a red light).
    private const double CourseMinimumKph = 5;
    private const double HeadingMinimumMoveMeters = 8;
    private GeoPoint? headingAnchor;
    private double? currentHeading;

    /// <summary>Direction of travel in degrees (0 = north), null until the truck has moved.</summary>
    public double? CurrentHeading => currentHeading;

    private void UpdateHeading(GeoPoint position, double? courseDegrees, double speedKph)
    {
        if (courseDegrees is { } course && double.IsFinite(course) && course >= 0 && speedKph >= CourseMinimumKph)
        {
            currentHeading = course % 360;
            headingAnchor = position;
            return;
        }

        if (headingAnchor is null)
        {
            headingAnchor = position;
            return;
        }

        if (DistanceMeters(headingAnchor, position) >= HeadingMinimumMoveMeters)
        {
            currentHeading = Bearing(headingAnchor, position);
            headingAnchor = position;
        }
    }

    private static double Bearing(GeoPoint a, GeoPoint b)
    {
        var p1 = a.Lat * Math.PI / 180;
        var p2 = b.Lat * Math.PI / 180;
        var dl = (b.Lon - a.Lon) * Math.PI / 180;
        var y = Math.Sin(dl) * Math.Cos(p2);
        var x = Math.Cos(p1) * Math.Sin(p2) - Math.Sin(p1) * Math.Cos(p2) * Math.Cos(dl);
        return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    }

    private void UpdateCurrentLocation(double latitude, double longitude, double? speedMps = null, double? accuracyMeters = null, double? courseDegrees = null)
    {
        // Exponential smoothing: fixes arriving close together (or late) made the
        // derived speed jump, e.g. 54 -> 122 km/h.
        var rawKph = ResolveSpeedKph(latitude, longitude, speedMps);
        // The receiver's own speed (Doppler) is accurate and already filtered: it is shown as
        // it is (smoothing it lagged 2-8 km/h while accelerating). Only the speed derived from
        // position deltas is smoothed.
        var weight = speedMps is > 0 ? 1.0 : 0.3;
        smoothedSpeedKph = rawKph < 0
            ? smoothedSpeedKph
            : rawKph == 0 ? smoothedSpeedKph * 0.5 : smoothedSpeedKph * (1 - weight) + rawKph * weight;
        if (smoothedSpeedKph < 1) smoothedSpeedKph = 0;
        CurrentSpeedText = smoothedSpeedKph.ToString("0", CultureInfo.InvariantCulture);
        // Above the truck's maximum speed (fleet record) the speed bubble turns red.
        IsOverSpeedLimit = smoothedSpeedKph > EffectiveSpeedLimitKmh + 2;
        var latest = new GeoPoint(latitude, longitude);
        UpdateHeading(latest, courseDegrees, smoothedSpeedKph);
        lastFixPrecise = accuracyMeters is null or <= MaxDecisionAccuracyMeters;
        CurrentLocation = latest;
        CurrentLocationText = $"GPS: {latitude:0.00000}, {longitude:0.00000}";

        // Driving off closes the route overview (the camera follows the truck again).
        if (IsRouteOverviewVisible && smoothedSpeedKph >= 15)
        {
            IsRouteOverviewVisible = false;
        }

        DecideTripLegOnFirstFix(latest);
        UpdateTurnByTurnCard();
        UpdateArrival(latest);
        UpdateOffRouteState();
        ContinueTripLegIfLoadingReached(latest);
        // No RouteVisualizationChanged here: the CurrentLocation change already pushes
        // the position to the map; raising it too sent every fix twice (2 ms apart),
        // which halved the measured fix interval and made the truck stall.
    }
}
