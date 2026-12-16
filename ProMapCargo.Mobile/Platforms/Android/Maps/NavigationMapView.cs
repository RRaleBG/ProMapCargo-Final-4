using Microsoft.Maui.Controls;
using Microsoft.Maui;
using Microsoft.Extensions.DependencyInjection;
using Android.Views;
using System.Text.Json;
using System.Text.Json.Nodes;
using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Maps;

/// <summary>
/// The navigation map drawn by MapLibre Native: the counterpart of the WebView class of the
/// same name in Maps/ (other platforms). Where the truck is between two fixes and how the
/// camera looks at the road is worked out in DriveCamera.cs.
/// </summary>
public sealed class NavigationMapView : NativeMapView
{
    private static readonly TimeSpan FollowResume = TimeSpan.FromSeconds(8);

    private readonly Image truck;
    private readonly FrameLoop frames;
    private readonly IDispatcherTimer resumeTimer;
    // Only this much of the route is drawn again while the truck moves (a long one has tens of
    // thousands of points); the rest when the truck comes to the next part.
    private const double PartMeters = 2000;
    private const double RedrawMeters = 3;

    private RouteTrack route = new([]);
    private IReadOnlyList<RouteAlert> alerts = [];
    private IReadOnlyList<MapPlace> places = [];
    private MapPlace? target;
    private int drawnPart = -1;
    private double drawnDistance = -1;
    private IReadOnlyList<Maneuver> maneuvers = [];
    private Maneuver? nextManeuver;
    // Along the route; null without a turn ahead.
    private double? nextTurnAt;
    private bool turnsClose;
    private Place? destination;
    private Place? current;
    private double speedKph;

    // On the route the truck moves by its speed; beside it, it glides from one fix to the next.
    private readonly TruckMotion motion = new();
    private Spot? shown;
    private Glide? glide;
    private Place? lastFix;
    private double? gpsHeading;
    private FollowCamera.View view = FollowCamera.For(0, null, false);
    // Until then a flight back to the truck is under way and the frames leave the camera alone.
    private long flightEnds;
    private double? bearing;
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

    /// <summary>Fuel, truck parking, borders and warehouses along the drawn route.</summary>
    public void ShowPlaces(IReadOnlyList<MapPlace> along)
    {
        places = along;
        DrawPlaces();
    }

    /// <summary>Marks a place on the map and, when asked, brings it into view; null takes the mark away.</summary>
    public void ShowTarget(MapPlace? place, bool moveCamera = false)
    {
        target = place;
        DrawTarget();
        if (place is null || !moveCamera || !StyleReady)
        {
            return;
        }

        follow = false;
        resumeTimer.Stop();
        // Above the search panel, which covers the lower half.
        FitBounds([(place.Latitude, place.Longitude)], PixelSize.Height * 0.15, 40 * Density, PixelSize.Height * 0.55, NativeZoom(15), 700);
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
            var line = new RouteTrack((state.Route ?? []).Select(p => (p.Latitude, p.Longitude)));
            // The page sends the route again when the driver comes back to it: nothing is lost then.
            var sameLine = line.Points.SequenceEqual(route.Points);
            route = line;
            maneuvers = state.Maneuvers ?? [];
            alerts = [];
            if (!sameLine)
            {
                // The distances and the places belonged to the old route.
                motion.Stop();
                shown = shown is { } spot ? spot with { Distance = null } : null;
                glide = null;
                lastFix = null;
                places = [];
                target = null;
            }

            DrawRoute();
            DrawPlaces();
            DrawTarget();
        }

        if (!alerts.SequenceEqual(state.Alerts ?? []))
        {
            alerts = state.Alerts ?? [];
            DrawRoute();
            DrawPlaces();
        }

