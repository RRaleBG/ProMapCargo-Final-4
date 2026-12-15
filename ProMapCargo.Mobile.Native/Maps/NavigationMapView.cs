using System.Text.Json;
using System.Text.Json.Nodes;
using Android.Views;
using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Maps;

/// <summary>
/// The navigation map drawn by MapLibre Native: the counterpart of the WebView class of the
/// same name in ProMapCargo.Mobile/Maps and of the mobile mode of navigation.js, whose numbers
/// (tilt, zoom by speed, easing) it keeps.
/// </summary>
public sealed class NavigationMapView : NativeMapView
{
    private static readonly TimeSpan FollowResume = TimeSpan.FromSeconds(8);

    private static readonly Dictionary<string, double> TurnAngles = new()
    {
        ["left"] = -90, ["turn-left"] = -90, ["right"] = 90, ["turn-right"] = 90,
        ["slight-left"] = -45, ["slight-right"] = 45, ["sharp-left"] = -135, ["sharp-right"] = 135,
        ["u-turn"] = 180, ["uturn"] = 180,
    };

    private readonly Image truck;
    private readonly FrameLoop frames;
    private readonly IDispatcherTimer resumeTimer;
    private RouteTrack route = new([]);
    private IReadOnlyList<Maneuver> maneuvers = [];
    private Maneuver? nextManeuver;
    private Place? destination;
    private Place? current;
    private double speedKph;

    // Where the truck is drawn, gliding from one GPS fix to the next.
    private Spot? shown;
    private Glide? glide;
    private double? bearing;
    private long lastFixAt;
    private double fixInterval = 1000;
    private bool follow = true;

    public NavigationMapView()
    {
        truck = new Image
        {
            Source = "nav_truck_arrow.png",
            WidthRequest = 56,
            HeightRequest = 56,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
            InputTransparent = true,
            IsVisible = false,
            ZIndex = 1,
        };
        Children.Add(truck);

        frames = new FrameLoop(OnFrame);
        resumeTimer = Dispatcher.CreateTimer();
        resumeTimer.Interval = FollowResume;
        resumeTimer.IsRepeating = false;
        resumeTimer.Tick += (_, _) => Follow();
        Unloaded += (_, _) => frames.Stop();
    }

    /// <summary>Loads the map again; the address is the web map's, here the map and its style are on the phone.</summary>
    public void Load(string navigationUrl) => LoadMap();

    public Task PrepareAsync() => Task.CompletedTask;

    /// <summary>Takes the same state as the WebView map (NavigationMapState); false while the map starts.</summary>
    public Task<bool> ApplyStateAsync(NavigationMapState.Update update)
    {
        if (!StyleReady)
        {
            return Task.FromResult(false);
        }

        var state = JsonSerializer.Deserialize<State>(update.Json, JsonSerializerOptions.Web)!;
        speedKph = state.SpeedKph ?? 0;
        destination = state.Destination;

        var newRoute = update.IncludesRoute;
        if (newRoute)
        {
            route = new RouteTrack((state.Route ?? []).Select(p => (p.Latitude, p.Longitude)));
            maneuvers = state.Maneuvers ?? [];
            // The distances belonged to the old route.
            shown = shown is { } spot ? spot with { Distance = null } : null;
            glide = null;
            DrawRoute();
        }

        var next = state.NextManeuverIndex < maneuvers.Count ? maneuvers[state.NextManeuverIndex] : null;
        if (newRoute || next != nextManeuver)
        {
            nextManeuver = next;
            DrawNextManeuver();
        }

        if (state.Current is { } fix)
        {
            var first = current is null;
            current = fix;
            MoveTruck(fix, state.Heading);
            if (first || (newRoute && !route.IsEmpty))
            {
                Follow();
            }
        }
        else if (newRoute)
        {
            ShowRoute();
        }

        return Task.FromResult(true);
    }

    /// <summary>Back to the truck, following it.</summary>
    public Task<bool> RecenterAsync()
    {
        Follow();
        return Task.FromResult(StyleReady && current is not null);
    }

    /// <summary>The whole route from above.</summary>
    public Task<bool> ShowOverviewAsync() => Task.FromResult(ShowRoute());

    public Task<bool> ShowLocationAsync(double latitude, double longitude)
    {
        current = new Place(latitude, longitude);
        MoveTruck(current, null);
        Follow();
        return Task.FromResult(StyleReady);
    }

    /// <summary>Nothing to add: the app itself checks the route against the bans (NavigationViewModel.RouteBanWarning).</summary>
    public Task<string?> RouteBanWarningAsync() => Task.FromResult<string?>("");

