using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Transport;

public enum GeofenceAction
{
    None,
    Arrive,
    Leave,
}

/// <summary>
/// Arrival and departure at a stop from the vehicle's position (W7), without the driver
/// pressing anything: inside the circle of the stop (250 m, border 600 m) at walking speed is
/// arrival; after an arrival, 800 m away (border 1,5 km) is departure. A position older than
/// 10 minutes decides nothing.
/// </summary>
public static class GeofenceRules
{
    public const double ArriveMeters = 250;
    public const double LeaveMeters = 800;
    public const double BorderArriveMeters = 600;
    public const double BorderLeaveMeters = 1500;
    public static readonly TimeSpan MaxPositionAge = TimeSpan.FromMinutes(10);

    public static GeofenceAction Decide(TransportStopType type, TransportStopStatus status, double meters, double? speedKmh, TimeSpan positionAge)
    {
        if (positionAge > MaxPositionAge || positionAge < TimeSpan.FromMinutes(-5))
        {
            return GeofenceAction.None;
        }

        var border = type == TransportStopType.Border;
        return status switch
        {
            // A border is crossed at speed; a warehouse is entered slowly.
            TransportStopStatus.Planned when meters <= (border ? BorderArriveMeters : ArriveMeters) && (border || speedKmh is null or < 15) => GeofenceAction.Arrive,
            TransportStopStatus.Arrived or TransportStopStatus.InService when meters >= (border ? BorderLeaveMeters : LeaveMeters) => GeofenceAction.Leave,
            _ => GeofenceAction.None,
        };
    }

    public static double Meters(double lat1, double lon1, double lat2, double lon2)
    {
        static double Rad(double d) => d * Math.PI / 180;
        var a = Math.Pow(Math.Sin(Rad(lat2 - lat1) / 2), 2) + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Pow(Math.Sin(Rad(lon2 - lon1) / 2), 2);
        return 6_371_000 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
}
