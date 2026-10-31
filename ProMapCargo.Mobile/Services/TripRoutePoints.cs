using ProMapCargo.Mobile.Models;

namespace ProMapCargo.Mobile.Services;

/// <summary>
/// Start and destination of the trip route sent to navigation: until the cargo is loaded the
/// route starts at the loading address of the order and goes to the next stop after it
/// (unloading); after loading it runs from the truck's position to the next open stop.
/// </summary>
public static class TripRoutePoints
{
    public static (DriverPortalStop? Start, DriverPortalStop? Destination) For(IReadOnlyList<DriverPortalStop> stops, DriverPortalStop? nextStop)
    {
        var ordered = stops.OrderBy(x => x.Sequence).ToList();
        var loading = ordered.FirstOrDefault(x => x.Type is "Loading" or "LoadingAndUnloading" && HasPlace(x));
        var loaded = loading is null || loading.Status is "Completed" or "Skipped";

        if (loaded)
        {
            return (null, nextStop);
        }

        var afterLoading = ordered.FirstOrDefault(x => x.Sequence > loading!.Sequence && x.Status is not ("Completed" or "Skipped") && HasPlace(x));
        return afterLoading is null
            ? (null, loading)     // only the loading point is left: drive there from the truck's position
            : (loading, afterLoading);
    }

    public static bool HasPoint(DriverPortalStop stop)
        => stop.Latitude is { } lat && stop.Longitude is { } lon && (Math.Abs(lat) > 0.000001 || Math.Abs(lon) > 0.000001);

    // Coordinates, or at least an address the phone can look up (older orders saved 0 / 0).
    private static bool HasPlace(DriverPortalStop stop)
        => HasPoint(stop) || !string.IsNullOrWhiteSpace(stop.Address) || !string.IsNullOrWhiteSpace(stop.City);
}
