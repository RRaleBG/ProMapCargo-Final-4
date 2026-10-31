using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Tests;

public sealed class PlaceAliasTests
{
    private static PlaceIndex Index() => new([
        PlaceEntry.Create(PlaceKind.City, "Budapest", "grad", 47.4979, 19.0402, 1_700_000),
        PlaceEntry.Create(PlaceKind.Village, "Beč", "selo", 44.1, 21.1, 300),
        PlaceEntry.Create(PlaceKind.City, "Wien", "grad", 48.2082, 16.3738, 1_900_000),
    ]);

    [Theory]
    [InlineData("Budimpešta", "Budapest")]
    [InlineData("budimpesta", "Budapest")]
    [InlineData("Budimp", "Budapest")]
    [InlineData("Beč", "Wien")]
    public void Serbian_city_names_find_the_local_name(string typed, string expected)
    {
        Assert.Equal(expected, Index().Search(typed)[0].Entry.Name);
    }
}
