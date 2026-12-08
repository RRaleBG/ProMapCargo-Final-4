using ProMapCargo.Api.Services.Fleet;

namespace ProMapCargo.Tests;

/// <summary>Speeding episodes from positions (W9).</summary>
public class SpeedingAnalysisTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 8, 0, 0, TimeSpan.Zero);

    private static SpeedPoint P(int seconds, double kmh) => new(T0.AddSeconds(seconds), kmh, 44.8, 20.4);

    [Fact]
    public void Two_minutes_at_102_on_a_90_truck_is_one_episode()
    {
        var episodes = SpeedingAnalysis.Episodes([P(0, 88), P(15, 100), P(60, 102), P(120, 101), P(135, 89)], 90);

        var e = Assert.Single(episodes);
        Assert.Equal(TimeSpan.FromSeconds(105), e.Duration);
        Assert.Equal(102, e.MaxKmh);
    }

    [Fact]
    public void Within_the_tolerance_or_shorter_than_a_minute_is_nothing()
    {
        Assert.Empty(SpeedingAnalysis.Episodes([P(0, 94), P(60, 95), P(120, 94)], 90));
        Assert.Empty(SpeedingAnalysis.Episodes([P(0, 110), P(30, 110), P(45, 80)], 90));
    }

    [Fact]
    public void A_gap_in_the_positions_splits_the_episode()
    {
        var episodes = SpeedingAnalysis.Episodes([P(0, 100), P(90, 100), P(600, 100), P(700, 100)], 90);

        Assert.Equal(2, episodes.Count);
    }
}
