using ProMapCargo.Api.Models;
using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Api.Routing;

/// <summary>
/// Maneuvers of a PostGIS route: the same rules as the phone's offline router
/// (<see cref="ManeuverPlanner"/>), so a route gives the same guidance from either side:
/// exits announced where the ramp starts, slight/sharp turns and U-turns, junction clusters
/// merged, straight stretches folded into the step before.
/// </summary>
public sealed class ManeuverBuilder
{
    public IReadOnlyList<RouteManeuverDto> Build(IReadOnlyList<RoutedTraversal> traversals, IReadOnlyList<RoadEdge> edges,
        IReadOnlyDictionary<long, WayGuidance>? guidance = null, Func<long, bool>? nodeHasExit = null)
    {
        var map = edges.ToDictionary(x => x.Id);
        var legs = new List<RouteLeg>(traversals.Count);
        (double Lat, double Lon) end = (0, 0);

        foreach (var traversal in traversals)
        {
            if (!map.TryGetValue(traversal.EdgeId, out var edge) || edge.Geometry.Coordinates.Length < 2)
            {
                continue;
            }

            // Edge geometry in travel direction (stored against it when travelled backwards).
            var coordinates = edge.Geometry.Coordinates;
            var points = (traversal.Forward ? coordinates : coordinates.Reverse())
                .Select(c => (c.Y, c.X))
                .ToList();
            // Roundabouts and lanes from the way's tags (edges are stored in the way's direction).
            var tags = guidance is not null && guidance.TryGetValue(edge.WayId, out var found) ? found : null;
            legs.Add(new RouteLeg(points, traversal.DistanceM, edge.Name, edge.Ref, RoadClasses.FromHighway(edge.Highway),
                tags?.Roundabout ?? false,
                traversal.Forward ? tags?.LanesForward : tags?.LanesBackward,
                tags?.Destination,
                StartHasExit: nodeHasExit?.Invoke(traversal.Forward ? traversal.SourceNode : traversal.TargetNode) ?? true));
            end = points[^1];
        }

        if (legs.Count == 0)
        {
            return [];
        }

        return ManeuverPlanner.Plan(legs, end)
            .Select(m => new RouteManeuverDto(
                m.Index,
                m.Type,
                m.Instruction,
                m.DistanceFromPreviousMeters,
                m.DistanceFromStartMeters,
                m.Latitude,
                m.Longitude,
                m.RoadName,
                m.RoadRef,
                m.RoundaboutExit)
            {
                Lanes = m.Lanes,
                Destination = m.Destination,
            })
            .ToList();
    }
}
