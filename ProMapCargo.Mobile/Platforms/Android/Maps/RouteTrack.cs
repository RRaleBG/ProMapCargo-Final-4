namespace ProMapCargo.Mobile.Maps;

/// <summary>
/// The driven route as a line with distances: where a GPS fix sits on it, the point and the
/// road's direction at a distance. The same calculations as in navigation.js (mobile mode),
/// with lookups by binary search because they run on every frame.
/// </summary>
public sealed class RouteTrack
{
    private const double MetersPerDegree = 111320;

    private readonly (double Lat, double Lon)[] points;
    private readonly double[] cumulative;
    private int lastIndex = -1;

    public RouteTrack(IEnumerable<(double Lat, double Lon)> line)
    {
        points = line.ToArray();
        cumulative = new double[points.Length];
        for (var i = 1; i < points.Length; i++)
        {
            cumulative[i] = cumulative[i - 1] + Meters(points[i - 1], points[i]);
        }
    }

    public readonly record struct Place(double Distance, double Lat, double Lon, double OffsetMeters);

    public IReadOnlyList<(double Lat, double Lon)> Points => points;

    public bool IsEmpty => points.Length < 2;

    public double Length => IsEmpty ? 0 : cumulative[^1];

    /// <summary>
    /// The nearest place on the route. Searched near the last one first: cheap, and the truck
    /// does not jump to another pass of a route that crosses itself.
    /// </summary>
    public Place? Locate(double lat, double lon)
    {
        if (IsEmpty)
        {
            return null;
        }

        var best = lastIndex >= 0 ? Search(lat, lon, lastIndex - 20, lastIndex + 200) : null;
        if (best is null || best.Value.Place.OffsetMeters > 40)
        {
            best = Search(lat, lon, 0, points.Length);
        }

        lastIndex = best!.Value.Index;
        return best.Value.Place;
    }

    /// <summary>
    /// Where a place further on lies (a turn); null when it is not on the route. Does not move
    /// the truck's place, from which <see cref="Locate"/> searches.
    /// </summary>
    public double? DistanceOf(double lat, double lon, double from)
    {
        if (IsEmpty)
        {
            return null;
        }

        var start = SegmentAt(Math.Clamp(from, 0, Length)).From;
        foreach (var (first, last) in new[] { (start, start + 2000), (0, points.Length) })
        {
            if (Search(lat, lon, first, last) is { Place.OffsetMeters: <= 60 } found)
            {
                return found.Place.Distance;
            }
        }

        return null;
    }

    public (double Lat, double Lon) PointAt(double distance)
    {
        var (from, to) = SegmentAt(distance);
        var span = cumulative[to] - cumulative[from];
        var t = span > 0 ? Math.Clamp((distance - cumulative[from]) / span, 0, 1) : 0;
        return (points[from].Lat + (points[to].Lat - points[from].Lat) * t,
                points[from].Lon + (points[to].Lon - points[from].Lon) * t);
    }

    /// <summary>The line between two distances, with its exact ends; empty when nothing is left of it.</summary>
    public IReadOnlyList<(double Lat, double Lon)> Slice(double from, double to)
    {
        from = Math.Max(0, from);
        to = Math.Min(Length, to);
        if (IsEmpty || to - from < 0.01)
        {
            return [];
        }

        var line = new List<(double Lat, double Lon)> { PointAt(from) };
        for (var i = SegmentAt(from).To; i < points.Length && cumulative[i] < to; i++)
        {
            if (cumulative[i] > from)
            {
                line.Add(points[i]);
            }
        }

        line.Add(PointAt(to));
        return line;
    }

    /// <summary>The road's direction from a place to <paramref name="aheadMeters"/> further; null at the end.</summary>
    public double? BearingAt(double distance, double aheadMeters)
    {
        if (IsEmpty)
        {
            return null;
        }

        var from = PointAt(Math.Clamp(distance, 0, Length));
        var to = PointAt(Math.Clamp(distance + aheadMeters, 0, Length));
        return Meters(from, to) < 1 ? null : Bearing(from, to);
    }

    /// <summary>The direction in which the route reaches a place.</summary>
    public double? BearingInto(double distance, double beforeMeters)
        => BearingAt(Math.Max(0, distance - beforeMeters), Math.Min(distance, beforeMeters));

    public static double Meters((double Lat, double Lon) a, (double Lat, double Lon) b)
    {
        var dLat = Radians(b.Lat - a.Lat);
        var dLon = Radians(b.Lon - a.Lon);
        var h = Math.Pow(Math.Sin(dLat / 2), 2) +
                Math.Cos(Radians(a.Lat)) * Math.Cos(Radians(b.Lat)) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * 6371000 * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    public static double Bearing((double Lat, double Lon) a, (double Lat, double Lon) b)
    {
        var dLon = Radians(b.Lon - a.Lon);
        var y = Math.Sin(dLon) * Math.Cos(Radians(b.Lat));
        var x = Math.Cos(Radians(a.Lat)) * Math.Sin(Radians(b.Lat)) -
                Math.Sin(Radians(a.Lat)) * Math.Cos(Radians(b.Lat)) * Math.Cos(dLon);
        return (Math.Atan2(y, x) * 180 / Math.PI + 360) % 360;
    }

    /// <summary>The shorter way from one direction to another, -180 to 180.</summary>
    public static double Turn(double from, double to) => ((to - from) % 360 + 540) % 360 - 180;

    private (int From, int To) SegmentAt(double distance)
    {
        var lo = 0;
        var hi = points.Length - 1;
        while (lo < hi - 1)
        {
            var mid = (lo + hi) / 2;
            if (cumulative[mid] <= distance)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return (lo, hi);
    }

    private (int Index, Place Place)? Search(double lat, double lon, int from, int to)
    {
        var k = Math.Cos(Radians(lat));
        var bestDistance = double.MaxValue;
        var bestIndex = -1;
        var bestT = 0d;
        for (var i = Math.Max(0, from); i < Math.Min(points.Length - 1, to); i++)
        {
            var a = points[i];
            var bx = (points[i + 1].Lon - a.Lon) * k;
            var by = points[i + 1].Lat - a.Lat;
            var px = (lon - a.Lon) * k;
            var py = lat - a.Lat;
            var length = bx * bx + by * by;
            var t = length == 0 ? 0 : Math.Clamp((px * bx + py * by) / length, 0, 1);
            var d = (px - bx * t) * (px - bx * t) + (py - by * t) * (py - by * t);
            if (d < bestDistance)
            {
                (bestDistance, bestIndex, bestT) = (d, i, t);
            }
        }

        if (bestIndex < 0)
        {
            return null;
        }

        var start = points[bestIndex];
        var end = points[bestIndex + 1];
        return (bestIndex, new Place(
            cumulative[bestIndex] + (cumulative[bestIndex + 1] - cumulative[bestIndex]) * bestT,
            start.Lat + (end.Lat - start.Lat) * bestT,
            start.Lon + (end.Lon - start.Lon) * bestT,
            Math.Sqrt(bestDistance) * MetersPerDegree));
    }

    private static double Radians(double degrees) => degrees * Math.PI / 180;
}
