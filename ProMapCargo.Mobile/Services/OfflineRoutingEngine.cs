using System.Collections.Concurrent;
using System.Text.Json;
using ProMapCargo.Mobile.Models;
using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Mobile.Services;

/// <summary>
/// Routing and place search on the phone, from the installed offline packages (one per
/// region: graph + places). For a route the smallest installed package that covers both
/// ends is used (e.g. Srbija before Koridor 10); one graph is kept in memory at a time.
/// Search covers all installed packages. Answers in the same shapes as the server.
/// </summary>
public sealed class OfflineRoutingEngine(OfflineRoutingBundleService bundles)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    // Read by the background preload, search-as-you-type and routing at the same time.
    private readonly ConcurrentDictionary<string, GraphBundle.Header?> headers = new();
    private readonly ConcurrentDictionary<string, PlaceIndex> placeIndexes = new();
    private readonly SemaphoreSlim placeGate = new(1, 1);
    private readonly SemaphoreSlim alongGate = new(1, 1);
    // The places of the route shown now: the map and the "Duž rute" list ask for the same ones.
    private (string Route, List<PlaceAlongRoute> Places)? along;
    private OfflineRouter? router;
    private string? loadedKey;

    /// <summary>The default truck the package is built for (dashboard "Profil kamiona").</summary>
    public static readonly TruckDimensions DefaultTruck = new(4.0, 2.55, 16.5, 40);

    /// <summary>Why offline routing could not be used (old format, no covering package), or null.</summary>
    public string? LoadProblem { get; private set; }

    /// <summary>How long reading the last package took on this phone (diagnostics).</summary>
    public long LastLoadMilliseconds { get; private set; }

    // Closes the mapped package file of the loaded graph (with the gate held).
    private void Release()
    {
        router?.Graph.Dispose();
        router = null;
        loadedKey = null;
    }

    /// <summary>Forgets the loaded graph (after a package was deleted or replaced).</summary>
    public async Task UnloadAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Release();
            headers.Clear();
            placeIndexes.Clear();
            along = null;
            LoadProblem = null;
        }
        finally
        {
            gate.Release();
        }
    }

    private sealed record Candidate(InstalledOfflineRoutingBundle Bundle, GraphBundle.Header Header, string Key);

    private async Task<List<Candidate>> InstalledAsync(CancellationToken cancellationToken)
    {
        var manifest = await bundles.GetInstalledManifestAsync(cancellationToken).ConfigureAwait(false);
        var result = new List<Candidate>();
        foreach (var bundle in manifest.Bundles.Where(b => File.Exists(b.GraphLocalPath) && File.Exists(b.PlacesLocalPath)))
        {
            // A reinstalled package keeps its path, so the version is part of the key.
            var key = $"{bundle.GraphLocalPath}|{bundle.Version}";
            if (!headers.TryGetValue(key, out var header))
            {
                try
                {
                    await using var stream = File.OpenRead(bundle.GraphLocalPath);
                    header = GraphBundle.ReadHeader(stream);
                }
                catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or IOException)
                {
                    header = null;
                    LoadProblem = $"Offline paket „{bundle.DisplayName}“ treba ažurirati (Offline mape → Regioni).";
                }

                headers[key] = header;
            }

            if (header is not null)
            {
                result.Add(new Candidate(bundle, header, key));
            }
        }

        return result;
    }

    /// <summary>
    /// True when a usable package is installed; loads the one covering <paramref name="near"/>
    /// (or the first) in the background so a later route does not wait for it.
    /// </summary>
    public async Task<bool> EnsureLoadedAsync(GeoPoint? near = null, CancellationToken cancellationToken = default)
    {
        var installed = await InstalledAsync(cancellationToken).ConfigureAwait(false);
        if (installed.Count == 0)
        {
            return false;
        }

        var pick = near is null
            ? installed[0]
            : installed.Where(c => c.Header.Contains(near.Lat, near.Lon)).MinBy(c => c.Header.Area) ?? installed[0];
        return await LoadAsync(pick, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> LoadAsync(Candidate candidate, CancellationToken cancellationToken)
    {
        if (router is not null && loadedKey == candidate.Key)
        {
            return true;
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await LoadUnderGateAsync(candidate, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    // Called with the gate held.
    private async Task<bool> LoadUnderGateAsync(Candidate candidate, CancellationToken cancellationToken)
    {
        if (router is not null && loadedKey == candidate.Key)
        {
            return true;
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            // Free the previous graph first: two large graphs may not fit together.
            Release();

            // The package is mapped into memory (GraphBundle.Map): the system pages in only what a
            // route touches. On the heap stay the names and the search state, about a fifth of the
            // file (Srbija bez polukružnog: 48 MB of 288 MB). The check keeps a 2 GB tablet safe.
            var needed = (long)(new FileInfo(candidate.Bundle.GraphLocalPath).Length * 0.3);
            if (!DeviceMemory.CanTake(needed))
            {
                LoadProblem = $"Uređaj nema dovoljno memorije za offline rute regiona „{candidate.Bundle.DisplayName}“ (treba oko {needed / 1024 / 1024} MB). " +
                              "Rute se računaju na serveru dok ima veze; za rad bez interneta instalirajte manji region.";
                return false;
            }
            router = await Task.Run(() => new OfflineRouter(GraphBundle.Map(candidate.Bundle.GraphLocalPath)), cancellationToken).ConfigureAwait(false);
            loadedKey = candidate.Key;
            LoadProblem = null;
        }
        catch (OutOfMemoryException)
        {
            LoadProblem = $"Offline paket „{candidate.Bundle.DisplayName}“ je prevelik za memoriju telefona. Instalirajte manji region.";
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Older package format or a broken download: route online only and
            // tell the driver to update the package instead of failing later.
            LoadProblem = $"Offline paket „{candidate.Bundle.DisplayName}“ treba ažurirati (Offline mape → Regioni): {ex.Message}";
            return false;
        }

        LastLoadMilliseconds = watch.ElapsedMilliseconds;
        System.Diagnostics.Debug.WriteLine($"Offline package {candidate.Header.Name} loaded in {LastLoadMilliseconds} ms");
        return true;
    }

    /// <param name="startHeading">The truck's direction of travel when the route starts where it is (no U-turn at the start).</param>
    public async Task<RouteResponse?> RouteAsync(GeoPoint start, GeoPoint destination, CancellationToken cancellationToken = default, TruckDimensions? truck = null, double? startHeading = null)
    {
        LoadProblem = null;
        var installed = await InstalledAsync(cancellationToken).ConfigureAwait(false);
        if (installed.Count == 0)
        {
            return null;
        }

        // Smallest package that covers both ends; a route never crosses packages.
        var covering = installed
            .Where(c => c.Header.Contains(start.Lat, start.Lon) && c.Header.Contains(destination.Lat, destination.Lon))
            .OrderBy(c => c.Header.Area)
            .ToList();
        if (covering.Count == 0)
        {
            // Across two packages that overlap (e.g. Zapadni Balkan + Koridor Zapad).
            if (await RouteAcrossAsync(installed, start, destination, truck, startHeading, cancellationToken).ConfigureAwait(false) is { } across)
            {
                return across;
            }

            LoadProblem = await MissingRegionTextAsync(start, destination, cancellationToken).ConfigureAwait(false);
            return null;
        }

        foreach (var candidate in covering)
        {
            // Load and route under one hold of the gate: between the two, a background
            // preload could swap in another region's graph or an unload could clear it.
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (!await LoadUnderGateAsync(candidate, cancellationToken).ConfigureAwait(false) || router is not { } current)
                {
                    continue;
                }

                var route = await Task.Run(() => current.Route(start.Lat, start.Lon, destination.Lat, destination.Lon, truck ?? DefaultTruck, startHeading), cancellationToken).ConfigureAwait(false);
                if (route is not null)
                {
                    return ToResponse(route, current.Graph.GraphVersion, candidate.Header.Name);
                }
            }
            finally
            {
                gate.Release();
            }
        }

        return null;
    }

    /// <summary>
    /// A route through two installed packages: one covering the start, one the destination, their
    /// boxes overlapping. The first routes to a gateway in the common area (RouteJoin.Gateway),
    /// the second from there; one graph in memory at a time, so it takes two loads.
    /// </summary>
    private async Task<RouteResponse?> RouteAcrossAsync(IReadOnlyList<Candidate> installed, GeoPoint start, GeoPoint destination, TruckDimensions? truck, double? startHeading, CancellationToken cancellationToken)
    {
        static (double, double, double, double) Box(GraphBundle.Header h) => (h.MinLat, h.MinLon, h.MaxLat, h.MaxLon);
        var pairs = from a in installed.Where(c => c.Header.Contains(start.Lat, start.Lon))
                    from b in installed.Where(c => c.Header.Contains(destination.Lat, destination.Lon))
                    where a != b
                    let candidates = RouteJoin.GatewayCandidates((start.Lat, start.Lon), (destination.Lat, destination.Lon), Box(a.Header), Box(b.Header))
                    where candidates.Count > 0
                    orderby a.Header.Area + b.Header.Area
                    select (First: a, Second: b, Candidates: candidates);

        foreach (var (first, second, candidates) in pairs.Take(2))
        {
            // The gateway must lie on a road both packages have (their common countries):
            // the destination's package is asked first, then the start's.
            var onSecond = await OnRoadAsync(second, candidates, cancellationToken).ConfigureAwait(false);
            var onFirst = await OnRoadAsync(first, candidates, cancellationToken).ConfigureAwait(false);
            var index = Enumerable.Range(0, candidates.Count).LastOrDefault(i => onSecond[i] && onFirst[i], -1);
            if (index < 0)
            {
                continue;
            }

            var gateway = candidates[index];
            var leg1 = await LegAsync(first, start.Lat, start.Lon, gateway.Lat, gateway.Lon, truck, startHeading, cancellationToken).ConfigureAwait(false);
            if (leg1 is null || leg1.Points.Count < 2)
            {
                continue;
            }

            // The second leg starts where the first ended, heading the same way.
            var (endLat, endLon) = leg1.Points[^1];
            var (beforeLat, beforeLon) = leg1.Points[^2];
            var heading = (Math.Atan2(endLon - beforeLon, endLat - beforeLat) * 180 / Math.PI + 360) % 360;
            var leg2 = await LegAsync(second, endLat, endLon, destination.Lat, destination.Lon, truck, heading, cancellationToken).ConfigureAwait(false);
            if (leg2 is null)
            {
                continue;
            }

            return ToResponse(RouteJoin.Join(leg1, leg2), 0, $"{first.Header.Name} + {second.Header.Name}");
        }

        return null;
    }

    // Which points lie on a road of the package (within 200 m).
    private async Task<bool[]> OnRoadAsync(Candidate candidate, IReadOnlyList<(double Lat, double Lon)> points, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await LoadUnderGateAsync(candidate, cancellationToken).ConfigureAwait(false) || router is not { } current)
            {
                return new bool[points.Count];
            }

            return await Task.Run(() => points.Select(p => current.Snap(p.Lat, p.Lon) is { DistanceMeters: <= 200 }).ToArray(), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<OfflineRoute?> LegAsync(Candidate candidate, double fromLat, double fromLon, double toLat, double toLon, TruckDimensions? truck, double? heading, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await LoadUnderGateAsync(candidate, cancellationToken).ConfigureAwait(false) || router is not { } current)
            {
                return null;
            }

            return await Task.Run(() => current.Route(fromLat, fromLon, toLat, toLon, truck ?? DefaultTruck, heading), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// No installed package covers both ends (e.g. Beograd - Budimpešta with only Zapadni Balkan):
    /// name the smallest region on the server that does, so the driver knows what to download.
    /// </summary>
    public Task<string> DescribeMissingRegionAsync(GeoPoint start, GeoPoint destination, CancellationToken cancellationToken = default)
        => MissingRegionTextAsync(start, destination, cancellationToken);

    private async Task<string> MissingRegionTextAsync(GeoPoint start, GeoPoint destination, CancellationToken cancellationToken)
    {
        const string generic = "Nijedan instalirani offline paket ne pokriva i polazak i odredište. " +
                               "Preuzmite region koji obuhvata celu rutu (Offline mape → Regioni).";
        try
        {
            var region = (await bundles.GetCatalogAsync(cancellationToken).ConfigureAwait(false))
                .Where(item => item.Covers(start.Lat, start.Lon) && item.Covers(destination.Lat, destination.Lon))
                .MinBy(item => item.Area);
            return region is null
                ? "Ova ruta izlazi iz svih regiona koje server nudi za telefon."
                : $"Za ovu rutu preuzmite region „{region.DisplayName}“ ({region.SizeText}) u Offline mape → Regioni; posle toga ruta radi i bez signala.";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            return generic; // no connection to read the catalog
        }
    }

    private async Task<List<PlaceIndex>> PlaceIndexesAsync(CancellationToken cancellationToken)
    {
        var installed = await InstalledAsync(cancellationToken).ConfigureAwait(false);
        var indexes = new List<PlaceIndex>();
        foreach (var candidate in installed)
        {
            if (!placeIndexes.TryGetValue(candidate.Key, out var index))
            {
                // One at a time: every typed letter asks again, and without this each of them
                // read the same large file into memory beside the others.
                await placeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (!placeIndexes.TryGetValue(candidate.Key, out index))
                    {
                        index = await Task.Run(() =>
                        {
                            using var stream = new BufferedStream(File.OpenRead(candidate.Bundle.PlacesLocalPath), 1 << 20);
                            return PlaceIndex.Read(stream);
                        }, CancellationToken.None).ConfigureAwait(false);
                        placeIndexes[candidate.Key] = index;
                    }
                }
                catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or IOException)
                {
                    continue;
                }
                finally
                {
                    placeGate.Release();
                }
            }

            indexes.Add(index);
        }

        return indexes;
    }

    /// <summary>A truck stop ahead on the route, <see cref="AlongMeters"/> from the route start.</summary>
    public sealed record PlaceAlongRoute(PlaceKind Kind, string Name, string Context, double Lat, double Lon, double AlongMeters, double OffsetMeters);

    private const double AlongCellDegrees = 0.01;

    /// <summary>
    /// Fuel, truck stops and parking, border crossings next to the route (within about 400 m,
    /// a border crossing 1.5 km), from <paramref name="fromMeters"/> along the route onwards,
    /// nearest first. From the place indexes of the installed regions, so it works offline.
    /// </summary>
    public async Task<IReadOnlyList<PlaceAlongRoute>> PlacesAlongAsync(IReadOnlyList<GeoPoint> route, double fromMeters, int limit, CancellationToken cancellationToken = default)
    {
        var unique = (await FindAlongAsync(route, cancellationToken).ConfigureAwait(false))
            .Where(place => place.AlongMeters >= fromMeters).ToList();
        // A city route has a pump every few hundred metres: a few of each kind, so truck
        // parking and the border further ahead are not pushed off the list.
        return unique.Where(place => place.Kind == PlaceKind.Fuel).Take(6)
            .Concat(unique.Where(place => place.Kind is PlaceKind.TruckStop or PlaceKind.TruckParking).Take(6))
            .Concat(unique.Where(place => place.Kind == PlaceKind.BorderCrossing).Take(4))
            .OrderBy(place => place.AlongMeters)
            .Take(limit)
            .ToList();
    }

    /// <summary>
    /// The same places and the warehouses for the whole route, as icons on the map (which hides
    /// those without room). At most a few hundred of a kind: a route through Europe passes thousands.
    /// </summary>
    public async Task<IReadOnlyList<PlaceAlongRoute>> PlacesForMapAsync(IReadOnlyList<GeoPoint> route, CancellationToken cancellationToken = default)
        => (await FindAlongAsync(route, cancellationToken).ConfigureAwait(false))
            .GroupBy(place => place.Kind)
            .SelectMany(kind => kind.Take(300))
            .ToList();

    private static readonly HashSet<PlaceKind> AlongKinds =
        [PlaceKind.Fuel, PlaceKind.TruckStop, PlaceKind.TruckParking, PlaceKind.BorderCrossing, PlaceKind.Warehouse];

    private async Task<List<PlaceAlongRoute>> FindAlongAsync(IReadOnlyList<GeoPoint> route, CancellationToken cancellationToken)
    {
        if (route.Count < 2)
        {
            return [];
        }

        var key = FormattableString.Invariant($"{route.Count}:{route[0].Lat},{route[0].Lon}:{route[route.Count / 2].Lat},{route[route.Count / 2].Lon}:{route[^1].Lat},{route[^1].Lon}");
        await alongGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (along is { } known && known.Route == key)
            {
                return known.Places;
            }

            var places = await ReadAlongAsync(route, cancellationToken).ConfigureAwait(false);
            along = (key, places);
            return places;
        }
        finally
        {
            alongGate.Release();
        }
    }

    private async Task<List<PlaceAlongRoute>> ReadAlongAsync(IReadOnlyList<GeoPoint> route, CancellationToken cancellationToken)
    {
        const double margin = 0.03; // degrees, more than the 1.5 km of a border crossing
        var (minLat, maxLat) = (route.Min(p => p.Lat) - margin, route.Max(p => p.Lat) + margin);
        var (minLon, maxLon) = (route.Min(p => p.Lon) - margin, route.Max(p => p.Lon) + margin);

        // The smallest region with the whole route; only without one all that touch it.
        var installed = await InstalledAsync(cancellationToken).ConfigureAwait(false);
        var regions = installed.Where(c => route.All(p => c.Header.Contains(p.Lat, p.Lon))).OrderBy(c => c.Header.Area).Take(1).ToList();
        if (regions.Count == 0)
        {
            regions = installed.Where(c => c.Header.MinLat <= maxLat && c.Header.MaxLat >= minLat &&
                                           c.Header.MinLon <= maxLon && c.Header.MaxLon >= minLon).ToList();
        }

        if (regions.Count == 0)
        {
            return [];
        }

        return await Task.Run(() =>
        {
            var entries = new List<PlaceEntry>();
            foreach (var region in regions)
            {
                try
                {
                    using var stream = new FileStream(region.Bundle.PlacesLocalPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
                    entries.AddRange(PlaceIndex.ReadWithin(stream, AlongKinds, minLat, minLon, maxLat, maxLon, cancellationToken));
                }
                catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or IOException)
                {
                    // A broken package: the other regions still answer.
                }
            }

            // Distances along the route and a grid of the segments by cell, so each place is
            // checked only against the few segments near it.
            var distance = new double[route.Count];
            var grid = new Dictionary<(int, int), List<int>>();
            for (var i = 0; i < route.Count; i++)
            {
                if (i > 0)
                {
                    distance[i] = distance[i - 1] + Meters(route[i - 1], route[i]);
                }

                if (i == route.Count - 1)
                {
                    break;
                }

                var (a, b) = (route[i], route[i + 1]);
                for (var x = Cell(Math.Min(a.Lon, b.Lon)) - 1; x <= Cell(Math.Max(a.Lon, b.Lon)) + 1; x++)
                {
                    for (var y = Cell(Math.Min(a.Lat, b.Lat)) - 1; y <= Cell(Math.Max(a.Lat, b.Lat)) + 1; y++)
                    {
                        if (!grid.TryGetValue((x, y), out var list))
                        {
                            grid[(x, y)] = list = [];
                        }

                        list.Add(i);
                    }
                }
            }

            var found = new List<PlaceAlongRoute>();
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!grid.TryGetValue((Cell(entry.Lon), Cell(entry.Lat)), out var segments))
                {
                    continue;
                }

                var maxOffset = entry.Kind == PlaceKind.BorderCrossing ? 1500 : 400;
                var best = (Offset: double.MaxValue, Along: 0d);
                foreach (var segment in segments)
                {
                    var (offset, fraction) = OffsetFromSegment(entry.Lat, entry.Lon, route[segment], route[segment + 1]);
                    if (offset < best.Offset)
                    {
                        best = (offset, distance[segment] + fraction * (distance[segment + 1] - distance[segment]));
                    }
                }

                if (best.Offset <= maxOffset)
                {
                    found.Add(new PlaceAlongRoute(entry.Kind, TextNormalizer.ToSerbianLatin(entry.Name), TextNormalizer.ToSerbianLatin(entry.Context),
                        entry.Lat, entry.Lon, best.Along, best.Offset));
                }
            }

            // Regions overlap and a station is mapped as a node and an area: one per name and place.
            return found
                .OrderBy(place => place.AlongMeters)
                .DistinctBy(place => (place.Kind, place.Name, Math.Round(place.AlongMeters / 500)))
                .ToList();
        }, cancellationToken).ConfigureAwait(false);

        static int Cell(double degrees) => (int)Math.Floor(degrees / AlongCellDegrees);
    }

    private static double Meters(GeoPoint a, GeoPoint b)
    {
        var lat = (a.Lat + b.Lat) / 2 * Math.PI / 180;
        var dx = (b.Lon - a.Lon) * 111_320 * Math.Cos(lat);
        var dy = (b.Lat - a.Lat) * 110_540;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    // Distance of a point from a segment in metres, and where along the segment (0..1) it is nearest.
    private static (double Meters, double Fraction) OffsetFromSegment(double lat, double lon, GeoPoint a, GeoPoint b)
    {
        var cos = Math.Cos(lat * Math.PI / 180);
        var (ax, ay) = ((a.Lon - lon) * 111_320 * cos, (a.Lat - lat) * 110_540);
        var (bx, by) = ((b.Lon - lon) * 111_320 * cos, (b.Lat - lat) * 110_540);
        var (dx, dy) = (bx - ax, by - ay);
        var lengthSquared = dx * dx + dy * dy;
        var t = lengthSquared == 0 ? 0 : Math.Clamp(-(ax * dx + ay * dy) / lengthSquared, 0, 1);
        var (px, py) = (ax + t * dx, ay + t * dy);
        return (Math.Sqrt(px * px + py * py), t);
    }

    public async Task<IReadOnlyList<GeocodeResult>> SearchAsync(string query, GeoPoint? near, int limit, CancellationToken cancellationToken = default)
    {
        var indexes = await PlaceIndexesAsync(cancellationToken).ConfigureAwait(false);

        if (indexes.Count == 0)
        {
            return [];
        }

        // Regions overlap (e.g. Serbia in two packages): the same place appears once.
        var matches = await Task.Run(() => indexes
            .SelectMany(index => index.Search(query, limit, near?.Lat, near?.Lon))
            .GroupBy(m => (m.Entry.Name, Math.Round(m.Entry.Lat, 3), Math.Round(m.Entry.Lon, 3)))
            .Select(g => g.First())
            .OrderByDescending(m => m.Score)
            .Take(limit)
            .ToList(), cancellationToken).ConfigureAwait(false);

        return matches
            .Select(match => new GeocodeResult
            {
                Lat = match.Entry.Lat,
                Lon = match.Entry.Lon,
                // Same as the server: Serbian Cyrillic place names shown in Latin.
                // "Zagreb, grad, Hrvatska": the country comes from the coordinates.
                DisplayName = TextNormalizer.ToSerbianLatin(string.IsNullOrWhiteSpace(match.DisplayContext)
                    ? match.Entry.Name
                    : $"{match.Entry.Name}, {match.DisplayContext}"),
                // Same as the server: the kind decides the icon in the suggestions (pumpa, parking...).
                Type = match.Entry.Kind.ToString().ToLowerInvariant(),
                ContextIgnored = match.ContextIgnored,
            })
            .ToList();
    }

    private static RouteResponse ToResponse(OfflineRoute route, long graphVersion, string region)
    {
        var geometry = JsonSerializer.SerializeToElement(new
        {
            type = "LineString",
            coordinates = route.Points.Select(point => new[] { point.Lon, point.Lat }),
        });

        var maneuvers = route.Maneuvers
            .Select(m => new RouteManeuver(m.Index, m.Type, m.Instruction, m.DistanceFromPreviousMeters, m.DistanceFromStartMeters, m.Latitude, m.Longitude, m.RoadName, m.RoadRef, m.RoundaboutExit)
            {
                Lanes = m.Lanes,
                Destination = m.Destination,
                ExitRef = m.ExitRef,
            })
            .ToList();

        // Posted limits the truck exceeds on the route (none for the default truck: the
        // package already leaves those roads out; shown for a larger profile).
        var violations = route.Violations
            .Select((v, i) => new RestrictionViolation($"offline-{i}", v.Road, v.Type, $"Ograničenje {v.Type}: {v.Limit:0.##} na putu {v.Road}")
            {
                Latitude = v.Latitude,
                Longitude = v.Longitude,
                LengthMeters = v.LengthMeters,
                Limit = v.Limit,
            })
            .ToList();
        var safe = violations.Count == 0;

        return new RouteResponse(
            "Ok",
            [new RouteCandidate(route.DistanceMeters, route.DurationSeconds, geometry, new RouteAnalysis(!safe, safe ? 100 : 60, violations, null))],
            0,
            safe,
            violations,
            new RouteSummary(route.DistanceMeters, route.DurationSeconds, DateTimeOffset.Now.AddSeconds(route.DurationSeconds)),
            new RouteDiagnostics($"Telefon (offline · {region})", false, route.SettledNodes, graphVersion, null, route.StartSnap, route.EndSnap, 0, []),
            maneuvers)
        {
            SpeedLimits = route.SpeedLimits.Select(span => new ProMapCargo.Mobile.Models.SpeedLimitSpan(span.FromMeters, span.Kmh)).ToList(),
        };
    }
}
