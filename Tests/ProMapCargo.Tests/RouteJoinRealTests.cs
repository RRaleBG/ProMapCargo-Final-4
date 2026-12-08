using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Tests;

/// <summary>Across two real packages from wwwroot/offline-bundles (skipped when they are not on this PC).</summary>
public class RouteJoinRealTests
{
    private static string? Bundle(string name)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "ProMapCargo.sln"))) dir = Path.GetDirectoryName(dir);
        var path = dir is null ? null : Path.Combine(dir, "wwwroot", "offline-bundles", name + ".graphbundle");
        return path is not null && File.Exists(path) ? path : null;
    }

    [Fact]
    public void Zagreb_to_Vienna_through_Zapadni_Balkan_and_Central_Europe()
    {
        // Both have Slovenia: the gateway is on a Slovenian road.
        if (Bundle("zapadni-balkan") is not { } balkan || Bundle("srednja-evropa") is not { } central)
        {
            return; // packages are not in git
        }

        // Zagreb -> Vienna: Zapadni Balkan covers Zagreb, Srednja Evropa Vienna, both Slovenia.
        (double Lat, double Lon) zagreb = (45.8150, 15.9819), vienna = (48.2082, 16.3738);
        GraphBundle a, b;
        using (var s = File.OpenRead(balkan)) a = GraphBundle.Read(s);
        using (var s = File.OpenRead(central)) b = GraphBundle.Read(s);

        var routerA = new OfflineRouter(a);
        var routerB = new OfflineRouter(b);
        var candidates = RouteJoin.GatewayCandidates(zagreb, vienna, (a.MinLat, a.MinLon, a.MaxLat, a.MaxLon), (b.MinLat, b.MinLon, b.MaxLat, b.MaxLon));
        var index = Enumerable.Range(0, candidates.Count).LastOrDefault(i =>
            routerA.Snap(candidates[i].Lat, candidates[i].Lon) is { DistanceMeters: <= 200 } && routerB.Snap(candidates[i].Lat, candidates[i].Lon) is { DistanceMeters: <= 200 }, -1);
        Assert.True(index >= 0, "no point on a road of both packages");
        (double Lat, double Lon)? gateway = candidates[index];

        var leg1 = routerA.Route(zagreb.Lat, zagreb.Lon, gateway!.Value.Lat, gateway.Value.Lon, new TruckDimensions(4, 2.55, 16.5, 40));
        Assert.NotNull(leg1);
        var (endLat, endLon) = leg1!.Points[^1];
        var leg2 = routerB.Route(endLat, endLon, vienna.Lat, vienna.Lon, new TruckDimensions(4, 2.55, 16.5, 40));
        Assert.NotNull(leg2);

        var route = RouteJoin.Join(leg1, leg2!);
        Console.WriteLine($"gateway {gateway.Value.Lat:0.000},{gateway.Value.Lon:0.000}; {route.DistanceMeters / 1000:0} km, {route.DurationSeconds / 3600:0.0} h, {route.Maneuvers.Count} maneuvers");
        Assert.InRange(route.DistanceMeters / 1000, 330, 520); // Zagreb - Beč ~370 km by road
    }
}
