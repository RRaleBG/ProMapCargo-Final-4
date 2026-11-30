using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Tests;

/// <summary>
/// Truck guidance rules (shared by the phone's offline router and the server): exits are
/// announced at the start of the ramp, straight stretches fold away, junction clusters are one
/// maneuver, roundabouts give the exit number.
/// </summary>
public sealed class ManeuverPlannerTests
{
    // Builds a leg from (lat, lon) points; ~111 m per 0.001 degree of latitude.
    private static RouteLeg Leg(byte roadClass, string? name, string? reference, params (double Lat, double Lon)[] points)
    {
        var length = 0.0;
        for (var i = 1; i < points.Length; i++)
        {
            var dx = (points[i].Lon - points[i - 1].Lon) * 111_320 * Math.Cos(points[i].Lat * Math.PI / 180);
            var dy = (points[i].Lat - points[i - 1].Lat) * 110_540;
            length += Math.Sqrt(dx * dx + dy * dy);
        }

        return new RouteLeg(points, length, name, reference, roadClass);
    }

    [Fact]
    public void Motorway_exit_is_announced_where_the_ramp_starts()
    {
        // North on the motorway, a ramp leaving 8 degrees to the right, then the regional road.
        var legs = new List<RouteLeg>
        {
            Leg(RoadClasses.Motorway, null, "A1", (45.000, 20.000), (45.010, 20.000)),
            Leg(RoadClasses.Motorway, null, "A1", (45.010, 20.000), (45.020, 20.000)),
            Leg(RoadClasses.MotorwayLink, null, null, (45.020, 20.000), (45.022, 20.0004), (45.024, 20.0012)),
            Leg(RoadClasses.Secondary, "Novosadski put", "126", (45.024, 20.0012), (45.024, 20.010)),
        };

        var steps = ManeuverPlanner.Plan(legs, (45.024, 20.010));

        var exit = Assert.Single(steps, s => s.Instruction.StartsWith("Izađite", StringComparison.Ordinal));
        Assert.Equal("slight-right", exit.Type);
        Assert.Contains("ka 126", exit.Instruction);
        Assert.Equal(45.020, exit.Latitude, 3);
    }

    [Fact]
    public void Straight_road_with_a_new_name_is_not_a_maneuver()
    {
        var legs = new List<RouteLeg>
        {
            Leg(RoadClasses.Primary, "Bulevar A", null, (44.80, 20.40), (44.81, 20.40)),
            Leg(RoadClasses.Primary, "Bulevar B", null, (44.81, 20.40), (44.82, 20.4001)),
        };

        var steps = ManeuverPlanner.Plan(legs, (44.82, 20.4001));

        Assert.Equal(["depart", "arrive"], steps.Select(s => s.Type));
    }

    [Fact]
    public void Right_angle_turn_is_a_right_turn_with_the_new_road()
    {
        var legs = new List<RouteLeg>
        {
            Leg(RoadClasses.Residential, "Nemanjina", null, (44.80, 20.40), (44.801, 20.40)),
            Leg(RoadClasses.Residential, "Kneza Miloša", null, (44.801, 20.40), (44.801, 20.402)),
        };

        var turn = ManeuverPlanner.Plan(legs, (44.801, 20.402))[1];

        Assert.Equal("right", turn.Type);
        Assert.Equal("Skrenite desno na Kneza Miloša", turn.Instruction);
    }

    [Fact]
    public void Two_junctions_a_few_metres_apart_are_one_maneuver()
    {
        // A left turn drawn as two 45-degree pieces 15 m apart (dual carriageway crossing).
        var legs = new List<RouteLeg>
        {
            Leg(RoadClasses.Primary, "A", null, (44.800, 20.400), (44.801, 20.400)),
            Leg(RoadClasses.Primary, null, null, (44.801, 20.400), (44.8011, 20.39987)),
            Leg(RoadClasses.Primary, "B", null, (44.8011, 20.39987), (44.8011, 20.398), (44.8011, 20.396)),
        };

        var steps = ManeuverPlanner.Plan(legs, (44.8011, 20.396));

        Assert.Single(steps, s => s.Type is "left" or "slight-left" or "sharp-left");
    }

    [Fact]
    public void Roundabout_says_which_exit()
    {
        var legs = new List<RouteLeg>
        {
            Leg(RoadClasses.Primary, "Ulaz", null, (44.800, 20.400), (44.801, 20.400)),
            Leg(RoadClasses.Primary, null, null, (44.801, 20.400), (44.8012, 20.4002)) with { Roundabout = true },
            Leg(RoadClasses.Primary, null, null, (44.8012, 20.4002), (44.8014, 20.4000)) with { Roundabout = true },
            Leg(RoadClasses.Primary, null, null, (44.8014, 20.4000), (44.8012, 20.3998)) with { Roundabout = true },
            Leg(RoadClasses.Primary, "Izlaz", null, (44.8012, 20.3998), (44.8012, 20.397)),
        };

        var steps = ManeuverPlanner.Plan(legs, (44.8012, 20.397));

        var roundabout = Assert.Single(steps, s => s.Type == "roundabout");
        Assert.Equal(3, roundabout.RoundaboutExit);
        Assert.StartsWith("Na kružnom toku izađite na 3. izlazu", roundabout.Instruction);
    }

    [Fact]
    public void Exit_uses_the_signposted_destination_and_number_when_known()
    {
        var legs = new List<RouteLeg>
        {
            Leg(RoadClasses.Motorway, null, "A1", (45.000, 20.000), (45.020, 20.000)),
            Leg(RoadClasses.MotorwayLink, null, null, (45.020, 20.000), (45.022, 20.0004), (45.024, 20.0012))
                with { Destination = "Inđija", ExitRef = "12" },
            Leg(RoadClasses.Secondary, null, "126", (45.024, 20.0012), (45.024, 20.010)),
        };

        var exit = Assert.Single(ManeuverPlanner.Plan(legs, (45.024, 20.010)), s => s.ExitRef is not null);

        Assert.Equal("Izađite desno (izlaz 12) ka Inđija", exit.Instruction);
    }

    [Theory]
    [InlineData("126 · Инђија / Inđija;Стари Сланкамен / Stari Slankamen", "126 · Inđija, Stari Slankamen")]
    [InlineData("Панчево / Pančevo;Земун / Zemun", "Pančevo, Zemun")]
    [InlineData("Beograd;Beograd", "Beograd")]
    public void Bilingual_signs_give_one_latin_name(string tag, string expected)
    {
        Assert.Equal(expected, ManeuverPlanner.CleanDestination(tag));
    }
}
