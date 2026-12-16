namespace ProMapCargo.OfflineRouting;

/// <summary>
/// Keeps a truck from driving out and back over the same road. The packages leave that turn out
/// at junctions of three and more roads, but not where a street is only split in two in OSM
/// (a name, a surface or a bridge changes): there the search still turned on the spot, e.g. to get
/// round a forbidden turn at the junction before. The shortcuts of the graph cannot be told about a
/// forbidden turn, so a route that has one is repaired: from a little before it the roads are
/// searched one by one (the state is the road driven, not the junction), led by the exact
/// remaining time from the graph, until the route is well past the spot.
/// </summary>
public sealed partial class OfflineRouter
{
    // How far before the turn another way may start, and how far past it the repair goes on.
    private const int RepairBeforeDeciseconds = 3000;
    private const int RepairAfterDeciseconds = 1200;
    private const int MaxRepairs = 12;
    private const int MaxRepairSteps = 30_000;

    private readonly Dictionary<int, int> backwardCost = [];
    private readonly Dictionary<int, int> remainingCost = [];
    private readonly List<int> departing = [];

    /// <summary>The same route without turning back on a road; unchanged when there is no other way.</summary>
    private (List<(int Road, bool Backward)> Roads, int FirstNode, int LastNode) WithoutUTurns(
        SnapPoint start, SnapPoint end, (List<(int Road, bool Backward)> Roads, int FirstNode, int LastNode) path)
    {
        // Arc code = road * 2 + backward; the start and the destination road are part of the chain.
        var chain = new List<int>(path.Roads.Count + 2);
        chain.Add(graph.RoadDirection[start.Road] >= 0 && path.FirstNode == graph.ArriveNode[start.Road * 2] ? start.Road * 2 : start.Road * 2 + 1);
        chain.AddRange(path.Roads.Select(r => r.Road * 2 + (r.Backward ? 1 : 0)));
        chain.Add(EndArc(end, path.LastNode));

        var turn = NextUTurn(chain, 1);
        if (turn < 0)
        {
            return path;
        }

        var targets = ExitNodes(end);
        PrepareRemainingCost(targets);

        // Everything before 'done' is final.
        var done = 0;
        for (var repair = 0; repair < MaxRepairs && turn > 0; repair++)
        {
            var from = turn - 1;
            var before = 0;
            while (from > done && before < RepairBeforeDeciseconds)
            {
                before += graph.RoadWeight[chain[from] >> 1];
                from--;
            }

            List<(int Arc, int Cost)> sources = from == 0
                ? StartArcs(start)
                : [(chain[from], 0)];
            var found = SearchRoads(sources, end, before + RepairAfterDeciseconds, out var arrived);
            if (found is null)
            {
                done = turn;
            }
            else
            {
                chain.RemoveRange(from, chain.Count - from);
                chain.AddRange(found);
                done = chain.Count - 1;
                if (arrived)
                {
                    break;
                }

                // Past the spot: the fastest way on, as before.
                Search([(graph.ArriveNode[chain[^1]], 0)], targets, out var meeting, out _);
                var arcs = CollectPath(meeting, out _, out var lastNode);
                ResetSearch();
                var rest = new List<(int Road, bool Backward)>();
                foreach (var arc in arcs) Unpack(arc, rest);
                chain.AddRange(rest.Select(r => r.Road * 2 + (r.Backward ? 1 : 0)));
                chain.Add(EndArc(end, lastNode));
            }

            turn = NextUTurn(chain, done + 1);
        }

        var roads = chain.Skip(1).Take(chain.Count - 2).Select(arc => (arc >> 1, (arc & 1) == 1)).ToList();
        return (roads, graph.ArriveNode[chain[0]], graph.ArriveNode[chain[^2]]);
    }

    /// <summary>Index of the first road driven straight back over the one before it, -1 = none.</summary>
    private static int NextUTurn(List<int> chain, int from)
    {
        for (var i = from; i < chain.Count; i++)
        {
            if (chain[i] == (chain[i - 1] ^ 1)) return i;
        }

        return -1;
    }

    private int EndArc(SnapPoint end, int lastNode)
        => graph.RoadDirection[end.Road] >= 0 && DepartNodes(end.Road * 2).Contains(lastNode) ? end.Road * 2 : end.Road * 2 + 1;

    private List<(int Arc, int Cost)> StartArcs(SnapPoint start)
    {
        // Same order as EntryNodes: forward first, then backward, each only when it may be driven.
        var entries = EntryNodes(start);
        var forward = graph.RoadDirection[start.Road] >= 0;
        return entries.Select((entry, i) => (start.Road * 2 + (forward && i == 0 ? 0 : 1), entry.Cost)).ToList();
    }

