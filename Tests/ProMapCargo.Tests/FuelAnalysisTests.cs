using ProMapCargo.Api.Services.Fleet;

namespace ProMapCargo.Tests;

/// <summary>Fuel from the iTrack samples: consumption, refuels and fuel lost while standing.</summary>
public class FuelAnalysisTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 7, 6, 0, 0, TimeSpan.Zero);

    private static FuelPoint P(int minute, decimal fuel, decimal km, double speed = 80)
        => new(Start.AddMinutes(minute), fuel, km, speed);

    [Fact]
    public void Driving_300_km_on_90_litres_is_30_per_100_km()
    {
        var samples = Enumerable.Range(0, 61).Select(i => P(i * 5, 400m - i * 1.5m, 100_000m + i * 5m)).ToList();

        var summary = FuelAnalysis.Analyze(samples);

        Assert.Equal(300m, summary.DrivenKm);
        Assert.Equal(90m, summary.UsedLiters);
        Assert.Equal(30m, summary.LitersPer100Km);
        Assert.Empty(summary.Refuels);
        Assert.Empty(summary.Drops);
    }

    [Fact]
    public void A_fill_up_over_several_samples_is_one_refuel_and_counts_as_used_fuel()
    {
        var samples = new List<FuelPoint>
        {
            P(0, 200, 1000), P(60, 180, 1080),             // driving
            P(65, 180, 1080, 0), P(68, 260, 1080, 0), P(71, 340, 1080, 0), P(74, 380, 1080, 0), // fill-up
            P(120, 360, 1150),
        };

        var summary = FuelAnalysis.Analyze(samples);

        var refuel = Assert.Single(summary.Refuels);
        Assert.Equal(200m, refuel.Liters);
        Assert.Empty(summary.Drops);
        Assert.Equal(40m, summary.UsedLiters); // 200 - 360 + 200
        Assert.Equal(150m, summary.DrivenKm);
    }

    [Fact]
    public void Fuel_gone_while_standing_is_a_drop()
    {
        var samples = new List<FuelPoint>
        {
            P(0, 300, 5000), P(30, 290, 5040),
            P(35, 290, 5040, 0), P(40, 285, 5040, 0), P(45, 270, 5040, 0), P(50, 262, 5040, 0), P(55, 262, 5040, 0),
        };

        var drop = Assert.Single(FuelAnalysis.Analyze(samples).Drops);

        Assert.Equal(28m, drop.Liters);
        Assert.Equal(Start.AddMinutes(55), drop.At);
    }

    [Fact]
    public void A_dip_of_one_sample_while_standing_is_noise()
    {
        var samples = new List<FuelPoint>
        {
            P(0, 300, 5000, 0), P(5, 300, 5000, 0), P(10, 286, 5000, 0), P(15, 299, 5000, 0),
        };

        Assert.Empty(FuelAnalysis.Analyze(samples).Drops);
    }

    [Fact]
    public void Standing_after_a_fill_up_is_counted_from_the_full_tank()
    {
        var samples = new List<FuelPoint>
        {
            P(0, 100, 7000, 0), P(3, 200, 7000, 0), P(6, 300, 7000, 0), P(10, 300, 7000, 0), P(15, 299, 7000, 0),
        };

        var summary = FuelAnalysis.Analyze(samples);

        Assert.Single(summary.Refuels);
        Assert.Empty(summary.Drops);
    }

    [Fact]
    public void Too_few_km_give_no_consumption()
    {
        var summary = FuelAnalysis.Analyze([P(0, 300, 100), P(30, 290, 130)]);

        Assert.Equal(30m, summary.DrivenKm);
        Assert.Null(summary.LitersPer100Km);
        Assert.Equal(290m, summary.CurrentLiters);
    }
}
