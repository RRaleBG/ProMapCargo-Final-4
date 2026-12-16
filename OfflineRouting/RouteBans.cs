namespace ProMapCargo.OfflineRouting;

/// <summary>A stretch of a route inside one country, in seconds from the departure.</summary>
public sealed record CountryLeg(string CountryCode, double FromSeconds, double ToSeconds);

/// <summary>A truck ban of a country, in UTC; Label is what the driver reads ("sub 07:00–22:00").</summary>
public sealed record BanWindow(string CountryCode, string CountryName, DateTimeOffset StartUtc, DateTimeOffset EndUtc, string Label);

/// <summary>The truck is in a country while a ban there is in force.</summary>
public sealed record BanOnRoute(BanWindow Ban, DateTimeOffset EnterAt, DateTimeOffset LeaveAt);

/// <summary>
/// Truck bans on a route: which countries the route crosses and when (from the distance along
/// the route and its total time, so at the route's average speed), and which bans fall into
/// those hours. Shared by the phone (offline) and the server.
/// </summary>
public static class RouteBans
{
    // Country lookups every ~2 km: a border is not missed and a 30k-point route stays cheap.
    private const double SampleMeters = 2000;

    public static IReadOnlyList<CountryLeg> Legs(IReadOnlyList<(double Lat, double Lon)> points, double totalSeconds)
    {
        if (points.Count < 2 || totalSeconds <= 0)
        {
            return [];
        }

        var cumulative = new double[points.Count];
        for (var i = 1; i < points.Count; i++)
        {
            cumulative[i] = cumulative[i - 1] + Meters(points[i - 1], points[i]);
        }

        var total = cumulative[^1];
        if (total <= 0)
        {
            return [];
        }

        var legs = new List<CountryLeg>();
        string? country = null;
        var start = 0d;
        var nextSample = 0d;
        for (var i = 0; i < points.Count; i++)
        {
            if (cumulative[i] < nextSample && i != points.Count - 1)
            {
                continue;
            }

            nextSample = cumulative[i] + SampleMeters;
            // Outside the known countries (sea, a gap in the shapes): the leg goes on.
            var code = Countries.CodeAt(points[i].Lat, points[i].Lon) ?? country;
            var at = totalSeconds * cumulative[i] / total;
            if (code != country)
            {
                if (country is not null)
                {
                    legs.Add(new CountryLeg(country, start, at));
                }

                country = code;
                start = at;
            }
        }

        if (country is not null)
        {
            legs.Add(new CountryLeg(country, start, totalSeconds));
        }

        return legs;
    }

    /// <summary>The bans the truck drives into, in the order it meets them.</summary>
    public static IReadOnlyList<BanOnRoute> Find(IReadOnlyList<CountryLeg> legs, DateTimeOffset departure, IEnumerable<BanWindow> bans)
    {
        var all = bans.ToList();
        var found = new List<BanOnRoute>();
        foreach (var leg in legs)
        {
            var enter = departure.AddSeconds(leg.FromSeconds);
            var leave = departure.AddSeconds(leg.ToSeconds);
            found.AddRange(all
                .Where(b => string.Equals(b.CountryCode, leg.CountryCode, StringComparison.OrdinalIgnoreCase) && b.StartUtc < leave && b.EndUtc > enter)
                .Select(b => new BanOnRoute(b, enter, leave)));
        }

        return found.OrderBy(x => x.EnterAt).ThenBy(x => x.Ban.StartUtc).ToList();
    }

    /// <summary>
    /// The parts of the route driven while a ban is in force, as shares of its length (0 to 1):
    /// in a country from the border, or from the place where the ban starts on the way through.
    /// </summary>
    public static IReadOnlyList<(double From, double To)> Stretches(IEnumerable<BanOnRoute> bans, DateTimeOffset departure, double totalSeconds)
        => bans
            .Select(b => (
                From: ((b.Ban.StartUtc > b.EnterAt ? b.Ban.StartUtc : b.EnterAt) - departure).TotalSeconds / totalSeconds,
                To: ((b.Ban.EndUtc < b.LeaveAt ? b.Ban.EndUtc : b.LeaveAt) - departure).TotalSeconds / totalSeconds))
            .Where(s => s.To > s.From)
            .ToList();

    internal static double Meters((double Lat, double Lon) a, (double Lat, double Lon) b)
    {
        const double R = 6371000;
        var dLat = (b.Lat - a.Lat) * Math.PI / 180;
        var dLon = (b.Lon - a.Lon) * Math.PI / 180;
        var h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(a.Lat * Math.PI / 180) * Math.Cos(b.Lat * Math.PI / 180) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Asin(Math.Sqrt(h));
    }
}
