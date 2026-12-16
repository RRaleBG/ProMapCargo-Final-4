using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Geo;

namespace ProMapCargo.Api.Services.Transport;

public sealed record StopPoint(double Latitude, double Longitude, TransportStopType Type);

public sealed record StopOrderRequest(List<StopPoint> Stops);

/// <summary>
/// Suggested order of the stops. Order holds indexes into the request's stops. Estimated: some legs
/// are straight-line estimates (a stop outside the server's road network, or OSRM unavailable).
/// </summary>
public sealed record StopOrderSuggestion(
    int[] Order,
    double DistanceMeters,
    double DurationSeconds,
    double OriginalDistanceMeters,
    double OriginalDurationSeconds,
    bool Estimated,
    string Message);

/// <summary>
/// Multi-stop orders: the quickest order to drive the stops in (by road time from our OSRM),
/// keeping loading before waypoints before unloading as the order form saves them. Nothing is
/// saved here; the dispatcher sees the new order on the form and saves it.
/// </summary>
public sealed class StopOrderService(IRoutingService osrm, ILogger<StopOrderService> logger)
{
    /// <summary>OSRM moved the point further than this to reach a road: outside the server's coverage.</summary>
    public const double MaxSnapMeters = 2_000;

    /// <summary>Straight line to road distance, and the truck speed used for estimated legs.</summary>
    public const double DetourFactor = 1.3;
    public const double EstimateSpeedKmh = 65;

    public async Task<StopOrderSuggestion> SuggestAsync(StopOrderRequest request, CancellationToken ct)
    {
        var stops = request.Stops ?? [];
        if (stops.Count < 3)
        {
            throw new ArgumentException("Za optimizaciju redosleda potrebne su najmanje tri tačke.");
        }

        if (stops.Count > StopOrderOptimizer.MaxStops)
        {
            throw new ArgumentException($"Optimizacija radi do {StopOrderOptimizer.MaxStops} tačaka.");
        }

        if (stops.Any(s => s.Latitude is < -90 or > 90 || s.Longitude is < -180 or > 180 || s.Latitude == 0 && s.Longitude == 0))
        {
            throw new ArgumentException("Svaka tačka mora imati lokaciju iz pretrage.");
        }

        OsrmTable? table = null;
        try
        {
            table = await osrm.TableAsync(stops.Select(s => (s.Latitude, s.Longitude)).ToList(), ct);
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(e, "OSRM table unavailable; stop order from straight-line estimates.");
        }

        var (distance, duration, estimated) = Legs(stops, table);
        var groups = stops.Select(s => Group(s.Type)).ToList();
        var order = StopOrderOptimizer.Solve(groups, duration)
            ?? throw new InvalidOperationException("Za ove tačke nije pronađen redosled kojim se mogu obići.");

        var original = Enumerable.Range(0, stops.Count).OrderBy(i => groups[i]).ToArray();
        var suggestion = new StopOrderSuggestion(
            order,
            StopOrderOptimizer.Cost(order, distance),
            StopOrderOptimizer.Cost(order, duration),
            StopOrderOptimizer.Cost(original, distance),
            StopOrderOptimizer.Cost(original, duration),
            estimated,
            "");

        return suggestion with { Message = Describe(suggestion, original) };
    }

    /// <summary>Loading first, waypoints (border, rest, fuel...) in between, unloading last.</summary>
    public static int Group(TransportStopType type) => type switch
    {
        TransportStopType.Loading or TransportStopType.LoadingAndUnloading => 0,
        TransportStopType.Unloading => 2,
        _ => 1,
    };

    /// <summary>Road legs from OSRM where both ends are on its network, straight-line estimates elsewhere.</summary>
    public static (double[,] Distance, double[,] Duration, bool Estimated) Legs(IReadOnlyList<StopPoint> stops, OsrmTable? table)
    {
        var n = stops.Count;
        var distance = new double[n, n];
        var duration = new double[n, n];
        var estimated = false;
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++)
            {
                if (i == j)
                {
                    continue;
                }

                var onNetwork = table is not null
                    && table.SnapMeters.Length == n && table.SnapMeters[i] <= MaxSnapMeters && table.SnapMeters[j] <= MaxSnapMeters;
                var d = onNetwork ? table!.Distances.ElementAtOrDefault(i)?.ElementAtOrDefault(j) : null;
                var t = onNetwork ? table!.Durations.ElementAtOrDefault(i)?.ElementAtOrDefault(j) : null;
                if (d is { } dm && t is { } ts)
                {
                    distance[i, j] = dm;
                    duration[i, j] = ts;
                    continue;
                }

                estimated = true;
                var line = Haversine(stops[i], stops[j]) * DetourFactor;
                distance[i, j] = line;
                duration[i, j] = line / (EstimateSpeedKmh / 3.6);
            }
        }

        return (distance, duration, estimated);
    }

    private static string Describe(StopOrderSuggestion s, int[] original)
    {
        var note = s.Estimated ? " Deo rastojanja je procena vazdušnom linijom (tačka van mreže servera)." : "";
        if (s.Order.SequenceEqual(original) || s.OriginalDurationSeconds - s.DurationSeconds < 60)
        {
            return "Trenutni redosled je već najbolji." + note;
        }

        var km = (s.OriginalDistanceMeters - s.DistanceMeters) / 1000;
        var minutes = (s.OriginalDurationSeconds - s.DurationSeconds) / 60;
        return $"Novi redosled je kraći za {km:0.#} km i oko {minutes:0} min vožnje. Proverite ga i sačuvajte nalog." + note;
    }

    private static double Haversine(StopPoint a, StopPoint b)
    {
        const double R = 6_371_000;
        var dLat = (b.Latitude - a.Latitude) * Math.PI / 180;
        var dLon = (b.Longitude - a.Longitude) * Math.PI / 180;
        var h = Math.Pow(Math.Sin(dLat / 2), 2)
            + Math.Cos(a.Latitude * Math.PI / 180) * Math.Cos(b.Latitude * Math.PI / 180) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * R * Math.Asin(Math.Sqrt(h));
    }
}
