using System.Text.Json.Nodes;
using ProMapCargo.Mobile.Maps;

namespace ProMapCargo.Tests;

/// <summary>The phone's native map: cutting the route at the truck and the style made from the web map's.</summary>
public class NativeMapTests
{
    // Along a meridian, 0.01° (about 1112 m) between points.
    private static readonly RouteTrack Track = new([(45.00, 20), (45.01, 20), (45.02, 20), (45.03, 20)]);

    [Fact]
    public void The_driven_and_the_remaining_part_meet_at_the_truck()
    {
        var truck = Track.Length / 2;
        var passed = Track.Slice(0, truck);
        var remaining = Track.Slice(truck, Track.Length);

        Assert.Equal((45.00, 20), passed[0]);
        Assert.Equal(passed[^1], remaining[0]);
        Assert.Equal(45.015, remaining[0].Lat, 6);
        Assert.Equal((45.03, 20), remaining[^1]);
        Assert.Equal(3, passed.Count);
        Assert.Equal(3, remaining.Count);
    }

    [Fact]
    public void A_cut_at_a_point_of_the_route_does_not_repeat_it()
    {
        var line = Track.Slice(Track.Length / 3, Track.Length);

        Assert.Equal(line.Count, line.Distinct().Count());
    }

    [Fact]
    public void Nothing_is_left_outside_the_route_or_of_an_empty_one()
    {
        Assert.Empty(Track.Slice(0, 0));
        Assert.Empty(Track.Slice(Track.Length + 1, Track.Length + 500));
        Assert.Empty(Track.Slice(900, 100));
        Assert.Empty(new RouteTrack([]).Slice(0, 100));
    }

