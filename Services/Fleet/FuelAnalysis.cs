namespace ProMapCargo.Api.Services.Fleet;

public sealed record FuelPoint(DateTimeOffset At, decimal? FuelLiters, decimal? OdometerKm, double? SpeedKmh);

public sealed record FuelEvent(DateTimeOffset At, decimal Liters, decimal? OdometerKm);

public sealed record FuelSummary(
    decimal? CurrentLiters,
    decimal? DrivenKm,
    decimal? UsedLiters,
    decimal? LitersPer100Km,
    IReadOnlyList<FuelEvent> Refuels,
    IReadOnlyList<FuelEvent> Drops);

/// <summary>
/// What the iTrack fuel samples (vehicle_fuel_samples) say about a period:
/// - refuel: the level rises by at least <see cref="RefuelLiters"/> within
///   <see cref="RefuelSpan"/> (a fill-up spreads over several samples);
/// - drop: fuel gone while the vehicle stands (odometer does not move) by at least
///   <see cref="DropLiters"/>, read after the level settled (the higher of the last two samples),
///   so a sloshing tank after a stop does not count;
/// - consumption: level at the start - level at the end + refuels - drops, per 100 km of the
///   FMS odometer, only when at least <see cref="MinKmForConsumption"/> were driven.
/// </summary>
public static class FuelAnalysis
{
    public const decimal RefuelLiters = 15m;
    public const decimal DropLiters = 10m;
    public const decimal MinKmForConsumption = 50m;
    public static readonly TimeSpan RefuelSpan = TimeSpan.FromMinutes(30);

    // Below this the odometer has not moved (FMS reports tenths of a km).
    private const decimal StandingKm = 0.5m;

    public static FuelSummary Analyze(IReadOnlyList<FuelPoint> samples)
    {
        var points = samples.Where(x => x.FuelLiters is not null).OrderBy(x => x.At).ToList();
        if (points.Count == 0)
        {
            return new FuelSummary(null, null, null, null, [], []);
        }

        var refuels = Refuels(points);
        var drops = Drops(points);

        var odometers = points.Where(x => x.OdometerKm is > 0).ToList();
        decimal? driven = odometers.Count > 1 ? Math.Max(0, odometers[^1].OdometerKm!.Value - odometers[0].OdometerKm!.Value) : null;
        var used = points[0].FuelLiters!.Value - points[^1].FuelLiters!.Value + refuels.Sum(x => x.Liters) - drops.Sum(x => x.Liters);
        decimal? per100 = driven >= MinKmForConsumption && used > 0 ? Math.Round(used / driven.Value * 100m, 1) : null;

        return new FuelSummary(points[^1].FuelLiters, driven, used > 0 ? Math.Round(used, 1) : null, per100, refuels, drops);
    }

    private static List<FuelEvent> Refuels(List<FuelPoint> points)
    {
        var found = new List<FuelEvent>();
        var i = 0;
        while (i < points.Count - 1)
        {
            // A run of rising samples (noise of 1 L down is allowed) close to each other.
            var start = i;
            var j = i;
            while (j + 1 < points.Count &&
                   points[j + 1].At - points[start].At <= RefuelSpan &&
                   points[j + 1].FuelLiters!.Value >= points[j].FuelLiters!.Value - 1m)
            {
                j++;
            }

            var rise = points[j].FuelLiters!.Value - points[start].FuelLiters!.Value;
            if (j > start && rise >= RefuelLiters)
            {
                found.Add(new FuelEvent(points[j].At, Math.Round(rise, 1), points[j].OdometerKm ?? points[start].OdometerKm));
                i = j;
            }
            else
            {
                i++;
            }
        }

        return found;
    }

    private static List<FuelEvent> Drops(List<FuelPoint> points)
    {
        var found = new List<FuelEvent>();
        var i = 0;
        while (i < points.Count)
        {
            // A standing stretch: the odometer (or, without one, the speed) does not move.
            var j = i;
            while (j + 1 < points.Count && Standing(points[i], points[j + 1]))
            {
                j++;
            }

            if (j - i >= 2)
            {
                var stretch = points.GetRange(i, j - i + 1);
                // After a fill-up in the stretch, count from the full tank.
                var from = stretch.Select((p, k) => (p, k)).Aggregate(0, (best, x) =>
                    x.k > 0 && x.p.FuelLiters!.Value - stretch[x.k - 1].FuelLiters!.Value >= RefuelLiters / 3 ? x.k : best);
                var startLevel = stretch[from].FuelLiters!.Value;
                var endLevel = Math.Max(stretch[^1].FuelLiters!.Value, stretch[^2].FuelLiters!.Value);
                if (stretch.Count - from >= 3 && startLevel - endLevel >= DropLiters)
                {
                    found.Add(new FuelEvent(stretch[^1].At, Math.Round(startLevel - endLevel, 1), stretch[^1].OdometerKm));
                }
            }

            i = j + 1;
        }

        return found;
    }

    private static bool Standing(FuelPoint start, FuelPoint next)
        => start.OdometerKm is { } a && next.OdometerKm is { } b
            ? Math.Abs(b - a) < StandingKm
            : next.SpeedKmh is < 3;
}
