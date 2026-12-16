using ProMapCargo.Api.Models;
namespace ProMapCargo.Api.Services.Geo;
public interface IRoutingService
{
    Task<OsrmResponse> RouteAsync(RouteRequest request, CancellationToken ct);

    /// <summary>Road distance and time between every pair of points (OSRM table service).</summary>
    Task<OsrmTable> TableAsync(IReadOnlyList<(double Lat, double Lon)> points, CancellationToken ct);
}

/// <summary>
/// OSRM table answer: Distances[i][j] metres and Durations[i][j] seconds from point i to j (null:
/// no road), SnapMeters[i] how far OSRM moved point i to reach its network. A large snap means the
/// point is outside the server's coverage, and its numbers are not to be trusted.
/// </summary>
public sealed record OsrmTable(double?[][] Distances, double?[][] Durations, double[] SnapMeters);
public sealed class OsrmResponse
{
    public string Code { get; init; } = "";
    public List<OsrmRoute> Routes { get; init; } = [];
}
public sealed class OsrmRoute
{
    public double Distance { get; init; }
    public double Duration { get; init; }
    public object? Geometry { get; init; }
    public object? Legs { get; init; }
}
