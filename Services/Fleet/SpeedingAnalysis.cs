namespace ProMapCargo.Api.Services.Fleet;

public sealed record SpeedPoint(DateTimeOffset At, double? SpeedKmh, double Lat, double Lon);

public sealed record SpeedingEpisode(DateTimeOffset Start, DateTimeOffset End, double MaxKmh, double Lat, double Lon)
{
    public TimeSpan Duration => End - Start;
}

/// <summary>
/// Speeding from the vehicle's positions (W9): faster than the vehicle's own limit (the truck's
/// 80/90 km/h) plus a tolerance for at least a minute, between points no more than 3 minutes
/// apart. Road limits are not used here (they need the road under every point).
/// </summary>
public static class SpeedingAnalysis
{
    public const double ToleranceKmh = 5;
    public static readonly TimeSpan MinDuration = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(3);

    public static IReadOnlyList<SpeedingEpisode> Episodes(IEnumerable<SpeedPoint> points, double limitKmh)
    {
        var found = new List<SpeedingEpisode>();
        SpeedPoint? start = null, previous = null;
        var max = 0d;

        void Close(SpeedPoint end)
        {
            if (start is not null && end.At - start.At >= MinDuration)
            {
                found.Add(new SpeedingEpisode(start.At, end.At, max, start.Lat, start.Lon));
            }

            start = null;
            max = 0;
        }

        foreach (var point in points.OrderBy(x => x.At))
        {
            var over = point.SpeedKmh > limitKmh + ToleranceKmh;
            if (start is not null && previous is not null && (point.At - previous.At > MaxGap || !over))
            {
                Close(previous);
            }

            if (over)
            {
                start ??= point;
                max = Math.Max(max, point.SpeedKmh!.Value);
            }

            previous = point;
        }

        if (previous is not null)
        {
            Close(previous);
        }

        return found;
    }
}
