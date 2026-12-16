using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Tests;

/// <summary>Truck bans on a route: countries along the route with their hours, and the bans met there.</summary>
public class RouteBansTests
{
    // Beograd -> Šid -> Zagreb, a straight line of points (about 370 km), 5 hours.
    private static IReadOnlyList<(double Lat, double Lon)> BelgradeToZagreb()
    {
        var points = new List<(double, double)>();
        for (var i = 0; i <= 400; i++)
        {
            var t = i / 400d;
            points.Add((44.8125 + (45.8150 - 44.8125) * t, 20.4573 + (15.9819 - 20.4573) * t));
        }

        return points;
    }

    [Fact]
    public void A_route_from_Serbia_into_Croatia_has_two_legs_in_order()
    {
        var legs = RouteBans.Legs(BelgradeToZagreb(), 5 * 3600);

        Assert.Equal("RS", legs[0].CountryCode);
        Assert.Contains(legs, l => l.CountryCode == "HR");
        Assert.Equal(0, legs[0].FromSeconds);
        Assert.Equal(5 * 3600, legs[^1].ToSeconds, 3);
        Assert.True(legs.Zip(legs.Skip(1)).All(p => p.First.ToSeconds == p.Second.FromSeconds));
    }

    [Fact]
    public void A_ban_while_the_truck_is_in_the_country_is_found_and_one_elsewhere_is_not()
    {
        var departure = new DateTimeOffset(2026, 12, 12, 6, 0, 0, TimeSpan.Zero); // Saturday 07:00 Zagreb
        var legs = new[] { new CountryLeg("RS", 0, 2 * 3600), new CountryLeg("HR", 2 * 3600, 5 * 3600) };
        var croatia = new BanWindow("HR", "Hrvatska", departure.AddHours(3), departure.AddHours(12), "sub 10:00–19:00");
        var hungary = new BanWindow("HU", "Mađarska", departure, departure.AddHours(10), "sub 08:00–18:00");
        var serbiaLater = new BanWindow("RS", "Srbija", departure.AddHours(6), departure.AddHours(8), "kasnije");

        var found = RouteBans.Find(legs, departure, [croatia, hungary, serbiaLater]);

        var ban = Assert.Single(found);
        Assert.Equal("HR", ban.Ban.CountryCode);
        Assert.Equal(departure.AddHours(2), ban.EnterAt);
    }

    [Fact]
    public void Only_the_part_driven_during_the_ban_is_marked()
    {
        var departure = new DateTimeOffset(2026, 12, 12, 6, 0, 0, TimeSpan.Zero);
        var legs = new[] { new CountryLeg("RS", 0, 2 * 3600), new CountryLeg("HR", 2 * 3600, 5 * 3600) };
        var startsOnTheWay = new BanWindow("HR", "Hrvatska", departure.AddHours(3), departure.AddHours(12), "");
        var endsOnTheWay = new BanWindow("RS", "Srbija", departure.AddHours(-1), departure.AddHours(1), "");

        var parts = RouteBans.Stretches(RouteBans.Find(legs, departure, [startsOnTheWay, endsOnTheWay]), departure, 5 * 3600);

        Assert.Equal([(0, 0.2), (0.6, 1)], parts.Select(p => (Math.Round(p.From, 6), Math.Round(p.To, 6))));
    }

    [Fact]
    public void No_route_no_legs()
    {
        Assert.Empty(RouteBans.Legs([(44.8, 20.4)], 100));
        Assert.Empty(RouteBans.Legs(BelgradeToZagreb(), 0));
    }
}
