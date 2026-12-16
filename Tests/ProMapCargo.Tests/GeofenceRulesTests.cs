using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Tests;

/// <summary>Automatic arrival and departure at stops (W7).</summary>
public class GeofenceRulesTests
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);

    [Fact]
    public void Slow_inside_the_circle_is_arrival()
        => Assert.Equal(GeofenceAction.Arrive, GeofenceRules.Decide(TransportStopType.Unloading, TransportStopStatus.Planned, 120, 4, Fresh));

    [Fact]
    public void Driving_past_the_warehouse_is_not_arrival()
        => Assert.Equal(GeofenceAction.None, GeofenceRules.Decide(TransportStopType.Loading, TransportStopStatus.Planned, 150, 60, Fresh));

    [Fact]
    public void A_border_is_reached_at_speed_and_wider()
        => Assert.Equal(GeofenceAction.Arrive, GeofenceRules.Decide(TransportStopType.Border, TransportStopStatus.Planned, 500, 50, Fresh));

    [Fact]
    public void Far_away_after_arrival_is_departure()
    {
        Assert.Equal(GeofenceAction.Leave, GeofenceRules.Decide(TransportStopType.Unloading, TransportStopStatus.Arrived, 900, 50, Fresh));
        Assert.Equal(GeofenceAction.None, GeofenceRules.Decide(TransportStopType.Unloading, TransportStopStatus.Arrived, 400, 10, Fresh));
    }

    [Fact]
    public void An_old_position_decides_nothing()
        => Assert.Equal(GeofenceAction.None, GeofenceRules.Decide(TransportStopType.Unloading, TransportStopStatus.Planned, 10, 0, TimeSpan.FromMinutes(30)));

    [Fact]
    public void Meters_between_two_points()
        => Assert.InRange(GeofenceRules.Meters(44.8125, 20.4612, 44.8125, 20.4740), 990, 1030);
}