    protected override void OnStyleReady()
    {
        DrawRoute();
        DrawNextManeuver();
        if (shown is { } spot)
        {
            // Back on the page: the camera is at the truck at once, without a flight from zoom 0.
            JumpToTruck(spot, FollowZoom(spot), MaxPitch);
            PlaceTruck();
            frames.Start();
            return;
        }

        var start = IPlatformApplication.Current!.Services.GetRequiredService<OfflineWebCache>().PreferredPoint ?? (44.2, 20.9);
        Controller?.JumpTo(start.Lat, start.Lon, NativeZoom(8), 0, 0);
    }

    protected override void OnCameraMoved()
    {
        if (!follow)
        {
            PlaceTruck();
        }
    }

    // A pan or pinch stops following; it resumes by itself a little later, as on the web map.
    protected override void OnTouchMoved()
    {
        follow = false;
        resumeTimer.Stop();
        resumeTimer.Start();
    }

    private void Follow()
    {
        resumeTimer.Stop();
        follow = true;
        frames.Start();
    }

    private bool ShowRoute()
    {
        if (!StyleReady || route.IsEmpty)
        {
            return false;
        }

        follow = false;
        resumeTimer.Stop();
        var height = PixelSize.Height;
        FitBounds(route.Points, height * 0.2, 40 * Density, height * 0.35, NativeZoom(18), 800);
        return true;
    }

    private void DrawRoute()
    {
        SetSource("route-main", route.IsEmpty
            ? MapStyle.EmptyCollection
            : Feature("LineString", new JsonArray(route.Points.Select(p => (JsonNode)new JsonArray(p.Lon, p.Lat)).ToArray()), []));
        SetSource(MapStyle.DestinationSource, destination is null || route.IsEmpty
            ? MapStyle.EmptyCollection
            : Feature("Point", new JsonArray(destination.Longitude, destination.Latitude), []));
    }

    // Only real turns are marked; the arrow lies on the road and points where it goes after the turn.
    private void DrawNextManeuver()
    {
        var type = nextManeuver?.Type?.ToLowerInvariant() ?? "";
        if (nextManeuver is not { Latitude: { } lat, Longitude: { } lon } || (lat == 0 && lon == 0) ||
            type is "" or "continue" or "depart" or "straight")
        {
            SetSource(MapStyle.TurnSource, MapStyle.EmptyCollection);
            return;
        }

        var arrive = type is "arrive" or "destination";
        double direction = 0;
        if (!arrive)
        {
            // A track of its own: looking for the turn must not move the truck's place on the route.
            var at = new RouteTrack(route.Points).Locate(lat, lon);
            var leaving = at is { OffsetMeters: <= 60 } turn ? route.BearingAt(turn.Distance, 15) : null;
            var into = at is { } reached ? route.BearingInto(reached.Distance, 30) : null;
            direction = leaving ?? (into ?? bearing ?? 0) + TurnAngles.GetValueOrDefault(type);
        }

        SetSource(MapStyle.TurnSource, Feature("Point", new JsonArray(lon, lat), new JsonObject
        {
            ["icon"] = arrive ? "promap-arrive" : "promap-turn",
            ["bearing"] = direction,
        }));
    }

    private static string Feature(string type, JsonArray coordinates, JsonObject properties) => new JsonObject
    {
        ["type"] = "Feature",
        ["properties"] = properties,
        ["geometry"] = new JsonObject { ["type"] = type, ["coordinates"] = coordinates },
    }.ToJsonString();

    // Glides from where the truck is drawn to the new fix, along the road, over the time between fixes.
    private void MoveTruck(Place fix, double? gpsHeading)
    {
        var target = route.Locate(fix.Latitude, fix.Longitude) is { OffsetMeters: <= 40 } on
            ? new Spot(on.Lat, on.Lon, on.Distance)
            : new Spot(fix.Latitude, fix.Longitude, null);

        // The same fix can come twice; it must not start the glide again.
        if (glide is { } running && RouteTrack.Meters((running.To.Lat, running.To.Lon), (target.Lat, target.Lon)) < 0.5)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (lastFixAt > 0)
        {
            // Fixes come unevenly; the smoothed interval keeps the glide running until the next one.
            fixInterval = fixInterval * 0.8 + Math.Min(now - lastFixAt, 3000) * 0.2;
        }

        lastFixAt = now;
        var from = shown ?? target;
        if (from.Distance is null && route.Locate(from.Lat, from.Lon) is { OffsetMeters: <= 40 } before)
        {
            from = from with { Distance = before.Distance };
        }

        bearing ??= (target.Distance is { } s ? route.BearingAt(s, 40) : null) ?? gpsHeading ?? 0;
        var jump = RouteTrack.Meters((from.Lat, from.Lon), (target.Lat, target.Lon));
        glide = new Glide(from, target, gpsHeading, now, jump > 300 ? 0 : Math.Clamp(fixInterval * 1.3, 500, 3000));
        frames.Start();
    }