    private List<int>? SearchRoads(List<(int Arc, int Cost)> sources, SnapPoint end, int untilCost, out bool arrived)
    {
        const int arrival = -1;
        arrived = false;
        var cost = new Dictionary<int, int>();
        var parent = new Dictionary<int, int>();
        var settled = new HashSet<int>();
        var queue = new PriorityQueue<(int Arc, int Cost), int>();

        void Reach(int arc, int value, int from, int remaining)
        {
            if (cost.TryGetValue(arc, out var known) && known <= value) return;
            cost[arc] = value;
            parent[arc] = from;
            queue.Enqueue((arc, value), value + remaining);
        }

        foreach (var (arc, value) in sources)
        {
            if (Remaining(graph.ArriveNode[arc]) is var remaining and < int.MaxValue) Reach(arc, value, int.MinValue, remaining);
        }

        var endForward = graph.RoadDirection[end.Road] >= 0;
        var endBackward = graph.RoadDirection[end.Road] <= 0;
        var endWeight = graph.RoadWeight[end.Road];

        while (queue.TryDequeue(out var current, out _))
        {
            if (current.Cost > cost[current.Arc] || current.Arc != arrival && !settled.Add(current.Arc)) continue;
            if (current.Arc == arrival || current.Cost >= untilCost)
            {
                var result = new List<int>();
                if (current.Arc == arrival)
                {
                    arrived = true;
                }

                var arc = current.Arc == arrival ? parent[arrival] : current.Arc;
                var last = arc;
                for (; arc != int.MinValue; arc = parent[arc]) result.Add(arc);
                result.Reverse();
                if (arrived) result.Add(EndArc(end, graph.ArriveNode[last]));
                return result;
            }

            if (settled.Count > MaxRepairSteps)
            {
                return null;
            }

            var node = graph.ArriveNode[current.Arc];
            void Finish(int arc, double share)
            {
                if (arc != (current.Arc ^ 1) && DepartNodes(arc).Contains(node))
                {
                    Reach(arrival, current.Cost + (int)Math.Round(share * endWeight), current.Arc, 0);
                }
            }

            if (endForward) Finish(end.Road * 2, end.Along / end.Length);
            if (endBackward) Finish(end.Road * 2 + 1, (end.Length - end.Along) / end.Length);

            var back = false;
            var onward = false;
            foreach (var arc in ArcsFrom(current.Arc, node))
            {
                if (arc == (current.Arc ^ 1))
                {
                    back = true;
                    continue;
                }

                if (Remaining(graph.ArriveNode[arc]) is not (var remaining and < int.MaxValue)) continue;
                onward = true;
                Reach(arc, current.Cost + graph.RoadWeight[arc >> 1], current.Arc, remaining);
            }

            // The end of a road: turning round is the only way out, but never by choice.
            if (back && !onward && Remaining(graph.ArriveNode[current.Arc ^ 1]) is var home and < int.MaxValue)
            {
                Reach(current.Arc ^ 1, current.Cost + graph.RoadWeight[current.Arc >> 1] + UTurnPenaltyDeciseconds, current.Arc, home);
            }
        }

        return null;
    }

    /// <summary>The roads that may be taken after arriving over 'arc' at its junction node.</summary>
    private List<int> ArcsFrom(int arc, int node)
    {
        // The package has no list of roads per junction; the snapping grid has every road of the cell.
        departing.Clear();
        var junction = (arc & 1) == 0 ? graph.RoadTo[arc >> 1] : graph.RoadFrom[arc >> 1];
        var row = Math.Clamp((int)Math.Floor((graph.NodeLat[junction] / 1e6 - graph.GridMinLat) / graph.GridCellDegrees), 0, graph.GridRows - 1);
        var column = Math.Clamp((int)Math.Floor((graph.NodeLon[junction] / 1e6 - graph.GridMinLon) / graph.GridCellDegrees), 0, graph.GridColumns - 1);
        var cell = row * graph.GridColumns + column;
        for (var i = graph.GridOffsets[cell]; i < graph.GridOffsets[cell + 1]; i++)
        {
            var road = graph.GridRoads[i];
            if (graph.RoadFrom[road] == junction && graph.RoadDirection[road] >= 0 && DepartNodes(road * 2).Contains(node)) departing.Add(road * 2);
            if (graph.RoadTo[road] == junction && graph.RoadDirection[road] <= 0 && DepartNodes(road * 2 + 1).Contains(node)) departing.Add(road * 2 + 1);
        }

        return departing;
    }

    // ---- Exact time from a node to the destination ----

    private void PrepareRemainingCost(List<(int Node, int Cost)> targets)
    {
        backwardCost.Clear();
        remainingCost.Clear();
        var queue = new PriorityQueue<int, int>();
        foreach (var (node, value) in targets)
        {
            if (!backwardCost.TryGetValue(node, out var known) || value < known)
            {
                backwardCost[node] = value;
                queue.Enqueue(node, value);
            }
        }

        while (queue.TryDequeue(out var node, out var value))
        {
            if (value > backwardCost[node]) continue;
            for (var i = graph.DownOffsets[node]; i < graph.DownOffsets[node + 1]; i++)
            {
                var next = graph.DownNode[i];
                var candidate = value + graph.DownWeight[i];
                if (!backwardCost.TryGetValue(next, out var known) || candidate < known)
                {
                    backwardCost[next] = candidate;
                    queue.Enqueue(next, candidate);
                }
            }
        }
    }

    /// <summary>
    /// Fastest time from the node to the destination (int.MaxValue = none). Up the hierarchy and
    /// remembered per node, so thousands of questions cost about as much as a few searches.
    /// </summary>
    private int Remaining(int node)
    {
        if (remainingCost.TryGetValue(node, out var known))
        {
            return known;
        }

        var best = backwardCost.GetValueOrDefault(node, int.MaxValue);
        for (var i = graph.UpOffsets[node]; i < graph.UpOffsets[node + 1]; i++)
        {
            var above = Remaining(graph.UpNode[i]);
            if (above < int.MaxValue) best = Math.Min(best, above + graph.UpWeight[i]);
        }

        remainingCost[node] = best;
        return best;
    }
}
