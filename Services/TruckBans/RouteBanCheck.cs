using System.Globalization;
using System.Text.Json;
using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Models;
using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Api.Services.TruckBans;

/// <summary>
/// The truck bans a route runs into, for the route answer (web planner, phone online): the same
/// check as the phone's (RouteBans: countries along the route with their hours), over the
/// approved nationwide bans of the next days (TruckBanSchedule).
/// </summary>
public sealed class RouteBanCheck(TruckBanSchedule schedule)
{
    public async Task<IReadOnlyList<RouteBanDto>> FindAsync(RouteResponse response, decimal weightT, DateTimeOffset departure, CancellationToken ct)
    {
        var route = response.Routes.Count > 0 ? response.Routes[Math.Clamp(response.SelectedRouteIndex, 0, response.Routes.Count - 1)] : null;
        if (route is null || route.Duration <= 0 || Points(route.Geometry) is not { Count: > 1 } points)
        {
            return [];
        }

        var snapshot = await schedule.GetAsync(ct);
        var windows = snapshot.Nationwide
            .Where(i => i.MinWeightT is not { } limit || weightT > limit)
            .Select(i => new BanWindow(i.CountryCode, i.CountryName, i.StartUtc, i.EndUtc, i.LocalEnd))
            .ToList();
        if (windows.Count == 0)
        {
            return [];
        }

        var legs = RouteBans.Legs(points, route.Duration);
        return RouteBans.Find(legs, departure, windows)
            .Select(b => new RouteBanDto(
                b.Ban.CountryCode,
                b.Ban.CountryName,
                b.Ban.StartUtc,
                b.Ban.EndUtc,
                b.EnterAt,
                b.LeaveAt,
                $"{b.Ban.CountryName}: zabrana vožnje kamiona {Local(b.Ban.StartUtc)} – {Local(b.Ban.EndUtc)}; na ruti ste tamo {Local(b.EnterAt)} – {Local(b.LeaveAt)} (vreme po Beogradu)."))
            .ToList();
    }

    private static string Local(DateTimeOffset at) => DisplayFormat.Local(at).ToString("ddd HH:mm", DisplayFormat.Culture);

    // The route line as [lon, lat] pairs, whatever object the router put there (GeoJSON LineString).
    private static List<(double Lat, double Lon)>? Points(object? geometry)
    {
        if (geometry is null)
        {
            return null;
        }

        var json = JsonSerializer.SerializeToElement(geometry);
        if (json.ValueKind != JsonValueKind.Object ||
            !(json.TryGetProperty("coordinates", out var coordinates) || json.TryGetProperty("Coordinates", out coordinates)) ||
            coordinates.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var points = new List<(double Lat, double Lon)>();
        foreach (var pair in coordinates.EnumerateArray())
        {
            if (pair.ValueKind == JsonValueKind.Array && pair.GetArrayLength() >= 2)
            {
                points.Add((pair[1].GetDouble(), pair[0].GetDouble()));
            }
        }

        return points;
    }
}
