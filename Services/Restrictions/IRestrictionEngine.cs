using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Restrictions;

public interface IRestrictionEngine
{
    Task<IReadOnlyList<RestrictionViolation>> AnalyzeAsync(
        IEnumerable<GeoPoint> routePoints,
        TruckProfile? truck,
        DateTimeOffset? departureAt,
        CancellationToken ct);
}