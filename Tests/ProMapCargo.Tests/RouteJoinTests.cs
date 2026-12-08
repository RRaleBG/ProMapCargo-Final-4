using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Tests;

/// <summary>A route across two offline packages.</summary>
public class RouteJoinTests
{
    private static OfflineManeuver M(int i, string type, double fromStart) => new(i, type, type, 0, fromStart, 0, 0, null, null);

    [Fact]
    public void Gateway_candidates_lie_in_the_common_area_on_the_way()
    {
        var points = RouteJoin.GatewayCandidates((42.55, 21.9), (41.39, 2.17), (41.8, 13.3, 46.6, 23.1), (36.0, -9.5, 47.1, 19.5));

        Assert.NotEmpty(points);
        Assert.All(points, p => Assert.InRange(p.Lon, 13.3, 19.5));
        Assert.True(points[0].Lon > points[^1].Lon); // from the start's side
    }

    [Fact]
    public void Boxes_that_do_not_touch_have_no_candidates()
        => Assert.Empty(RouteJoin.GatewayCandidates((0, 0), (10, 10), (0, 0, 1, 1), (5, 5, 6, 6)));

    [Fact]
    public void Two_legs_become_one_route_in_order()
    {
        var first = new OfflineRoute(1000, 60, [(0, 0), (0, 1)], [M(0, "depart", 0), M(1, "turn-left", 500), M(2, "arrive", 1000)], "a", "gw", 10, [])
        { SpeedLimits = [new SpeedLimitSpan(0, 80)] };
        var second = new OfflineRoute(2000, 120, [(0, 1), (0, 2)], [M(0, "depart", 0), M(1, "turn-right", 300), M(2, "arrive", 2000)], "gw", "b", 20, [])
        { SpeedLimits = [new SpeedLimitSpan(0, 90)] };

        var route = RouteJoin.Join(first, second);

        Assert.Equal(3000, route.DistanceMeters);
        Assert.Equal(3, route.Points.Count);
        Assert.Equal(["depart", "turn-left", "turn-right", "arrive"], route.Maneuvers.Select(m => m.Type));
        Assert.Equal(1300, route.Maneuvers[2].DistanceFromStartMeters);
        Assert.Equal(3000, route.Maneuvers[^1].DistanceFromStartMeters);
        Assert.Equal(1000, route.SpeedLimits[1].FromMeters);
        Assert.Equal("b", route.EndSnap);
    }
}
