using NetTopologySuite.Geometries;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;
using System.Diagnostics;

namespace ProMapCargo.Api.Routing;

public sealed class PostGisAStarRouter(
    PostGisRoutingRepository repo,
    TruckEdgeEvaluator evaluator,
    TurnRestrictionMatcher restrictions,
    RoutingGraphCache graphCache,
    TruckBanSchedule truckBans,
    CountryLocator countries)
{
    private const int MaxExpandedStates = 1_000_000;

    // PreviousWay is set only at via nodes of turn restrictions (RestrictionSet.IsViaNode):
    // elsewhere it does not change what may follow, and splitting the state by the
    // incoming way only made A* expand each junction once per way.
    private readonly record struct SearchState(
        long Node,
        long? PreviousWay);

    private sealed record PreviousEntry(SearchState Previous, RoutedTraversal Traversal);

    public async Task<PostGisRouteResult> RouteAsync(
                                                    SnapResult start,
                                                    SnapResult end,
                                                    TruckProfile truck,
                                                    long version,
                                                    DateTimeOffset departure,
                                                    CancellationToken ct)
    {
        var searchTimeBudget = TimeSpan.FromSeconds(240);

        var startEdgeIds =
            start.EdgeId == end.EdgeId
                ? new[] { start.EdgeId }
                : new[] { start.EdgeId, end.EdgeId };

        var terminalEdges =
            (await repo.GetEdgesByIdsAsync(
                startEdgeIds,
                version,
                ct))
            .ToDictionary(x => x.Id);

        if (!terminalEdges.TryGetValue(start.EdgeId, out var startEdge))
        {
            return new PostGisRouteResult(
                false,
                [],
                0,
                0,
                0,
                "PostGIS-AStar",
                "Start edge not found.",
                [],
                null,
                null);
        }

        if (!terminalEdges.TryGetValue(end.EdgeId, out var endEdge))
        {
            return new PostGisRouteResult(
                false,
                [],
                0,
                0,
                0,
                "PostGIS-AStar",
                "Destination edge not found.",
                [],
                null,
                null);
        }

        /*
         * ------------------------------------------------------------
         * 1. START == END EDGE
         * ------------------------------------------------------------
         */

        if (start.EdgeId == end.EdgeId)
        {
            var directCandidates =
                new List<RoutedTraversal>();

            var startSnap = BuildSnapDebug(start, startEdge);
            var endSnap = BuildSnapDebug(end, endEdge);

            if (end.Fraction >= start.Fraction &&
                start.CanTravelForward &&
                evaluator.Allowed(startEdge, truck, out _))
            {
                var distance =
                    Math.Max(
                        0,
                        end.Fraction - start.Fraction)
                    * start.EdgeLengthM;

                var duration =
                    DurationSeconds(
                        distance,
                        evaluator.Speed(startEdge, truck));

                directCandidates.Add(
                    new RoutedTraversal(
                        startEdge.Id,
                        startEdge.SourceNode,
                        startEdge.TargetNode,
                        true,
                        distance,
                        duration));
            }

            if (end.Fraction <= start.Fraction &&
                start.CanTravelReverse &&
                evaluator.Allowed(startEdge, truck, out _))
            {
                var distance =
                    Math.Max(
                        0,
                        start.Fraction - end.Fraction)
                    * start.EdgeLengthM;

                var duration =
                    DurationSeconds(
                        distance,
                        evaluator.Speed(startEdge, truck));

                directCandidates.Add(
                    new RoutedTraversal(
                        startEdge.Id,
                        startEdge.SourceNode,
                        startEdge.TargetNode,
                        false,
                        distance,
                        duration));
            }

            if (directCandidates.Count == 0)
            {
                return new PostGisRouteResult(
                    false,
                    [],
                    0,
                    0,
                    1,
                    "PostGIS-AStar",
                    "No valid direction exists between start and destination on the same edge.",
                    [],
                    startSnap,
                    endSnap);
            }

            var direct =
                directCandidates
                    .OrderBy(x => x.DurationS)
                    .First();

            return new PostGisRouteResult(
                true,
                new[] { direct },
                direct.DistanceM,
                direct.DurationS,
                1,
                "PostGIS-AStar",
                null,
                [BuildTraversalHighlight(startEdge, direct.DistanceM, direct.DurationS)],
                startSnap,
                endSnap);
        }

        /*
         * ------------------------------------------------------------
         * 2. RESTRICTIONS
         * ------------------------------------------------------------
         */

        var restrictionSet =
            await restrictions.LoadAsync(
                version,
                ct);

        /*
         * ------------------------------------------------------------
         * 3. A* STATE
         *
         * State = node + previous way.
         *
         * previous way is required for turn restrictions.
         * ------------------------------------------------------------
         */

        var dist =
            new Dictionary<SearchState, double>();

        var prev =
            new Dictionary<SearchState, PreviousEntry>();

        /*
         * Initial partial traversals from the snapped start point.
         *
         * We start in the graph at either endpoint of the snapped
         * start edge, depending on legal travel direction.
         */

        var seedTraversals =
            new Dictionary<SearchState, RoutedTraversal>();

        var startSpeed =
            evaluator.Speed(
                startEdge,
                truck);

        if (!evaluator.Allowed(
                startEdge,
                truck,
                out _))
        {
            return new PostGisRouteResult(
                false,
                [],
                0,
                0,
                0,
                "PostGIS-AStar",
                "Start edge is not legal for this truck profile.",
                [],
                BuildSnapDebug(start, startEdge),
                BuildSnapDebug(end, endEdge));
        }

        if (start.CanTravelForward)
        {
            var distance =
                Math.Max(
                    0,
                    1d - start.Fraction)
                * start.EdgeLengthM;

            var duration =
                DurationSeconds(
                    distance,
                    startSpeed);

            var state =
                new SearchState(
                    startEdge.TargetNode,
                    restrictionSet.IsViaNode(startEdge.TargetNode) ? startEdge.WayId : null);

            var traversal =
                new RoutedTraversal(
                    startEdge.Id,
                    startEdge.SourceNode,
                    startEdge.TargetNode,
                    true,
                    distance,
                    duration);

            AddSeed(
                state,
                duration,
                traversal,
                dist,
                seedTraversals);
        }

        if (start.CanTravelReverse)
        {
            var distance =
                Math.Max(
                    0,
                    start.Fraction)
                * start.EdgeLengthM;

            var duration =
                DurationSeconds(
                    distance,
                    startSpeed);

            var state =
                new SearchState(
                    startEdge.SourceNode,
                    restrictionSet.IsViaNode(startEdge.SourceNode) ? startEdge.WayId : null);

            var traversal =
                new RoutedTraversal(
                    startEdge.Id,
                    startEdge.SourceNode,
                    startEdge.TargetNode,
                    false,
                    distance,
                    duration);

            AddSeed(
                state,
                duration,
                traversal,
                dist,
                seedTraversals);
        }

        if (dist.Count == 0)
        {
            return new PostGisRouteResult(
                false,
                [],
                0,
                0,
                0,
                "PostGIS-AStar",
                "Start edge has no legal travel direction.",
                [],
                BuildSnapDebug(start, startEdge),
                BuildSnapDebug(end, endEdge));
        }

        /*
         * Node coordinates are derived from edge geometries so A*
         * can calculate a straight-line lower-bound heuristic without
         * an additional database query for every node.
         */

        var nodeCoordinates =
            new Dictionary<long, Coordinate>();

        RegisterEdgeCoordinates(
            startEdge,
            nodeCoordinates);

        RegisterEdgeCoordinates(
            endEdge,
            nodeCoordinates);

        var queue =
            new PriorityQueue<SearchState, double>();

        var maxTruckSpeedKmh =
            Math.Max(
                5d,
                (double)truck.MaxSpeedKmh);

        var goalPoint =
            end.SnappedPoint.Coordinate;

        var heuristicCache = new Dictionary<long, double>();

        foreach (var pair in dist)
        {
            var state = pair.Key;
            var baseDistance = pair.Value;

            var h =
                GetHeuristicSeconds(
                    state.Node,
                    nodeCoordinates,
                    goalPoint,
                    maxTruckSpeedKmh,
                    heuristicCache);

            queue.Enqueue(
                state,
                baseDistance + h);
        }

        var outgoingCache =
            new Dictionary<
                long,
                IReadOnlyList<(RoadEdge Edge, bool Forward)>>();

        /*
         * The routing graph is served from a process-wide tile cache
         * (RoutingGraphCache). Tiles around the start/destination are
         * loaded up front, in parallel; a tile that is already cached
         * costs nothing. Tiles outside that area are loaded on demand the
         * first time the search reaches them.
         */

        var graph =
            graphCache.CreateView(version);

        await graph.PreloadAsync(
            start.SnappedPoint.Coordinate,
            end.SnappedPoint.Coordinate,
            ct);

        var frontierPrefetchNodes = new HashSet<long>();

        /*
         * Truck bans: a node in a country with a nationwide ban in force when the truck
         * would get there (departure + cost so far) cannot be entered. Only looked at when
         * the schedule has a ban for this truck within two days of departure, and only
         * with TruckBans:ApplyToRouting on (off for now: bans are informational).
         */
        var banSchedule = truckBans.ApplyToRouting ? await truckBans.GetAsync(ct) : TruckBanSchedule.Snapshot.Empty;
        var checkBans = banSchedule.Any(departure, departure.AddDays(2), truck.GrossWeightTons);
        var nodeCountry = new Dictionary<long, string?>();
        var blockedBy = new Dictionary<string, TruckBanSchedule.Interval>();

        var stopwatch = Stopwatch.StartNew();

        SearchState? bestGoalState = null;
        RoutedTraversal? bestFinalTraversal = null;
        var bestGoalCost = double.PositiveInfinity;

        var expanded = 0;

        /*
         * ------------------------------------------------------------
         * 4. A* SEARCH
         * ------------------------------------------------------------
         */

        while (queue.Count > 0 &&
               expanded < MaxExpandedStates)
        {
            ct.ThrowIfCancellationRequested();

            if (stopwatch.Elapsed >= searchTimeBudget)
            {
                return new PostGisRouteResult(
                    false,
                    [],
                    0,
                    0,
                    expanded,
                    "PostGIS-AStar",
                    $"A* search exceeded the {searchTimeBudget.TotalSeconds:0.#} s budget.",
                    [],
                    BuildSnapDebug(start, startEdge),
                    BuildSnapDebug(end, endEdge));
            }

            if (!queue.TryDequeue(
                    out var state,
                    out var entryPriority))
            {
                break;
            }

            /*
             * Once the smallest possible f-score is already worse
             * than the best complete solution, the current solution
             * is optimal.
             */

            if (bestGoalState is not null &&
                entryPriority >= bestGoalCost)
            {
                break;
            }

            if (!dist.TryGetValue(
                    state,
                    out var baseCost))
            {
                continue;
            }

            var currentPriority =
                baseCost +
                GetHeuristicSeconds(
                    state.Node,
                    nodeCoordinates,
                    goalPoint,
                    maxTruckSpeedKmh,
                    heuristicCache);

            /*
             * Ignore stale PriorityQueue entries.
             *
             * PriorityQueue has no decrease-key, so a state is enqueued
             * again every time a cheaper path to it is found. The older
             * entry carries a WORSE (higher) priority than the state's
             * current best f-score, so it is the entry priority that
             * must be compared against the current one. Without this
             * check every duplicate re-expands the node and all of its
             * outgoing edges.
             */

            if (entryPriority > currentPriority + 0.000001)
            {
                continue;
            }

            expanded++;

            /*
             * --------------------------------------------------------
             * Check whether we can finish on the destination edge.
             * --------------------------------------------------------
             */

            if (state.Node == endEdge.SourceNode &&
                end.CanTravelForward &&
                restrictionSet.Allows(
                    state.PreviousWay,
                    endEdge.WayId,
                    state.Node))
            {
                var distance =
                    Math.Max(
                        0,
                        end.Fraction)
                    * end.EdgeLengthM;

                var duration =
                    DurationSeconds(
                        distance,
                        evaluator.Speed(
                            endEdge,
                            truck));

                var total =
                    baseCost + duration;

                if (total < bestGoalCost)
                {
                    bestGoalCost = total;
                    bestGoalState = state;
                    bestFinalTraversal =
                        distance <= 0
                            ? null
                            : new RoutedTraversal(
                                endEdge.Id,
                                endEdge.SourceNode,
                                endEdge.TargetNode,
                                true,
                                distance,
                                duration);
                }
            }

            if (state.Node == endEdge.TargetNode &&
                end.CanTravelReverse &&
                restrictionSet.Allows(
                    state.PreviousWay,
                    endEdge.WayId,
                    state.Node))
            {
                var distance =
                    Math.Max(
                        0,
                        1d - end.Fraction)
                    * end.EdgeLengthM;

                var duration =
                    DurationSeconds(
                        distance,
                        evaluator.Speed(
                            endEdge,
                            truck));

                var total =
                    baseCost + duration;

                if (total < bestGoalCost)
                {
                    bestGoalCost = total;
                    bestGoalState = state;
                    bestFinalTraversal =
                        distance <= 0
                            ? null
                            : new RoutedTraversal(
                                endEdge.Id,
                                endEdge.SourceNode,
                                endEdge.TargetNode,
                                false,
                                distance,
                                duration);
                }
            }

            /*
             * --------------------------------------------------------
             * Expand graph node.
             * --------------------------------------------------------
             */

            IReadOnlyList<(RoadEdge Edge, bool Forward)>? outgoing;

            if (nodeCoordinates.TryGetValue(
                    state.Node,
                    out var nodeCoordinate))
            {
                // Normal path: served from the in-memory tile cache.
                outgoing =
                    await graph.GetOutgoingAsync(
                        state.Node,
                        nodeCoordinate,
                        ct);
            }
            else if (!outgoingCache.TryGetValue(
                         state.Node,
                         out outgoing))
            {
                // Node without a known coordinate (should not happen):
                // fall back to the per-node batch query.
                frontierPrefetchNodes.Clear();
                frontierPrefetchNodes.Add(state.Node);

                foreach (var queued in queue.UnorderedItems)
                {
                    frontierPrefetchNodes.Add(queued.Element.Node);

                    if (frontierPrefetchNodes.Count >= 64)
                    {
                        break;
                    }
                }

                var prefetchedOutgoing =
                    await repo.GetOutgoingBatchAsync(
                        [.. frontierPrefetchNodes],
                        version,
                        ct);

                foreach (var pair in prefetchedOutgoing)
                {
                    outgoingCache[pair.Key] = pair.Value;
                }

                outgoingCache.TryGetValue(
                    state.Node,
                    out outgoing);

                outgoing ??= [];
            }

            // The edge the best path came by: a truck does not turn round on the road at a
            // junction (back along the same edge), unless it is a dead end.
            long? arrivedBy = prev.TryGetValue(state, out var arrival) ? arrival.Traversal.EdgeId : null;

            foreach (var (edge, forward) in outgoing)
            {
                if (!evaluator.Allowed(
                        edge,
                        truck,
                        out _))
                {
                    continue;
                }

                if (arrivedBy == edge.Id && outgoing.Count > 1)
                {
                    continue;
                }

                if (!restrictionSet.Allows(
                        state.PreviousWay,
                        edge.WayId,
                        state.Node))
                {
                    continue;
                }

                var nextNode =
                    forward
                        ? edge.TargetNode
                        : edge.SourceNode;

                RegisterEdgeCoordinates(
                    edge,
                    nodeCoordinates);

                var speed =
                    evaluator.Speed(
                        edge,
                        truck);

                var seconds =
                    DurationSeconds(
                        edge.LengthM,
                        speed);

                var newDistance =
                    baseCost + seconds;

                if (checkBans)
                {
                    if (!nodeCountry.TryGetValue(nextNode, out var country))
                    {
                        country = nodeCoordinates.TryGetValue(nextNode, out var at) ? countries.CountryAt(at) : null;
                        nodeCountry[nextNode] = country;
                    }

                    if (country is not null &&
                        banSchedule.At(country, departure.AddSeconds(newDistance), truck.GrossWeightTons) is { } ban)
                    {
                        blockedBy[country] = ban;
                        continue;
                    }
                }

                var nextState =
                    new SearchState(
                        nextNode,
                        restrictionSet.IsViaNode(nextNode) ? edge.WayId : null);

                if (dist.TryGetValue(
                        nextState,
                        out var oldDistance) &&
                    newDistance >= oldDistance)
                {
                    continue;
                }

                dist[nextState] =
                    newDistance;

                prev[nextState] =
                    new PreviousEntry(
                        state,
                        new RoutedTraversal(
                            edge.Id,
                            edge.SourceNode,
                            edge.TargetNode,
                            forward,
                            edge.LengthM,
                            seconds));

                /*
                 * This state is no longer a pure initial seed if a
                 * cheaper graph path has now reached it.
                 */

                seedTraversals.Remove(
                    nextState);

                var heuristic =
                    GetHeuristicSeconds(
                        nextNode,
                        nodeCoordinates,
                        goalPoint,
                        maxTruckSpeedKmh,
                        heuristicCache);

                queue.Enqueue(
                    nextState,
                    newDistance + heuristic);
            }
        }

        /*
         * ------------------------------------------------------------
         * 5. NO ROUTE
         * ------------------------------------------------------------
         */

        if (bestGoalState is null)
        {
            var reason =
                expanded >= MaxExpandedStates
                    ? $"A* expansion limit reached ({MaxExpandedStates:N0})."
                    : "Ruta nije pronađena.";

            // The way is closed by a ban, not missing: say where and until when (local time).
            var banReason = blockedBy.Count == 0
                ? null
                : "Zabrana vožnje kamiona: " +
                  string.Join(", ", blockedBy.Values.Select(b => $"{TruckBanCountries.SerbianName(b.CountryCode)} do {b.LocalEnd} (lokalno vreme)")) +
                  ". Ruta nije moguća bez ulaska u zabranu; pokušajte sa kasnijim polaskom.";

            return new PostGisRouteResult(
                false,
                [],
                0,
                0,
                expanded,
                "PostGIS-AStar",
                banReason ?? reason,
                [],
                BuildSnapDebug(start, startEdge),
                BuildSnapDebug(end, endEdge),
                banReason);
        }

        /*
         * ------------------------------------------------------------
         * 6. RECONSTRUCT ROUTE
         * ------------------------------------------------------------
         */

        var reversed =
            new List<RoutedTraversal>();

        var cursor =
            bestGoalState.Value;

        while (prev.TryGetValue(
                   cursor,
                   out var entry))
        {
            reversed.Add(
                entry.Traversal);

            cursor =
                entry.Previous;
        }

        if (seedTraversals.TryGetValue(
                cursor,
                out var seedTraversal))
        {
            reversed.Add(
                seedTraversal);
        }

        reversed.Reverse();

        if (bestFinalTraversal is not null)
        {
            reversed.Add(
                bestFinalTraversal);
        }

        if (reversed.Count == 0)
        {
            return new PostGisRouteResult(
                false,
                [],
                0,
                0,
                expanded,
                "PostGIS-AStar",
                "Route reconstruction returned no traversals.",
                [],
                BuildSnapDebug(start, startEdge),
                BuildSnapDebug(end, endEdge));
        }

        /*
         * ------------------------------------------------------------
         * 7. FINAL TOTALS
         * ------------------------------------------------------------
         */

        var totalDistance =
            reversed.Sum(
                x => x.DistanceM);

        var totalDuration =
            reversed.Sum(
                x => x.DurationS);

        var edgeLookup = terminalEdges;
        var highlights =
            reversed
                .Take(8)
                .Select(traversal =>
                {
                    if (edgeLookup.TryGetValue(traversal.EdgeId, out var edge))
                    {
                        return BuildTraversalHighlight(edge, traversal.DistanceM, traversal.DurationS);
                    }

                    return $"edge {traversal.EdgeId}: {traversal.DistanceM:F0} m / {traversal.DurationS:F0} s";
                })
                .ToList();

        return new PostGisRouteResult(
            true,
            reversed,
            totalDistance,
            totalDuration,
            expanded,
            "PostGIS-AStar",
            null,
            highlights,
            BuildSnapDebug(start, startEdge),
            BuildSnapDebug(end, endEdge));
    }

    private static void AddSeed(
        SearchState state,
        double durationSeconds,
        RoutedTraversal traversal,
        Dictionary<SearchState, double> dist,
        Dictionary<SearchState, RoutedTraversal> seeds)
    {
        if (!dist.TryGetValue(
                state,
                out var oldDuration) ||
            durationSeconds < oldDuration)
        {
            dist[state] = durationSeconds;
            seeds[state] = traversal;
        }
    }

    private static string BuildSnapDebug(
        SnapResult snap,
        RoadEdge edge)
    {
        var road = string.IsNullOrWhiteSpace(edge.Name)
            ? edge.Highway
            : edge.Name;

        var reference = string.IsNullOrWhiteSpace(edge.Ref)
            ? string.Empty
            : $" [{edge.Ref}]";

        return $"edge {edge.Id} · {road ?? "unknown"}{reference} · offset {snap.DistanceToEdgeM:F0} m · fraction {snap.Fraction:F3}";
    }

    private static string BuildTraversalHighlight(
        RoadEdge edge,
        double distanceMeters,
        double durationSeconds)
    {
        var road = string.IsNullOrWhiteSpace(edge.Name)
            ? edge.Highway
            : edge.Name;

        var reference = string.IsNullOrWhiteSpace(edge.Ref)
            ? string.Empty
            : $" [{edge.Ref}]";

        return $"{road ?? "unknown"}{reference}: {distanceMeters:F0} m / {durationSeconds:F0} s";
    }

    internal static void RegisterEdgeCoordinates(
        RoadEdge edge,
        Dictionary<long, Coordinate> coordinates)
    {
        if (edge.SourceCoordinate is not null)
        {
            coordinates[edge.SourceNode] = edge.SourceCoordinate;
        }

        if (edge.TargetCoordinate is not null)
        {
            coordinates[edge.TargetNode] = edge.TargetCoordinate;
            return;
        }

        if (edge.Geometry is not LineString line ||
            line.Coordinates.Length < 2)
        {
            return;
        }

        coordinates[edge.SourceNode] = line.Coordinates[0];
        coordinates[edge.TargetNode] = line.Coordinates[^1];
    }

    private static double DurationSeconds(
        double distanceMeters,
        double speedKmh)
    {
        var speedMs =
            Math.Max(
                1d,
                speedKmh / 3.6);

        return distanceMeters / speedMs;
    }

    private static double GetHeuristicSeconds(
        long node,
        Dictionary<long, Coordinate> coordinates,
        Coordinate goal,
        double maxSpeedKmh,
        Dictionary<long, double> heuristicCache)
    {
        if (heuristicCache.TryGetValue(node, out var cachedSeconds))
        {
            return cachedSeconds;
        }

        if (!coordinates.TryGetValue(
                node,
                out var current))
        {
            return 0;
        }

        var distance =
            GreatCircleDistanceMeters(
                current.Y,
                current.X,
                goal.Y,
                goal.X);

        var seconds = DurationSeconds(
            distance,
            maxSpeedKmh);

        heuristicCache[node] = seconds;
        return seconds;
    }

    private static double GreatCircleDistanceMeters(
        double lat1,
        double lon1,
        double lat2,
        double lon2)
    {
        const double EarthRadiusMeters = 6_371_000d;

        var p1 = lat1 * Math.PI / 180d;

        var p2 = lat2 * Math.PI / 180d;

        var dLat = (lat2 - lat1) * Math.PI / 180d;

        var dLon = (lon2 - lon1) * Math.PI / 180d;

        var a =
            Math.Sin(dLat / 2d) *
            Math.Sin(dLat / 2d) +
            Math.Cos(p1) *
            Math.Cos(p2) *
            Math.Sin(dLon / 2d) *
            Math.Sin(dLon / 2d);

        return EarthRadiusMeters * 2d * Math.Atan2(Math.Sqrt(a), Math.Sqrt(Math.Max(0d, 1d - a)));
    }
}