    /// <summary>One frame; false when the truck and the camera have come to rest.</summary>
    private bool OnFrame()
    {
        if (!StyleReady || glide is not { } move || Controller is not { } controller)
        {
            return false;
        }

        var t = move.Duration == 0 ? 1 : Math.Min(1, (Environment.TickCount64 - move.StartedAt) / move.Duration);
        Spot spot;
        if (move.From.Distance is { } a && move.To.Distance is { } b && b >= a && b - a < 400)
        {
            var distance = a + (b - a) * t;
            var (lat, lon) = route.PointAt(distance);
            spot = new Spot(lat, lon, distance);
        }
        else
        {
            spot = new Spot(
                move.From.Lat + (move.To.Lat - move.From.Lat) * t,
                move.From.Lon + (move.To.Lon - move.From.Lon) * t,
                t >= 1 ? move.To.Distance : null);
        }

        var direction = (spot.Distance is { } s ? route.BearingAt(s, 25) : null) ?? move.GpsHeading ?? bearing!.Value;
        var turn = RouteTrack.Turn(bearing!.Value, direction);
        bearing = (bearing.Value + turn * 0.12 + 360) % 360;
        shown = spot;

        var settled = t >= 1 && Math.Abs(turn) < 0.5;
        if (follow)
        {
            var zoom = controller.GetZoom();
            var pitch = controller.GetPitch();
            var zoomLeft = FollowZoom(spot) - zoom;
            var pitchLeft = MaxPitch - pitch;
            JumpToTruck(spot, zoom + zoomLeft * 0.08, pitch + pitchLeft * 0.08);
            // A map that caps the tilt below ours is at rest when the tilt no longer changes.
            settled = settled && Math.Abs(zoomLeft) < 0.02 && (Math.Abs(pitchLeft) < 0.2 || Math.Abs(controller.GetPitch() - pitch) < 0.01);
        }

        PlaceTruck();
        return !settled;
    }

    // The truck at about 65% of the height: enough road ahead to see the next turn.
    private void JumpToTruck(Spot spot, double zoom, double pitch)
        => Controller?.JumpTo(spot.Lat, spot.Lon, zoom, bearing ?? 0, pitch, PixelSize.Height * 0.3, 0, 0, 0);

    // Close in town and before a turn, wider at speed.
    private double FollowZoom(Spot spot)
    {
        var zoom = speedKph < 30 ? 17.6 : speedKph < 70 ? 17.1 : 16.5;
        if (nextManeuver is { Latitude: { } lat, Longitude: { } lon } && RouteTrack.Meters((spot.Lat, spot.Lon), (lat, lon)) < 250)
        {
            zoom = Math.Max(zoom, 17.8);
        }

        return NativeZoom(zoom);
    }

    // The arrow is a view above the map and not a map layer: while following it stands still on
    // the screen, where a layer would tremble by the frame its data is late.
    private void PlaceTruck()
    {
        if (shown is not { } spot || Controller is not { } controller || !StyleReady)
        {
            return;
        }

        var (x, y) = controller.LatLngToScreenPoint(spot.Lat, spot.Lon);
        var (width, height) = PixelSize;
        var visible = x > -100 && y > -100 && x < width + 100 && y < height + 100;
        if (visible && !follow)
        {
            // A place behind the tilted camera is also projected onto the screen.
            var back = controller.ScreenPointToLatLng(x, y);
            visible = RouteTrack.Meters((back.Latitude, back.Longitude), (spot.Lat, spot.Lon)) < 1000;
        }

        truck.IsVisible = visible;
        truck.TranslationX = x / Density - truck.WidthRequest / 2;
        truck.TranslationY = y / Density - truck.HeightRequest / 2;
        truck.Rotation = RouteTrack.Turn(controller.GetBearing(), bearing ?? 0);
    }

    private sealed record Place(double Latitude, double Longitude);

    private sealed record Maneuver(string? Type, double? Latitude, double? Longitude);

    private sealed record State(Place? Destination, Place? Current, double? Heading, double? SpeedKph,
        IReadOnlyList<Place>? Route, IReadOnlyList<Maneuver>? Maneuvers, int NextManeuverIndex);

    private sealed record Glide(Spot From, Spot To, double? GpsHeading, long StartedAt, double Duration);

    private readonly record struct Spot(double Lat, double Lon, double? Distance);

    /// <summary>Calls back before every screen refresh until the callback returns false.</summary>
    private sealed class FrameLoop(Func<bool> frame) : Java.Lang.Object, Choreographer.IFrameCallback
    {
        private bool running;

        public void Start()
        {
            if (!running)
            {
                running = true;
                Choreographer.Instance!.PostFrameCallback(this);
            }
        }

        public void Stop()
        {
            running = false;
            Choreographer.Instance!.RemoveFrameCallback(this);
        }

        public void DoFrame(long frameTimeNanos)
        {
            if (!running)
            {
                return;
            }

            if (frame())
            {
                Choreographer.Instance!.PostFrameCallback(this);
            }
            else
            {
                running = false;
            }
        }
    }
}
