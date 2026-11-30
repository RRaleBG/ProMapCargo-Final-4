using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Tests;

/// <summary>What drivers type into the search: countries, house numbers, "ulica", a town or country without a comma.</summary>
public sealed class PlaceSearchTests
{
    private static PlaceIndex Index() => new([
        PlaceEntry.Create(PlaceKind.City, "Београд", "grad", 44.8176, 20.4633, 1_200_000),
        PlaceEntry.Create(PlaceKind.City, "Нови Сад", "grad", 45.2551, 19.8451, 300_000),
        PlaceEntry.Create(PlaceKind.City, "Sarajevo", "grad", 43.8563, 18.4131, 275_000),
        PlaceEntry.Create(PlaceKind.City, "Zagreb", "grad", 45.8150, 15.9819, 800_000),
        PlaceEntry.Create(PlaceKind.Street, "Немањина", "Савски венац, Београд", 44.8040, 20.4600, 900),
        PlaceEntry.Create(PlaceKind.Street, "Немањина", "Ваљево", 44.2700, 19.8900, 400),
        PlaceEntry.Create(PlaceKind.Village, "Lipovac", "selo", 44.25, 20.63, 300),
        PlaceEntry.Create(PlaceKind.Village, "Lipovac", "selo", 43.60, 21.90, 250),
        PlaceEntry.Create(PlaceKind.Street, "Zagrebačka ulica", "Slavonski Brod", 45.16, 18.01, 700),
    ]);

    [Theory]
    [InlineData("Nemanjina 4")]
    [InlineData("ulica Nemanjina")]
    [InlineData("Nemanjina br. 12a")]
    public void House_numbers_and_street_words_do_not_hide_the_street(string typed)
    {
        Assert.Contains(Index().Search(typed), match => match.Entry.Name == "Немањина");
    }

    [Fact]
    public void Croatian_street_named_ulica_is_still_found_whole()
    {
        Assert.Equal("Zagrebačka ulica", Index().Search("Zagrebačka ulica")[0].Entry.Name);
    }

    [Theory]
    [InlineData("Novi Sad Srbija")]
    [InlineData("Novi Sad, Srbija")]
    [InlineData("Novi Sad Serbia")]
    public void A_country_after_the_name_keeps_places_in_that_country(string typed)
    {
        var first = Index().Search(typed)[0];
        Assert.Equal("Нови Сад", first.Entry.Name);
        Assert.Equal("RS", first.CountryCode);
    }

    [Fact]
    public void A_country_that_does_not_match_leaves_nothing()
    {
        Assert.DoesNotContain(Index().Search("Novi Sad Hrvatska"), match => match.Entry.Name == "Нови Сад");
    }

    [Fact]
    public void A_country_alone_gives_the_country_then_its_cities()
    {
        var results = Index().Search("Srbija");
        Assert.Equal(PlaceKind.Country, results[0].Entry.Kind);
        Assert.Equal("Srbija", results[0].Entry.Name);
        Assert.Equal("Београд", results[1].Entry.Name);
    }

    [Fact]
    public void Town_without_a_comma_narrows_the_street()
    {
        var results = Index().Search("Nemanjina Beograd");
        Assert.All(results, match => Assert.Contains("Београд", match.Entry.Context));
    }

    [Fact]
    public void A_town_that_does_not_match_is_reported()
    {
        var results = Index().Search("Nemanjina, Niš");
        Assert.NotEmpty(results);
        Assert.All(results, match => Assert.True(match.ContextIgnored));
    }

    [Fact]
    public void Villages_of_the_same_name_stay_apart()
    {
        Assert.Equal(2, Index().Search("Lipovac").Count(match => match.Entry.Name == "Lipovac"));
    }

    [Fact]
    public void Results_carry_the_country_for_display()
    {
        var zagreb = Index().Search("Zagreb")[0];
        Assert.Equal("HR", zagreb.CountryCode);
        Assert.Equal("grad, Hrvatska", zagreb.DisplayContext);
    }
}