        var next = state.NextManeuverIndex < maneuvers.Count ? maneuvers[state.NextManeuverIndex] : null;
        if (newRoute || next != nextManeuver)
        {
            nextManeuver = next;
            FindNextTurn(state.NextManeuverIndex);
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
        DrawPlaces();
        DrawTarget();
        flightEnds = 0;
        if (shown is { } spot)
        {
            // Back on the page: the camera is at the truck at once, without a flight from zoom 0.
            view = WantedView(spot);
            JumpToTruck(spot);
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
        if (!follow && StyleReady && shown is { } spot)
        {
            // Back from a look around: a short flight to the truck, not a cut.
            view = WantedView(spot);
            Controller?.EaseTo(spot.Lat, spot.Lon, NativeZoom(view.Zoom), bearing ?? 0, view.Pitch, TopPadding, 0, 0, 0, FlightMs);
            flightEnds = Environment.TickCount64 + FlightMs;
        }

        follow = true;
        frames.Start();
    }

    private const int FlightMs = 600;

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
        drawnPart = -1;
        DrawProgress(shown?.Distance ?? 0);
        SetSource(MapStyle.DestinationSource, destination is null || route.IsEmpty
            ? MapStyle.EmptyCollection
            : Feature("Point", new JsonArray(destination.Longitude, destination.Latitude), []).ToJsonString());
    }

    // Grey behind the truck, the route's own colour ahead of it, red over the parts with a ban or a limit.
    private void DrawProgress(double distance)
    {
        var part = (int)(distance / PartMeters);
        if (part == drawnPart && Math.Abs(distance - drawnDistance) < RedrawMeters)
        {
            return;
        }

        var start = part * PartMeters;
        var end = start + PartMeters;
        if (part != drawnPart)
        {
            SetSource(MapStyle.PassedSource, Lines((0, start)));
            SetSource(MapStyle.RemainingSource, Lines((end, route.Length)));
            SetSource(MapStyle.AlertSource, AlertsWithin(end, route.Length));
        }

        SetSource(MapStyle.PassedSource + MapStyle.Near, Lines((start, distance)));
        SetSource(MapStyle.RemainingSource + MapStyle.Near, Lines((distance, end)));
        SetSource(MapStyle.AlertSource + MapStyle.Near, AlertsWithin(distance, end));
        (drawnPart, drawnDistance) = (part, distance);
    }

    private string AlertsWithin(double from, double to) => Collection(alerts
        .OrderBy(alert => alert.Hard)
        .Select(alert => (alert.Hard, Line: route.Slice(Math.Max(from, alert.From * route.Length), Math.Min(to, alert.To * route.Length))))
        .Where(part => part.Line.Count > 0)
        .Select(part => Feature("LineString", Coordinates(part.Line), new JsonObject { ["hard"] = part.Hard })));

    private string Lines(params (double From, double To)[] parts) => Collection(parts
        .Select(part => route.Slice(part.From, part.To))
        .Where(line => line.Count > 0)
        .Select(line => Feature("LineString", Coordinates(line), [])));

    // GeoJSON has the longitude first.
    private static JsonArray Coordinates(IReadOnlyList<(double Lat, double Lon)> line)
        => new(line.Select(p => (JsonNode)new JsonArray(p.Lon, p.Lat)).ToArray());

    private void DrawPlaces()
    {
        SetSource(MapStyle.PlaceSource, Collection(places.Select(place => PlaceFeature(place, new JsonObject
        {
            ["rank"] = place.Kind switch { "border" => 0, "truckstop" => 1, "parking" => 2, "fuel" => 3, _ => 4 },
        }))));
        SetSource(MapStyle.SignSource, Collection(alerts.Select(alert =>
        {
            var (lat, lon) = route.PointAt(alert.From * route.Length);
            return PlaceFeature(new MapPlace(alert.Kind, alert.Text, lat, lon, alert.From * route.Length, alert.Sign ?? ""), []);
        })));
    }

    private void DrawTarget() => SetSource(MapStyle.TargetSource,
        Collection(target is null ? [] : [PlaceFeature(target, [])]));

