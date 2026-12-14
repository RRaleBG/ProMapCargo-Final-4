using ProMapCargo.Api.Models;
using System.Globalization;
using System.Text.Json;

namespace ProMapCargo.Api.Services.Geo;

public sealed class OsrmRoutingService(HttpClient http, IConfiguration config) : IRoutingService
{
    private static readonly TimeSpan PrimaryTimeout = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan RetryTimeout = TimeSpan.FromSeconds(8);

    public async Task<OsrmResponse> RouteAsync(RouteRequest request, CancellationToken ct)
    {
        var profile =
            request.Profile?.Trim().ToLowerInvariant()
            switch
            {
                "cycling" => "bike",
                "walking" => "foot",
                _ => "driving"
            };

        var primaryBaseUrl = config["Routing:OsrmBaseUrl"];
        if (string.IsNullOrWhiteSpace(primaryBaseUrl))
        {
            throw new InvalidOperationException("Routing:OsrmBaseUrl nije konfigurisan.");
        }

        var target = request.Target;
        var startLon = request.ResolvedStart.Lon.ToString(CultureInfo.InvariantCulture);
        var startLat = request.ResolvedStart.Lat.ToString(CultureInfo.InvariantCulture);
        var endLon = target.Lon.ToString(CultureInfo.InvariantCulture);
        var endLat = target.Lat.ToString(CultureInfo.InvariantCulture);
        var coordinates = $"{startLon},{startLat};{endLon},{endLat}";

        var baseQuery = new List<string>
        {
            "overview=full",
            "geometries=geojson",
            "steps=true",
            "alternatives=false"
        };

        var truck = request.Truck;

        var primaryQuery = new List<string>(baseQuery);
        if (string.Equals(request.Profile, "truck", StringComparison.OrdinalIgnoreCase) && truck is not null)
        {
            primaryQuery.Add("exclude=ferry");
        }

        var primaryRoutePath = $"route/v1/{profile}/{coordinates}?{string.Join("&", primaryQuery)}";

        if (primaryQuery.Count == baseQuery.Count)
        {
            return await SendWithRetryAsync(primaryBaseUrl, primaryRoutePath, ct).ConfigureAwait(false);
        }

        try
        {
            return await SendWithRetryAsync(primaryBaseUrl, primaryRoutePath, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.Message.Contains("OSRM HTTP 400", StringComparison.Ordinal))
        {
            // The local dataset may have been built without an excludable "ferry" class
            // (OSRM answers 400 InvalidValue); route again without the exclude flag.
            var plainRoutePath = $"route/v1/{profile}/{coordinates}?{string.Join("&", baseQuery)}";
            return await SendWithRetryAsync(primaryBaseUrl, plainRoutePath, ct).ConfigureAwait(false);
        }
    }

    public async Task<OsrmTable> TableAsync(IReadOnlyList<(double Lat, double Lon)> points, CancellationToken ct)
    {
        var baseUrl = config["Routing:OsrmBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new InvalidOperationException("Routing:OsrmBaseUrl nije konfigurisan.");
        }

        var coordinates = string.Join(';', points.Select(p =>
            $"{p.Lon.ToString(CultureInfo.InvariantCulture)},{p.Lat.ToString(CultureInfo.InvariantCulture)}"));
        var url = $"{baseUrl.TrimEnd('/')}/table/v1/driving/{coordinates}?annotations=distance,duration";

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(PrimaryTimeout);
        using var response = await http.GetAsync(url, cts.Token).ConfigureAwait(false);
        var content = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"OSRM HTTP {(int)response.StatusCode}: {content}");
        }

        using var json = JsonDocument.Parse(content);
        var root = json.RootElement;
        return new OsrmTable(
            Matrix(root, "distances", points.Count),
            Matrix(root, "durations", points.Count),
            root.TryGetProperty("sources", out var sources)
                ? sources.EnumerateArray().Select(s => s.TryGetProperty("distance", out var d) ? d.GetDouble() : 0).ToArray()
                : new double[points.Count]);
    }

    private static double?[][] Matrix(JsonElement root, string name, int n)
    {
        if (!root.TryGetProperty(name, out var rows) || rows.ValueKind != JsonValueKind.Array)
        {
            return Enumerable.Range(0, n).Select(_ => new double?[n]).ToArray();
        }

        return rows.EnumerateArray()
            .Select(row => row.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Number ? v.GetDouble() : (double?)null).ToArray())
            .ToArray();
    }

    private async Task<OsrmResponse> SendWithRetryAsync(string baseUrl, string routePath, CancellationToken ct)
    {
        try
        {
            return await SendAsync(baseUrl, routePath, ct, PrimaryTimeout).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await Task.Delay(150, ct).ConfigureAwait(false);
            return await SendAsync(baseUrl, routePath, ct, RetryTimeout).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            await Task.Delay(150, ct).ConfigureAwait(false);
            return await SendAsync(baseUrl, routePath, ct, RetryTimeout).ConfigureAwait(false);
        }
    }

    private async Task<OsrmResponse> SendAsync(string baseUrl, string routePath, CancellationToken ct, TimeSpan timeout)
    {
        var normalizedBaseUrl = baseUrl.TrimEnd('/');
        var url = $"{normalizedBaseUrl}/{routePath}";

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        using var response = await http.GetAsync(url, cts.Token).ConfigureAwait(false);
        var content = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"OSRM HTTP {(int)response.StatusCode}: {content}");
        }

        var result = JsonSerializer.Deserialize<OsrmResponse>(
            content,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

        if (result is null)
        {
            throw new InvalidOperationException("OSRM je vratio prazan ili nevalidan odgovor.");
        }

        return result;
    }
}
