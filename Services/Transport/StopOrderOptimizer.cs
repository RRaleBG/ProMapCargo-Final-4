namespace ProMapCargo.Api.Services.Transport;

/// <summary>
/// Best visiting order of an order's stops: the shortest path through all of them (any stop of the
/// first group may start it, the path ends where it ends), while every stop of an earlier group
/// comes before every stop of a later one. The order form groups stops as loading, waypoints,
/// unloading, so loads are always picked up before anything is unloaded. Exact (Held-Karp
/// dynamic programming), which stays fast up to <see cref="MaxStops"/> stops. Pure, so tested.
/// </summary>
public static class StopOrderOptimizer
{
    public const int MaxStops = 15;

    /// <param name="groups">Group of each stop (0 loading, 1 waypoint, 2 unloading; any ascending numbers work).</param>
    /// <param name="cost">cost[i, j]: cost of driving from stop i to stop j; PositiveInfinity when there is no road.</param>
    /// <returns>Stop indexes in the best order, or null when no order without an impossible leg exists.</returns>
    public static int[]? Solve(IReadOnlyList<int> groups, double[,] cost)
    {
        var n = groups.Count;
        if (n == 0)
        {
            return [];
        }

        if (n > MaxStops)
        {
            throw new ArgumentException($"Najviše {MaxStops} tačaka za optimizaciju redosleda.");
        }

        if (cost.GetLength(0) != n || cost.GetLength(1) != n)
        {
            throw new ArgumentException("Matrica troškova ne odgovara broju tačaka.");
        }

        // earlier[j]: stops that must already be visited before j can come next.
        var earlier = new int[n];
        for (var j = 0; j < n; j++)
        {
            for (var i = 0; i < n; i++)
            {
                if (groups[i] < groups[j])
                {
                    earlier[j] |= 1 << i;
                }
            }
        }

        var full = (1 << n) - 1;
        var best = new double[1 << n, n];
        var from = new sbyte[1 << n, n];
        for (var mask = 0; mask <= full; mask++)
        {
            for (var j = 0; j < n; j++)
            {
                best[mask, j] = double.PositiveInfinity;
                from[mask, j] = -1;
            }
        }

        for (var j = 0; j < n; j++)
        {
            if (earlier[j] == 0)
            {
                best[1 << j, j] = 0;
            }
        }

        for (var mask = 1; mask <= full; mask++)
        {
            for (var last = 0; last < n; last++)
            {
                var here = best[mask, last];
                if (double.IsPositiveInfinity(here))
                {
                    continue;
                }

                for (var next = 0; next < n; next++)
                {
                    var bit = 1 << next;
                    if ((mask & bit) != 0 || (earlier[next] & ~mask) != 0)
                    {
                        continue;
                    }

                    var total = here + cost[last, next];
                    if (total < best[mask | bit, next])
                    {
                        best[mask | bit, next] = total;
                        from[mask | bit, next] = (sbyte)last;
                    }
                }
            }
        }

        var end = -1;
        for (var j = 0; j < n; j++)
        {
            if (!double.IsPositiveInfinity(best[full, j]) && (end < 0 || best[full, j] < best[full, end]))
            {
                end = j;
            }
        }

        if (end < 0)
        {
            return null;
        }

        var order = new int[n];
        var m = full;
        for (var k = n - 1; k >= 0; k--)
        {
            order[k] = end;
            var previous = from[m, end];
            m &= ~(1 << end);
            end = previous;
        }

        return order;
    }

    /// <summary>Total cost of driving the stops in this order.</summary>
    public static double Cost(IReadOnlyList<int> order, double[,] cost)
    {
        var total = 0d;
        for (var k = 1; k < order.Count; k++)
        {
            total += cost[order[k - 1], order[k]];
        }

        return total;
    }
}
