using ProMapCargo.OfflineRouting;
using System.Text.Json.Serialization;

namespace ProMapCargo.Api.Services.Geo;

/// <summary>
/// Place search from the offline place indexes (wwwroot/offline-bundles/*.places), the same
/// data the phones search offline. No external geocoder: the server works without internet.
/// The indexes are merged once (regions overlap, a place is kept once) and reloaded when a
/// package is rebuilt.
/// </summary>
public sealed class OfflinePlaceGeocodingService(IWebHostEnvironment environment, ILogger<OfflinePlaceGeocodingService> logger)
    : IGeocodingService
{
    private readonly SemaphoreSlim loadLock = new(1, 1);
    private PlaceIndex? index;
    private string signature = "";

    public async Task<IReadOnlyList<object>> SearchAsync(string query, int limit, CancellationToken ct, double? nearLat = null, double? nearLon = null)
    {
        var places = await GetIndexAsync(ct);
        return places
            .Search(query, Math.Clamp(limit, 1, 10), nearLat, nearLon)
            .Select(match => (object)new GeocodeResult
            {
                Lat = match.Entry.Lat,
                Lon = match.Entry.Lon,
                // Serbian places are named in Cyrillic in the map data; the apps show Latin.
                // "Zagreb, grad, Hrvatska": the country comes from the coordinates.
                DisplayName = TextNormalizer.ToSerbianLatin(string.IsNullOrWhiteSpace(match.DisplayContext)
                    ? match.Entry.Name
                    : $"{match.Entry.Name}, {match.DisplayContext}"),
                Type = match.Entry.Kind == PlaceKind.Street ? "street" : match.Entry.Kind.ToString().ToLowerInvariant(),
                Class = match.Entry.Kind switch
                {
                    PlaceKind.Street => "highway",
                    PlaceKind.Country => "boundary",
                    >= PlaceKind.Fuel => "poi",
                    _ => "place",
                },
                CountryCode = match.CountryCode,
                ContextIgnored = match.ContextIgnored,
            })
            .ToList();
    }

    public async Task<(string? Street, string? Place)> ReverseAsync(double lat, double lon, CancellationToken ct)
    {
        await GetIndexAsync(ct);
        var cells = grid;
        var cosLat = Math.Cos(lat * Math.PI / 180);
        PlaceEntry? street = null, place = null;
        double streetDistance = double.MaxValue, placeDistance = double.MaxValue;

        // Only the cells around the point (0.1 degree, ~10 km): iTrack asks this for every
        // vehicle every 15 s, and a scan over every place took the whole index each time.
        var (row, col) = Cell(lat, lon);
        for (var dr = -1; dr <= 1; dr++)
        for (var dc = -1; dc <= 1; dc++)
        {
            if (!cells.TryGetValue((row + dr, col + dc), out var entries)) continue;
            foreach (var entry in entries)
            {
                var dx = (entry.Lon - lon) * cosLat;
                var dy = entry.Lat - lat;
                var distance = dx * dx + dy * dy;
                if (entry.Kind == PlaceKind.Street)
                {
                    if (distance < streetDistance) (street, streetDistance) = (entry, distance);
                }
                else if (entry.Kind <= PlaceKind.Hamlet && distance < placeDistance)
                {
                    (place, placeDistance) = (entry, distance);
                }
            }
        }

        // A street within about 500 m (its index point), the settlement within about 10 km.
        return (
            street is not null && streetDistance < 0.0045 * 0.0045 ? TextNormalizer.ToSerbianLatin(street.Name) : null,
            place is not null && placeDistance < 0.09 * 0.09 ? TextNormalizer.ToSerbianLatin(place.Name) : null);
    }

    private const double CellDegrees = 0.1;

    private static (int Row, int Col) Cell(double lat, double lon)
        => ((int)Math.Floor(lat / CellDegrees), (int)Math.Floor(lon / CellDegrees));

    private Dictionary<(int Row, int Col), List<PlaceEntry>> grid = [];

    private static Dictionary<(int Row, int Col), List<PlaceEntry>> BuildGrid(PlaceIndex places)
    {
        var cells = new Dictionary<(int Row, int Col), List<PlaceEntry>>();
        foreach (var entry in places.Entries)
        {
            if (entry.Kind is not (PlaceKind.Street or <= PlaceKind.Hamlet)) continue;
            var key = Cell(entry.Lat, entry.Lon);
            if (!cells.TryGetValue(key, out var list)) cells[key] = list = [];
            list.Add(entry);
        }

        return cells;
    }

    private async Task<PlaceIndex> GetIndexAsync(CancellationToken ct)
    {
        var files = PlaceFiles();
        var current = string.Join('|', files.Select(f => $"{f.Name}:{f.LastWriteTimeUtc.Ticks}"));
        if (index is not null && current == signature)
        {
            return index;
        }

        await loadLock.WaitAsync(ct);
        try
        {
            if (index is null || current != signature)
            {
                var loaded = await Task.Run(() => Load(files), ct);
                grid = await Task.Run(() => BuildGrid(loaded), ct);
                index = loaded;
                signature = current;
            }

            return index;
        }
        finally
        {
            loadLock.Release();
        }
    }

    private FileInfo[] PlaceFiles()
    {
        var root = Path.Combine(environment.WebRootPath ?? string.Empty, "offline-bundles");
        return Directory.Exists(root)
            ? new DirectoryInfo(root).GetFiles("*.places").OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToArray()
            : [];
    }

    private PlaceIndex Load(FileInfo[] files)
    {
        var seen = new HashSet<(string, double, double)>();
        var entries = new List<PlaceEntry>();
        foreach (var file in files)
        {
            try
            {
                using var stream = file.OpenRead();
                foreach (var entry in PlaceIndex.Read(stream).Entries)
                {
                    if (seen.Add((entry.Key, Math.Round(entry.Lat, 3), Math.Round(entry.Lon, 3))))
                    {
                        entries.Add(entry);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or EndOfStreamException)
            {
                logger.LogWarning(ex, "Place index {File} skipped.", file.Name);
            }
        }

        logger.LogInformation("Place search loaded {Count} places from {Files} indexes.", entries.Count, files.Length);
        return new PlaceIndex(entries);
    }

    private sealed class GeocodeResult
    {
        [JsonPropertyName("lat")]
        public double Lat { get; init; }

        [JsonPropertyName("lon")]
        public double Lon { get; init; }

        [JsonPropertyName("displayName")]
        public string DisplayName { get; init; } = "";

        [JsonPropertyName("type")]
        public string Type { get; init; } = "";

        [JsonPropertyName("class")]
        public string Class { get; init; } = "";

        // Added 2026-11-29 (new fields only): country of the place, and whether the part
        // after the comma ("..., Beograd") was left out because it matched nothing.
        [JsonPropertyName("countryCode")]
        public string? CountryCode { get; init; }

        [JsonPropertyName("contextIgnored")]
        public bool ContextIgnored { get; init; }
    }
}
