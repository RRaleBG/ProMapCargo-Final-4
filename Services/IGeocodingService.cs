using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services;

public interface IGeocodingService
{
    Task<IReadOnlyList<object>> SearchAsync(string query, int limit, CancellationToken ct);

    /// <summary>The street (about 500 m) and settlement (about 10 km) nearest to the point, in Latin; nulls outside the indexed regions.</summary>
    Task<(string? Street, string? Place)> ReverseAsync(double lat, double lon, CancellationToken ct);
}