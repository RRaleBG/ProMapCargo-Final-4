using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;

namespace ProMapCargo.Mobile.ViewModels;

// Distances and projections on the route line (pure functions).
public partial class NavigationViewModel
{
    private static double DistanceMeters(GeoPoint a, GeoPoint b)
        => Location.CalculateDistance(a.Lat, a.Lon, b.Lat, b.Lon, DistanceUnits.Kilometers) * 1000;

    /// <summary>
    /// The first run of route segments (from <paramref name="fromSegment"/>) within the match
    /// tolerance of the fix, and within it the closest segment.
    /// </summary>
    private static (int Segment, double Fraction)? MatchSegment(GeoPoint position, IReadOnlyList<GeoPoint> points, int fromSegment)
    {
        var best = -1;
        var bestDistance = double.MaxValue;
        var bestFraction = 0d;
        var lastInside = -1;

        for (var i = fromSegment; i < points.Count - 1; i++)
        {
            var (distance, fraction) = ProjectOntoSegment(position, points[i], points[i + 1]);
            if (distance <= RouteMatchToleranceMeters)
            {
                lastInside = i;
                if (distance < bestDistance)
                {
                    best = i;
                    bestDistance = distance;
                    bestFraction = fraction;
                }
            }
            else if (best >= 0 && i > lastInside + 3)
            {
                break; // left the first matching stretch of the route
            }
        }

        return best >= 0 ? (best, bestFraction) : null;
    }

    private static double CalculateDistanceToPolylineMeters(GeoPoint point, IReadOnlyList<GeoPoint> path)
    {
        var minimum = double.MaxValue;

        for (var i = 0; i < path.Count - 1; i++)
        {
            var segmentDistance = DistancePointToSegmentMeters(point, path[i], path[i + 1]);
            if (segmentDistance < minimum)
            {
                minimum = segmentDistance;
            }
        }

        return minimum;
    }

    private static double DistancePointToSegmentMeters(GeoPoint point, GeoPoint start, GeoPoint end)
        => ProjectOntoSegment(point, start, end).Distance;

    /// <summary>Distance from the point to the segment and the position along it (0..1).</summary>
    private static (double Distance, double Fraction) ProjectOntoSegment(GeoPoint point, GeoPoint start, GeoPoint end)
    {
        var latitudeFactor = 111320d;
        var longitudeFactor = 111320d * Math.Cos(((start.Lat + end.Lat + point.Lat) / 3d) * Math.PI / 180d);

        var px = point.Lon * longitudeFactor;
        var py = point.Lat * latitudeFactor;
        var x1 = start.Lon * longitudeFactor;
        var y1 = start.Lat * latitudeFactor;
        var x2 = end.Lon * longitudeFactor;
        var y2 = end.Lat * latitudeFactor;

        var dx = x2 - x1;
        var dy = y2 - y1;

        if (Math.Abs(dx) < double.Epsilon && Math.Abs(dy) < double.Epsilon)
        {
            return (Math.Sqrt((px - x1) * (px - x1) + (py - y1) * (py - y1)), 0);
        }

        var projection = ((px - x1) * dx + (py - y1) * dy) / (dx * dx + dy * dy);
        projection = Math.Clamp(projection, 0, 1);

        var closestX = x1 + projection * dx;
        var closestY = y1 + projection * dy;

        return (Math.Sqrt((px - closestX) * (px - closestX) + (py - closestY) * (py - closestY)), projection);
    }

    private static bool TryParseCoordinate(string input, out double value)
        => double.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
           || double.TryParse(input, NumberStyles.Float, CultureInfo.CurrentCulture, out value);

    private static bool IsValidLatitude(double value) => value is >= -90 and <= 90;

    private static bool IsValidLongitude(double value) => value is >= -180 and <= 180;

    private static List<GeoPoint> BuildRoutePoints(double startLat, double startLon, double destinationLat, double destinationLon, JsonElement? geometry, IReadOnlyList<RouteManeuver> maneuvers)
    {
        var points = ExtractGeometryPoints(geometry);

        if (points.Count == 0)
        {
            points.Add(new GeoPoint(startLat, startLon));

            foreach (var maneuver in maneuvers)
            {
                points.Add(new GeoPoint(maneuver.Latitude, maneuver.Longitude));
            }

            points.Add(new GeoPoint(destinationLat, destinationLon));
        }

        return NormalizeRoutePoints(points);
    }

    private static List<GeoPoint> ExtractGeometryPoints(JsonElement? geometry)
    {
        if (geometry is null)
        {
            return [];
        }

        var root = geometry.Value;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        if (root.TryGetProperty("geometry", out var featureGeometry) && featureGeometry.ValueKind == JsonValueKind.Object)
        {
            root = featureGeometry;
        }

        if (!root.TryGetProperty("coordinates", out var coordinates) || coordinates.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<GeoPoint>(coordinates.GetArrayLength());

        foreach (var coordinate in coordinates.EnumerateArray())
        {
            if (coordinate.ValueKind != JsonValueKind.Array || coordinate.GetArrayLength() < 2)
            {
                continue;
            }

            if (!coordinate[1].TryGetDouble(out var lat) || !coordinate[0].TryGetDouble(out var lon))
            {
                continue;
            }

            if (!double.IsFinite(lat) || !double.IsFinite(lon))
            {
                continue;
            }

            result.Add(new GeoPoint(lat, lon));
        }

        return result;
    }

    private static List<GeoPoint> NormalizeRoutePoints(List<GeoPoint> points)
    {
        var normalized = new List<GeoPoint>(points.Count);
        GeoPoint? previous = null;

        foreach (var point in points)
        {
            if (previous is not null
                && Math.Abs(previous.Lat - point.Lat) < 0.000001
                && Math.Abs(previous.Lon - point.Lon) < 0.000001)
            {
                continue;
            }

            normalized.Add(point);
            previous = point;
        }

        return normalized;
    }
}
