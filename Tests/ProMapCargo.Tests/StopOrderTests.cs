using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Geo;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Tests;

/// <summary>Multi-stop orders: quickest visiting order, loading before waypoints before unloading.</summary>
public class StopOrderTests
{
    // Stops on a line: cost = distance between positions.
    private static double[,] Line(params double[] positions)
    {
        var n = positions.Length;
        var cost = new double[n, n];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                cost[i, j] = Math.Abs(positions[i] - positions[j]);
            }
        }

        return cost;
    }

    [Fact]
    public void Unloadings_are_visited_along_the_way_not_in_the_entered_order()
    {
        // Loading at 0, unloadings entered as 30, 10, 20.
        var order = StopOrderOptimizer.Solve([0, 2, 2, 2], Line(0, 30, 10, 20))!;

        Assert.Equal([0, 2, 3, 1], order);
        Assert.Equal(30, StopOrderOptimizer.Cost(order, Line(0, 30, 10, 20)));
    }

    [Fact]
    public void Loading_comes_before_every_unloading_even_when_longer()
    {
        // The unloading at 1 is right next to the start loading at 0, but the second loading is at 10.
        var cost = Line(0, 10, 1);
        var order = StopOrderOptimizer.Solve([0, 0, 2], cost)!;

        // Either loading may start; both come before the unloading: 10 -> 0 -> 1 (11) beats 0 -> 10 -> 1 (19).
        Assert.Equal([1, 0, 2], order);
    }

    [Fact]
    public void Waypoints_stay_between_loading_and_unloading()
    {
        var order = StopOrderOptimizer.Solve([2, 1, 0], Line(0, 5, 10))!;

        Assert.Equal([2, 1, 0], order);
    }

    [Fact]
    public void No_order_when_a_required_leg_is_impossible()
    {
        var cost = Line(0, 10, 20);
        cost[0, 1] = double.PositiveInfinity;
        cost[0, 2] = double.PositiveInfinity;

        // Only stop 0 may start (group 0) and every leg out of it is impossible.
        Assert.Null(StopOrderOptimizer.Solve([0, 2, 2], cost));
    }

    [Fact]
    public void Fifteen_stops_are_solved_exactly()
    {
        var positions = Enumerable.Range(0, 15).Select(i => (double)(i * 7919 % 101)).ToArray();
        var groups = Enumerable.Range(0, 15).Select(i => i == 0 ? 0 : 2).ToArray();

        var order = StopOrderOptimizer.Solve(groups, Line(positions))!;

        // From the loading at 0 the best path sweeps once up to the farthest point.
        Assert.Equal(positions.Max(), StopOrderOptimizer.Cost(order, Line(positions)));
        Assert.Throws<ArgumentException>(() => StopOrderOptimizer.Solve(new int[16], new double[16, 16]));
    }

    [Fact]
    public void Stops_off_the_server_network_get_straight_line_estimates()
    {
        StopPoint[] stops =
        [
            new(44.8, 20.46, TransportStopType.Loading),   // Beograd
            new(45.25, 19.84, TransportStopType.Unloading), // Novi Sad
            new(52.23, 21.01, TransportStopType.Unloading), // Varšava, outside the server graph
        ];
        var table = new OsrmTable(
            [[0, 95_000, 300_000], [95_000, 0, 310_000], [300_000, 310_000, 0]],
            [[0, 4_000, 9_000], [4_000, 0, 9_500], [9_000, 9_500, 0]],
            [10, 20, 450_000]);

        var (distance, duration, estimated) = StopOrderService.Legs(stops, table);

        Assert.True(estimated);
        Assert.Equal(95_000, distance[0, 1]);
        Assert.Equal(4_000, duration[0, 1]);
        Assert.InRange(distance[0, 2], 900_000, 1_200_000); // ~830 km in a straight line x 1.3
    }

    [Fact]
    public void Without_osrm_every_leg_is_estimated()
    {
        StopPoint[] stops = [new(44.8, 20.46, TransportStopType.Loading), new(45.25, 19.84, TransportStopType.Unloading)];

        var (distance, _, estimated) = StopOrderService.Legs(stops, null);

        Assert.True(estimated);
        Assert.InRange(distance[0, 1], 90_000, 110_000);
    }
}
