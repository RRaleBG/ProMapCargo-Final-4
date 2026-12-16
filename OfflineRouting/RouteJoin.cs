namespace ProMapCargo.OfflineRouting;

/// <summary>
/// A route across two offline packages (no installed package covers both ends): the first
/// package routes to a gateway in the area both packages cover, the second from there on, and
/// the two are joined into one route (geometry, maneuvers, limits, distances in order).
/// </summary>
public static class RouteJoin
{
    /// <summary>
    /// Points every ~1 km along the straight line start-destination inside both boxes, from the
    /// start's side to the destination's: the gateway is the last of them that lies on a road of
    /// both packages (the caller checks that with each package's snap).
    /// </summary>
    public static IReadOnlyList<(double Lat, double Lon)> GatewayCandidates(
        (double Lat, double Lon) start, (double Lat, double Lon) end,
        (double MinLat, double MinLon, double MaxLat, double MaxLon) a,
        (double MinLat, double MinLon, double MaxLat, double MaxLon) b)
    {
        var box = (MinLat: Math.Max(a.MinLat, b.MinLat), MinLon: Math.Max(a.MinLon, b.MinLon), MaxLat: Math.Min(a.MaxLat, b.MaxLat), MaxLon: Math.Min(a.MaxLon, b.MaxLon));
        if (box.MinLat >= box.MaxLat || box.MinLon >= box.MaxLon)
        {
            return [];
        }

        var km = Math.Sqrt(Math.Pow((end.Lat - start.Lat) * 111, 2) + Math.Pow((end.Lon - start.Lon) * 111 * Math.Cos(start.Lat * Math.PI / 180), 2));
        var steps = Math.Clamp((int)km, 50, 3000);
        var found = new List<(double, double)>();
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (double)steps;
            var lat = start.Lat + (end.Lat - start.Lat) * t;
            var lon = start.Lon + (end.Lon - start.Lon) * t;
            if (lat >= box.MinLat && lat <= box.MaxLat && lon >= box.MinLon && lon <= box.MaxLon)
            {
                found.Add((lat, lon));
            }
        }

        return found;
    }

    /// <summary>The two legs as one route: the first leg's arrival and the second's departure are left out.</summary>
    public static OfflineRoute Join(OfflineRoute first, OfflineRoute second)
    {
        var offset = first.DistanceMeters;
        var maneuvers = first.Maneuvers.Where(m => m.Type != "arrive").ToList();
        foreach (var m in second.Maneuvers.Where(m => m.Type != "depart"))
        {
            maneuvers.Add(m with { Index = maneuvers.Count, DistanceFromStartMeters = m.DistanceFromStartMeters + offset });
        }

        return new OfflineRoute(
            first.DistanceMeters + second.DistanceMeters,
            first.DurationSeconds + second.DurationSeconds,
            first.Points.Concat(second.Points.Skip(1)).ToList(),
            maneuvers,
            first.StartSnap,
            second.EndSnap,
            first.SettledNodes + second.SettledNodes,
            first.Violations.Concat(second.Violations).ToList())
        {
            SpeedLimits = first.SpeedLimits.Concat(second.SpeedLimits.Select(s => s with { FromMeters = s.FromMeters + offset })).ToList(),
        };
    }
}
