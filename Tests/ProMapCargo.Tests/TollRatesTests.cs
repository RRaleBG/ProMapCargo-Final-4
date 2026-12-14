using ProMapCargo.Api.Models;
using ProMapCargo.Api.Pages.Settings;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Tests;

/// <summary>Company toll rates: the most specific rate for the vehicle wins.</summary>
public class TollRatesTests
{
    private static TollRate R(string country, decimal rate, int? axles = null, string? emission = null)
        => new() { Id = Guid.NewGuid(), CountryCode = country, EurPerKm = rate, Axles = axles, EmissionClass = emission };

    private static readonly TollRate[] Rates =
    [
        R("HU", 0.30m),
        R("HU", 0.35m, axles: 5),
        R("HU", 0.28m, emission: "Euro VI"),
        R("HU", 0.33m, axles: 5, emission: "EURO 6"),
        R("AT", 0.45m, axles: 4),
    ];

    [Fact]
    public void Axles_and_class_beat_one_of_them_which_beats_every_vehicle()
    {
        Assert.Equal(0.33m, TollRates.ForVehicle(Rates, 5, "euro-6")["HU"]);
        Assert.Equal(0.35m, TollRates.ForVehicle(Rates, 6, "EURO 5")["HU"]); // 6 axles count as 5+
        Assert.Equal(0.28m, TollRates.ForVehicle(Rates, 3, "Euro 6")["HU"]);
        Assert.Equal(0.30m, TollRates.ForVehicle(Rates, 3, null)["HU"]);
    }

    [Fact]
    public void A_rate_for_other_axles_does_not_apply()
    {
        Assert.False(TollRates.ForVehicle(Rates, 5, "EURO 6").ContainsKey("AT"));
        Assert.Equal(0.45m, TollRates.ForVehicle(Rates, 4, null)["AT"]);
    }

    [Fact]
    public void Without_a_vehicle_only_rates_for_every_vehicle_count()
    {
        var rates = TollRates.ForVehicle(Rates, null, null);

        Assert.Equal(0.30m, rates["HU"]);
        Assert.False(rates.ContainsKey("AT"));
    }

    [Theory]
    [InlineData("Euro VI", "EURO 6")]
    [InlineData("euro-6", "EURO 6")]
    [InlineData("EURO 5", "EURO 5")]
    [InlineData("EEV", "EEV")]
    [InlineData(" ", null)]
    public void Emission_classes_are_compared_by_meaning(string input, string? expected)
        => Assert.Equal(expected, TollRates.NormalizeEmission(input));

    [Theory]
    [InlineData("0,15", true)]
    [InlineData("0.15", true)]
    [InlineData("1.234,5", false)]
    [InlineData("-0,1", false)]
    [InlineData("11", false)]
    public void Rate_is_read_with_a_dot_or_a_comma(string text, bool ok)
    {
        Assert.Equal(ok, TollsModel.TryRate(text, out var rate));
        if (ok)
        {
            Assert.Equal(0.15m, rate);
        }
    }
}