    // The same names as NativeMapView.ReadPlace reads after a tap.
    private static JsonObject PlaceFeature(MapPlace place, JsonObject properties)
    {
        properties["kind"] = place.Kind;
        properties["name"] = place.Name;
        properties["along"] = place.AlongMeters;
        properties["sign"] = place.Sign;
        return Feature("Point", new JsonArray(place.Longitude, place.Latitude), properties);
    }

    private static string Collection(IEnumerable<JsonObject> features)
        => new JsonObject { ["type"] = "FeatureCollection", ["features"] = new JsonArray(features.ToArray<JsonNode>()) }.ToJsonString();

    private void FindNextTurn(int index)
    {
        nextTurnAt = null;
        turnsClose = false;
        if (nextManeuver is { Latitude: { } lat, Longitude: { } lon } && IsTurn(nextManeuver))
        {
            nextTurnAt = route.DistanceOf(lat, lon, (shown?.Distance ?? 0) - 50);
            turnsClose = nextTurnAt is { } here && index + 1 < maneuvers.Count &&
                         maneuvers[index + 1] is { Latitude: { } lat2, Longitude: { } lon2 } after && IsTurn(after) &&
                         route.DistanceOf(lat2, lon2, here) is { } second && second - here < 200;
        }
    }

    private static bool IsTurn(Maneuver maneuver)
        => (maneuver.Type?.ToLowerInvariant() ?? "") is not ("" or "continue" or "depart" or "straight" or "arrive" or "destination");

    // The road through the junction in white with an arrow at its end: the driver sees which of
    // the roads to take, also in a roundabout, where an angle alone says nothing.
    private void DrawNextManeuver()
    {
        if (nextTurnAt is not { } turn)
        {
            SetSource(MapStyle.TurnLineSource, MapStyle.EmptyCollection);
            SetSource(MapStyle.TurnSource, MapStyle.EmptyCollection);
            return;
        }

        var after = nextManeuver!.Type!.Contains("roundabout", StringComparison.OrdinalIgnoreCase) ? 110 : 45;
        var end = Math.Min(route.Length, turn + after);
        var (lat, lon) = route.PointAt(end);
        SetSource(MapStyle.TurnLineSource, Lines((turn - 55, end)));
        SetSource(MapStyle.TurnSource, Collection([Feature("Point", new JsonArray(lon, lat), new JsonObject
        {
            ["icon"] = "promap-turn",
            ["bearing"] = route.BearingInto(end, 12) ?? 0,
        })]));
    }

    private static JsonObject Feature(string type, JsonArray coordinates, JsonObject properties) => new()
    {
        ["type"] = "Feature",
        ["properties"] = properties,
        ["geometry"] = new JsonObject { ["type"] = type, ["coordinates"] = coordinates },
    };

    private void MoveTruck(Place fix, double? heading)
    {
        gpsHeading = heading ?? gpsHeading;
        // The state also comes between two fixes, with the old place: the truck drives on by its speed.
        if (fix == lastFix && speedKph > 0)
        {
            return;
        }

        lastFix = fix;
        if (route.Locate(fix.Latitude, fix.Longitude) is { OffsetMeters: <= 40 } on)
        {
            glide = null;
            motion.Fix(on.Distance, speedKph / 3.6);
            bearing ??= route.BearingAt(on.Distance, 40);
        }
        else
        {
            motion.Stop();
            var to = new Spot(fix.Latitude, fix.Longitude, null);
            var from = shown ?? to;
            var jump = RouteTrack.Meters((from.Lat, from.Lon), (to.Lat, to.Lon));
            glide = new Glide(from, to, Environment.TickCount64, jump > 300 ? 0 : 1100);
        }

        bearing ??= gpsHeading ?? 0;
        frames.Start();
    }