    [Theory]
    [InlineData("promap-dark3.json")]
    [InlineData("promap-day.json")]
    public void The_route_is_drawn_grey_then_remaining_then_red_and_bans_under_it(string file)
    {
        var style = Build(file);
        var layers = style["layers"]!.AsArray();
        var ids = layers.Select(l => l!["id"]!.GetValue<string>()).ToList();

        string[] order =
        [
            "promap-truck-bans-fill", "promap-truck-bans-line", "route-passed", "route-passed-near", "route-main-casing",
            "route-main-casing-near", "route-main", "route-main-near", "route-restriction-glow", "route-restriction-casing", "route-restriction",
            "route-restriction-near", "route-turn-casing", "route-turn", "road-name-label", "poi-fuel", "route-turn-head", "route-poi", "route-signs",
        ];
        var places = order.Select(id => ids.IndexOf(id)).ToList();
        Assert.DoesNotContain(-1, places);
        Assert.Equal(places.Order(), places);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        // Buildings under the route and every name.
        Assert.True(ids.IndexOf("buildings-3d") < ids.IndexOf("promap-truck-bans-fill"));
        Assert.DoesNotContain(layers.Skip(ids.IndexOf("road-oneway")), l => l!["type"]!.GetValue<string>() is "line" or "fill" or "fill-extrusion");
        Assert.All(MapStyle.TapLayers.Split(','), id => Assert.Contains(id, ids));
        var icons = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "map-styles", "sprite.json")))!.AsObject();
        Assert.All(new[] { "fuel", "parking", "truckstop", "border", "warehouse", "company", "limit", "ban", "finish", "target" },
            kind => Assert.True(icons.ContainsKey("truck-" + kind), kind));

        var sources = style["sources"]!.AsObject();
        Assert.All(layers.Where(l => l!["source"] is not null), l => Assert.True(sources.ContainsKey(l!["source"]!.GetValue<string>())));
    }

    [Fact]
    public void Zooms_and_sizes_follow_the_density_of_the_screen()
    {
        var main = Build("promap-dark3.json")["layers"]!.AsArray().Single(l => l!["id"]!.GetValue<string>() == "route-main")!;
        var width = main["paint"]!["line-width"]!.AsArray();

        // The style: zoom 8 -> 5.8 px. Four times denser: two zooms higher and 23.2 px.
        Assert.Equal(10, width[3]!.GetValue<double>());
        Assert.Equal(23.2, width[4]!.GetValue<double>(), 6);
    }

    // ---- The truck between two fixes ----

    private static double Drive(TruckMotion motion, double seconds, int framesPerSecond = 60)
    {
        var last = motion.Distance;
        for (var i = 0; i < seconds * framesPerSecond; i++)
        {
            motion.Step(1.0 / framesPerSecond, 100_000);
            Assert.True(motion.Distance >= last - 1e-9, "a moving truck went backwards");
            last = motion.Distance;
        }

        return last;
    }

    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    public void The_truck_keeps_up_with_the_gps_at_any_frame_rate(int framesPerSecond)
    {
        var motion = new TruckMotion();
        motion.Fix(1000, 20);
        for (var second = 1; second <= 10; second++)
        {
            Drive(motion, 1, framesPerSecond);
            Assert.Equal(1000 + second * 20, motion.Distance, 0.5);
            motion.Fix(1000 + second * 20, 20);
        }
    }

    [Fact]
    public void An_uneven_fix_is_worked_off_without_a_jump()
    {
        var motion = new TruckMotion();
        motion.Fix(1000, 20);
        Drive(motion, 1);
        motion.Fix(1032, 20); // 12 m further than expected
        var before = motion.Distance;
        motion.Step(1.0 / 60, 100_000);

        Assert.InRange(motion.Distance - before, 0.3, 1);
        Assert.Equal(1072, Drive(motion, 2), 1.0);

        motion.Fix(1060, 20); // 12 m less: it waits
        Drive(motion, 1);
    }

    [Fact]
    public void Without_gps_the_truck_stops_after_a_moment_and_a_standing_one_comes_to_rest()
    {
        var motion = new TruckMotion();
        motion.Fix(1000, 20);
        Assert.Equal(1050, Drive(motion, 30), 0.5);
        Assert.False(motion.Step(1.0 / 60, 100_000));

        motion.Fix(1040, 0);
        for (var i = 0; i < 300; i++) motion.Step(1.0 / 60, 100_000);
        Assert.Equal(1040, motion.Distance, 0.5);

        motion.Fix(5000, 20); // another part of the route: at once
        Assert.Equal(5000, motion.Distance);
    }

    [Fact]
    public void The_camera_goes_near_before_a_turn_and_far_at_speed()
    {
        var town = FollowCamera.For(40, null, false);
        var motorway = FollowCamera.For(85, null, false);
        var atTurn = FollowCamera.For(40, 20, false);

        Assert.True(motorway.Zoom < town.Zoom && town.Zoom < atTurn.Zoom);
        Assert.True(atTurn.Pitch < town.Pitch && town.Pitch < motorway.Pitch);
        Assert.True(motorway.Anchor > town.Anchor);
        Assert.Equal(town, FollowCamera.For(40, 2000, false));

        // No jump anywhere on the way to the turn.
        var last = FollowCamera.For(50, 1000, true);
        for (var meters = 999.0; meters >= 0; meters--)
        {
            var view = FollowCamera.For(50, meters, true);
            Assert.True(Math.Abs(view.Zoom - last.Zoom) < 0.02 && Math.Abs(view.Pitch - last.Pitch) < 0.3);
            last = view;
        }
    }

    [Fact]
    public void The_map_turns_the_shorter_way_and_never_faster_than_the_limit()
    {
        var bearing = FollowCamera.EaseBearing(350, 10, 0.016);
        Assert.InRange(bearing, 350, 352);
        Assert.InRange(Math.Abs(RouteTrack.Turn(90, FollowCamera.EaseBearing(90, 270, 0.016))), 0, 1.61);
    }

    [Fact]
    public void A_turn_is_found_on_the_part_still_ahead()
    {
        // There and back by the same road.
        var track = new RouteTrack([(45.00, 20), (45.01, 20), (45.02, 20), (45.01, 20), (45.00, 20)]);

        Assert.Equal(track.Length * 0.25, track.DistanceOf(45.01, 20, 0)!.Value, 1.0);
        Assert.Equal(track.Length * 0.75, track.DistanceOf(45.01, 20, track.Length * 0.6)!.Value, 1.0);
        Assert.Null(track.DistanceOf(46, 20, 0));
    }

    private static JsonNode Build(string file)
        => JsonNode.Parse(MapStyle.Build(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "map-styles", file)), "file:///x.pmtiles", "file:///f/", 2))!;
}
