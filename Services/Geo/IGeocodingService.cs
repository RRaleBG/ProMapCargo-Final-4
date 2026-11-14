using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Geo;

public interface IGeocodingService
{
    /// <param name="nearLat">Where the truck (or the map) is: closer places of the same name come first.</param>
    Task<IReadOnlyList<object>> SearchAsync(string query, int limit, CancellationToken ct, double? nearLat = null, double? nearLon = null);

    /// <summary>The street (about 500 m) and settlement (about 10 km) nearest to the point, in Latin; nulls outside the indexed regions.</summary>
    Task<(string? Street, string? Place)> ReverseAsync(double lat, double lon, CancellationToken ct);
}