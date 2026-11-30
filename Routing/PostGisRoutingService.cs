using Npgsql;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Routing;


public interface IPostGisRoutingService
{
    Task<RouteResponse> CalculateAsync(RouteRequest request, CancellationToken ct);
}


public sealed class PostGisRoutingService(
    PostGisRoutingRepository repo,
    EdgeSnapper snapper,
    PostGisAStarRouter router,
    ManeuverBuilder maneuvers,
    ILogger<PostGisRoutingService> logger) : IPostGisRoutingService
{
    /// <summary>
    /// Extract the coordinate at a fraction along a line that is closest to that fraction.
    /// For the first edge's start snap, this will extract from snap fraction to end.
    /// For the last edge's end snap, this will extract from start to snap point.
    /// </summary>
    static List<double[]> ExtractPointNear(NetTopologySuite.Geometries.LineString line, double fraction, bool isStartSnap)
    {
        var coords = line.Coordinates;
        if (coords.Length < 1)
            return new();

        // Clamp fraction to valid range
        fraction = Math.Max(0, Math.Min(1, fraction));

        // Find the segment this fraction falls into
        var targetDistance = line.Length * fraction;
        var currentDistance = 0.0;

        for (int i = 0; i < coords.Length - 1; i++)
        {
            var segmentDistance = coords[i].Distance(coords[i + 1]);
            var nextDistance = currentDistance + segmentDistance;

            if (targetDistance >= currentDistance && targetDistance <= nextDistance)
            {
                // Interpolate between coords[i] and coords[i+1]
                var segmentFraction = segmentDistance > 0
                    ? (targetDistance - currentDistance) / segmentDistance
                    : 0;

                var interpolatedX = coords[i].X + segmentFraction * (coords[i + 1].X - coords[i].X);
                var interpolatedY = coords[i].Y + segmentFraction * (coords[i + 1].Y - coords[i].Y);

                if (isStartSnap)
                {
                    // For START snap: return interpolated point + all remaining coordinates
                    var result = new List<double[]> { new[] { interpolatedX, interpolatedY } };
                    for (int j = i + 1; j < coords.Length; j++)
                    {
                        result.Add(new[] { coords[j].X, coords[j].Y });
                    }
                    return result;
                }
                else
                {
                    // For END snap: return all coordinates from start TO interpolated point
                    var result = new List<double[]>();
                    for (int j = 0; j <= i; j++)
                    {
                        result.Add(new[] { coords[j].X, coords[j].Y });
                    }
                    result.Add(new[] { interpolatedX, interpolatedY });
                    return result;
                }
            }

            currentDistance = nextDistance;
        }

        // Fallback
        if (isStartSnap)
            return new() { new[] { coords[^1].X, coords[^1].Y } };
        else
            return coords.Select(c => new[] { c.X, c.Y }).ToList();
    }



    public async Task<RouteResponse> CalculateAsync(RouteRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        logger.LogInformation(
            "PostGIS routing started. Start={StartLat},{StartLon} Target={TargetLat},{TargetLon}",
            request.ResolvedStart.Lat,
            request.ResolvedStart.Lon,
            request.Target.Lat,
            request.Target.Lon);

        var truck = request.Truck ?? new TruckProfile
        {
            GrossWeightTons = 40,
            HeightMeters = 4,
            WidthMeters = 2.55m,
            LengthMeters = 16.5m
        }
        ;

        try
        {
            var canConnect = await repo.CanConnectAsync(ct).ConfigureAwait(false);
            if (!canConnect)
            {
                logger.LogWarning("PostGIS connectivity probe failed.");
                return new RouteResponse
                {
                    Code = "RoutingError",
                    Message = "PostGIS database is not reachable.",
                    IsTruckSafe = false,
                    Diagnostics = new RouteDiagnostics
                    {
                        Engine = "PostGIS-AStar",
                        UsedFallback = false,
                        FailureReason = "PostGIS database is not reachable."
                    }
                };
            }
        }
        catch (NpgsqlException ex)
        {
            logger.LogError(ex, "PostGIS database connection failed.");
            return new RouteResponse
            {
                Code = "RoutingError",
                Message = "PostGIS database connection failed.",
                IsTruckSafe = false,
                Diagnostics = new RouteDiagnostics
                {
                    Engine = "PostGIS-AStar",
                    UsedFallback = false,
                    FailureReason = "PostGIS database connection failed."
                }
            };
        }
        catch (TimeoutException ex)
        {
            logger.LogError(ex, "PostGIS database connection timed out.");
            return new RouteResponse
            {
                Code = "RoutingError",
                Message = "PostGIS database connection timed out.",
                IsTruckSafe = false,
                Diagnostics = new RouteDiagnostics
                {
                    Engine = "PostGIS-AStar",
                    UsedFallback = false,
                    FailureReason = "PostGIS database connection timed out."
                }
            };
        }

        var version = await repo.GetActiveGraphVersionAsync(ct).ConfigureAwait(false);
        if (version is null)
        {
            logger.LogWarning("No active graph version found.");
            return new RouteResponse
            {
                Code = "NoGraph",
                Message = "No active graph version found.",
                IsTruckSafe = false,
                Diagnostics = new RouteDiagnostics
                {
                    Engine = "PostGIS-AStar",
                    UsedFallback = false,
                    FailureReason = "No active graph version found."
                }
            };
        }

        var startPoint = request.ResolvedStart;
        var targetPoint = request.Target;

        var s = await snapper.SnapAsync(startPoint, truck, version.Value, ct).ConfigureAwait(false);
        var e = await snapper.SnapAsync(targetPoint, truck, version.Value, ct).ConfigureAwait(false);

        if (s is not null)
        {
            logger.LogInformation(
                "Start snap resolved. EdgeId={EdgeId} Fraction={Fraction} DistanceMeters={DistanceMeters}",
                s.EdgeId,
                s.Fraction,
                s.DistanceToEdgeM);
        }
        else
        {
            logger.LogWarning("Start snap failed.");
        }

        if (e is not null)
        {
            logger.LogInformation(
                "Destination snap resolved. EdgeId={EdgeId} Fraction={Fraction} DistanceMeters={DistanceMeters}",
                e.EdgeId,
                e.Fraction,
                e.DistanceToEdgeM);
        }
        else
        {
            logger.LogWarning("Destination snap failed.");
        }

        if (s is null || e is null)
        {
            var failureReason = s is null && e is null
                ? "Start and destination could not be snapped to the active graph."
                : s is null
                    ? "Start could not be snapped to the active graph."
                    : "Destination could not be snapped to the active graph.";

            return new RouteResponse
            {
                Code = "SnapFailed",
                Message = failureReason,
                IsTruckSafe = false,
                Diagnostics = new RouteDiagnostics
                {
                    Engine = "PostGIS-AStar",
                    UsedFallback = false,
                    GraphVersion = version,
                    FailureReason = failureReason
                }
            };
        }

        var r = await router.RouteAsync(s, e, truck, version.Value, request.DepartureAt ?? DateTimeOffset.UtcNow, ct).ConfigureAwait(false);

        if (!r.Success)
        {
            logger.LogWarning("Routing failed. Reason={FailureReason}", r.FailureReason);
            return new RouteResponse
            {
                // TruckBan is not eligible for the OSRM fallback (OSRM does not know the bans).
                Code = r.BanReason is null ? "NoPath" : "TruckBan",
                Message = r.FailureReason,
                IsTruckSafe = false,
                Diagnostics = new RouteDiagnostics
                {
                    Engine = r.Engine,
                    UsedFallback = false,
                    ExpandedStates = r.ExpandedStates,
                    GraphVersion = version,
                    FailureReason = r.FailureReason,
                    StartSnap = r.StartSnap,
                    EndSnap = r.EndSnap,
                    TraversalCount = r.Traversals.Count,
                    Highlights = r.DebugHighlights
                }
            };
        }

        logger.LogInformation(
            "Routing succeeded. Traversals={TraversalCount} DistanceMeters={DistanceMeters} DurationSeconds={DurationSeconds}",
            r.Traversals.Count,
            r.DistanceM,
            r.DurationS);

        var edgeIds = r.Traversals.Select(x => x.EdgeId).ToArray();
        var edges = await repo.GetEdgesByIdsAsync(edgeIds, version.Value, ct).ConfigureAwait(false);
        var byId = edges.ToDictionary(x => x.Id);

        var geometry = RouteGeometryBuilder.Build(r.Traversals, byId, s, e);

        logger.LogInformation(
            "Route geometry built. OriginalPoints={OriginalPoints} OrientedPoints={OrientedPoints} TrimmedPoints={TrimmedPoints} FinalPoints={FinalPoints}",
            geometry.OriginalPointCount,
            geometry.OrientedPointCount,
            geometry.TrimmedPointCount,
            geometry.FinalPointCount);

        if (!geometry.Success)
        {
            logger.LogWarning("Invalid route geometry. Reason={FailureReason}", geometry.FailureReason);

            return new RouteResponse
            {
                Code = "InvalidRouteGeometry",
                Message = geometry.FailureReason,
                IsTruckSafe = false,
                Diagnostics = new RouteDiagnostics
                {
                    Engine = r.Engine,
                    UsedFallback = false,
                    ExpandedStates = r.ExpandedStates,
                    GraphVersion = version,
                    FailureReason = geometry.FailureReason,
                    StartSnap = r.StartSnap,
                    EndSnap = r.EndSnap,
                    TraversalCount = r.Traversals.Count,
                    Highlights = r.DebugHighlights
                }
            };
        }

        var coordinates = geometry.Coordinates.ToList();
        var geo = new Dictionary<string, object?>
        {
            ["type"] = "LineString",
            ["coordinates"] = coordinates
        };

        var startSnap = s is null || !byId.TryGetValue(s.EdgeId, out var startEdge)
            ? null
            : $"edge {startEdge.Id} · {(string.IsNullOrWhiteSpace(startEdge.Name) ? startEdge.Highway : startEdge.Name)}{(string.IsNullOrWhiteSpace(startEdge.Ref) ? string.Empty : $" [{startEdge.Ref}]")} · offset {s.DistanceToEdgeM:F0} m · fraction {s.Fraction:F3}";

        var endSnap = e is null || !byId.TryGetValue(e.EdgeId, out var endEdge)
            ? null
            : $"edge {endEdge.Id} · {(string.IsNullOrWhiteSpace(endEdge.Name) ? endEdge.Highway : endEdge.Name)}{(string.IsNullOrWhiteSpace(endEdge.Ref) ? string.Empty : $" [{endEdge.Ref}]")} · offset {e.DistanceToEdgeM:F0} m · fraction {e.Fraction:F3}";

        var routeHighlights = r.Traversals.Select(tr => byId.TryGetValue(tr.EdgeId, out var edge)
                ? $"{(string.IsNullOrWhiteSpace(edge.Name) ? edge.Highway : edge.Name)}{(string.IsNullOrWhiteSpace(edge.Ref) ? string.Empty : $" [{edge.Ref}]")}: {tr.DistanceM:F0} m / {tr.DurationS:F0} s"
                : $"edge {tr.EdgeId}: {tr.DistanceM:F0} m / {tr.DurationS:F0} s")
            .Take(12)
            .ToList();

        var candidate = new RouteCandidate
        {
            Distance = r.DistanceM,
            Duration = r.DurationS,
            Geometry = geo,
            Legs = null,
            Analysis = new RouteAnalysis
            {
                Restricted = false,
                Score = 0,
                Violations = [],
                Debug = new RouteDebug
                {
                    Summary = $"{r.Traversals.Count} traversals through PostGIS truck graph.",
                    StartSnap = r.StartSnap ?? startSnap,
                    EndSnap = r.EndSnap ?? endSnap,
                    TraversalCount = r.Traversals.Count,
                    Highlights = routeHighlights
                }
            }
        };

        logger.LogInformation("PostGIS routing completed successfully. DistanceMeters={DistanceMeters}", r.DistanceM);

        var wayGuidance = await repo.GetWayGuidanceAsync(edges.Select(edge => edge.WayId).Distinct().ToList(), version.Value, ct).ConfigureAwait(false);
        var edgeById = edges.ToDictionary(edge => edge.Id);

        // Roundabout exits: a junction of the ring counts when a road that is not part of the
        // ring leaves it (not where a road only joins). Only the ring's junctions are asked.
        var ringNodes = r.Traversals
            .Where(t => edgeById.TryGetValue(t.EdgeId, out var ring) && wayGuidance.TryGetValue(ring.WayId, out var g) && g.Roundabout)
            .Select(t => t.Forward ? t.SourceNode : t.TargetNode)
            .Distinct()
            .ToList();
        var exitNodes = new HashSet<long>();
        if (ringNodes.Count > 0)
        {
            var outgoing = await repo.GetOutgoingBatchAsync(ringNodes, version.Value, ct).ConfigureAwait(false);
            var leaving = outgoing.Values.SelectMany(list => list).Select(item => item.Edge.WayId).Distinct().ToList();
            var leavingGuidance = await repo.GetWayGuidanceAsync(leaving, version.Value, ct).ConfigureAwait(false);
            foreach (var (node, list) in outgoing)
            {
                if (list.Any(item => !(leavingGuidance.TryGetValue(item.Edge.WayId, out var g) && g.Roundabout)))
                {
                    exitNodes.Add(node);
                }
            }
        }

        var maneuverDtos = maneuvers.Build(r.Traversals, edges, wayGuidance,
            node => ringNodes.Count == 0 || exitNodes.Contains(node));

        // Speed limits along the route from the ways' maxspeed:hgv / maxspeed (as the phone's packages).
        var speedLimits = ProMapCargo.OfflineRouting.SpeedLimits.Spans(r.Traversals.Select(t =>
                (t.DistanceM, edgeById.TryGetValue(t.EdgeId, out var edge) && wayGuidance.TryGetValue(edge.WayId, out var tags) ? tags.MaxSpeedKmh : 0)))
            .Select(span => new SpeedLimitSpanDto(span.FromMeters, span.Kmh))
            .ToList();

        return new RouteResponse
        {
            Code = "Ok",
            Message = "PostGIS route calculated.",
            Routes = [candidate],
            SelectedRouteIndex = 0,
            IsTruckSafe = true,
            Violations = [],
            Summary = new RouteSummary(r.DistanceM, r.DurationS, (request.DepartureAt ?? DateTimeOffset.UtcNow).AddSeconds(r.DurationS)),
            Diagnostics = new RouteDiagnostics
            {
                Engine = r.Engine,
                UsedFallback = false,
                ExpandedStates = r.ExpandedStates,
                GraphVersion = version,
                FailureReason = r.FailureReason,
                StartSnap = r.StartSnap ?? startSnap,
                EndSnap = r.EndSnap ?? endSnap,
                TraversalCount = r.Traversals.Count,
                Highlights = routeHighlights
            },
            Maneuvers = maneuverDtos,
            SpeedLimits = speedLimits.ToList()
        };
    }
}
