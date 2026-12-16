using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Tests;

/// <summary>Maneuvers in English (M8b).</summary>
public class ManeuverTextTests
{
    [Theory]
    [InlineData("right", "Bulevar oslobođenja", null, null, null, "Turn right onto Bulevar oslobođenja")]
    [InlineData("exit-right", null, "A1", "Niš, Beograd", null, "Take the exit on the right towards Niš, Beograd")]
    [InlineData("roundabout", null, "M22", null, 2, "At the roundabout take the 2nd exit onto M22")]
    [InlineData("arrive", null, null, null, null, "You have arrived")]
    [InlineData("continue", null, null, null, null, "Continue straight")]
    public void English_from_the_maneuver_data(string type, string? name, string? reference, string? destination, int? exit, string expected)
        => Assert.Equal(expected, ManeuverText.English(type, name, reference, destination, exit));

    [Fact]
    public void Distances_for_the_voice()
    {
        Assert.Equal("In 2 kilometres, ", ManeuverText.In(2000));
        Assert.Equal("In 1 kilometre, ", ManeuverText.In(1000));
        Assert.Equal("In 300 metres, ", ManeuverText.In(300));
    }
}