    /// <summary>One frame; false when the truck and the camera have come to rest.</summary>
    private bool OnFrame(double seconds)
    {
        if (!StyleReady || Controller is null)
        {
            return false;
        }

        bool moving;
        Spot spot;
        double direction;
        if (motion.Started)
        {
            moving = motion.Step(seconds, route.Length);
            var (lat, lon) = route.PointAt(motion.Distance);
            spot = new Spot(lat, lon, motion.Distance);
            direction = route.BearingAt(motion.Distance, FollowCamera.BearingAhead(speedKph)) ?? bearing ?? 0;
            DrawProgress(motion.Distance);
        }
        else if (glide is { } move)
        {
            // Beside the route; the line stays as it was.
            var t = move.Duration == 0 ? 1 : Math.Min(1, (Environment.TickCount64 - move.StartedAt) / move.Duration);
            moving = t < 1;
            spot = new Spot(move.From.Lat + (move.To.Lat - move.From.Lat) * t, move.From.Lon + (move.To.Lon - move.From.Lon) * t, null);
            // A standing truck keeps its direction: the receiver's one wanders.
            direction = speedKph > 4 ? gpsHeading ?? bearing ?? 0 : bearing ?? 0;
        }
        else
        {
            return false;
        }

        shown = spot;
        bearing = FollowCamera.EaseBearing(bearing ?? direction, direction, seconds);
        var settled = !moving && Math.Abs(RouteTrack.Turn(bearing.Value, direction)) < 0.3;
        if (follow && Environment.TickCount64 >= flightEnds)
        {
            var wanted = WantedView(spot);
            view = FollowCamera.Ease(view, wanted, seconds);
            JumpToTruck(spot);
            settled = settled && Math.Abs(wanted.Zoom - view.Zoom) < 0.01 && Math.Abs(wanted.Pitch - view.Pitch) < 0.1;
        }
        else if (follow)
        {
            settled = false;
        }

        PlaceTruck();
        return !settled;
    }

    private FollowCamera.View WantedView(Spot spot)
        => FollowCamera.For(speedKph, nextTurnAt - spot.Distance is { } meters and > -20 ? meters : null, turnsClose);

    // Padding above moves the point the camera looks at down the screen: the truck stands low
    // and most of the map is the road in front of it.
    private double TopPadding => PixelSize.Height * (2 * view.Anchor - 1);

    private void JumpToTruck(Spot spot)
        => Controller?.JumpTo(spot.Lat, spot.Lon, NativeZoom(view.Zoom), bearing ?? 0, view.Pitch, TopPadding, 0, 0, 0);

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
        IReadOnlyList<Place>? Route, IReadOnlyList<Maneuver>? Maneuvers, int NextManeuverIndex,
        IReadOnlyList<RouteAlert>? Alerts);

    private sealed record Glide(Spot From, Spot To, long StartedAt, double Duration);

    private readonly record struct Spot(double Lat, double Lon, double? Distance);

    /// <summary>
    /// Calls once for every picture of the screen while something moves. A timer runs beside the
    /// screen's own rhythm and shows one picture twice and leaves out the next: that is the jerk.
    /// </summary>
    private sealed class FrameLoop(Func<double, bool> onFrame) : Java.Lang.Object, Choreographer.IFrameCallback
    {
        // A 120 Hz screen gets every second picture: the map cannot be drawn twice as often on a warm phone.
        private const double ShortestFrame = 0.014;
        private long last;
        private bool running;

        public void Start()
        {
            if (!running)
            {
                (running, last) = (true, 0);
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

            var seconds = last == 0 ? 0.016 : (frameTimeNanos - last) / 1e9;
            if (seconds >= ShortestFrame)
            {
                last = frameTimeNanos;
                // After a pause (another app in front) one long step is enough.
                if (!onFrame(Math.Min(seconds, 0.25)))
                {
                    running = false;
                    return;
                }
            }

            Choreographer.Instance!.PostFrameCallback(this);
        }
    }
}
