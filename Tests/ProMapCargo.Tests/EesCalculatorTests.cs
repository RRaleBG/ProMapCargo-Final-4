using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Tests;

public sealed class EesCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 10, 30);

    private static HashSet<DateOnly> Range(DateOnly from, int days) =>
        Enumerable.Range(0, days).Select(i => from.AddDays(i)).ToHashSet();

    private static CountryDay Fix(DateOnly day, string country, int hourFirst, int hourLast) =>
        new(day, country, new DateTimeOffset(day.ToDateTime(new TimeOnly(hourFirst, 0)), TimeSpan.Zero),
            new DateTimeOffset(day.ToDateTime(new TimeOnly(hourLast, 0)), TimeSpan.Zero));

    [Fact]
    public void Days_outside_the_180_day_window_do_not_count()
    {
        var days = Range(Today.AddDays(-200), 30).Union(Range(Today.AddDays(-9), 10)).ToHashSet();

        // 30 days ended 171 days ago: only the 10 recent days and the overlap inside the window count.
        var windowStart = Today.AddDays(-179);
        var expected = days.Count(d => d >= windowStart && d <= Today);
        Assert.Equal(expected, EesCalculator.UsedOn(days, Today));
    }

    [Fact]
    public void Entry_and_exit_days_both_count()
    {
        var gps = new[]
        {
            Fix(Today.AddDays(-2), "RS", 6, 10), Fix(Today.AddDays(-2), "HU", 10, 23), // entered Hungary
            Fix(Today.AddDays(-1), "HU", 6, 23),
            Fix(Today, "HU", 6, 9), Fix(Today, "RS", 9, 20),                          // left today
        };

        var days = EesCalculator.SchengenDays(gps, []);
        Assert.Equal(3, EesCalculator.UsedOn(days, Today));
    }

    [Fact]
    public void A_day_without_fixes_between_two_days_in_the_area_counts()
    {
        var gps = new[] { Fix(Today.AddDays(-3), "DE", 6, 22), Fix(Today, "DE", 7, 18) }; // phone off over the weekend
        var days = EesCalculator.SchengenDays(gps, []);
        Assert.Equal(4, days.Count);
    }

    [Fact]
    public void A_day_without_fixes_after_returning_home_does_not_count()
    {
        var gps = new[] { Fix(Today.AddDays(-3), "AT", 6, 12), Fix(Today.AddDays(-3), "RS", 12, 22), Fix(Today, "RS", 7, 18) };
        var days = EesCalculator.SchengenDays(gps, []);
        Assert.Single(days);
    }

    [Fact]
    public void Ninety_days_used_means_no_day_left_and_a_reentry_date()
    {
        var days = Range(Today.AddDays(-89), 90);
        var status = EesCalculator.Status(days, Today, inAreaNow: true);

        Assert.Equal(90, status.UsedDays);
        Assert.Equal(0, status.RemainingDays);
        Assert.Equal(EesLevel.Critical, status.Level);
        Assert.Equal(Today, status.CanStayUntil); // today itself is still within the 90 days
        Assert.NotNull(status.NextEntryPossibleOn);
        Assert.Equal(0, status.Score);
    }

    [Fact]
    public void Fresh_driver_can_stay_ninety_days()
    {
        var status = EesCalculator.Status(new HashSet<DateOnly>(), Today, inAreaNow: false);

        Assert.Equal(90, status.RemainingDays);
        Assert.Equal(100, status.Score);
        Assert.Equal(Today.AddDays(89), status.CanStayUntil);
    }

    [Fact]
    public void Manual_stays_count_every_day_inclusive()
    {
        var days = EesCalculator.SchengenDays([], [(Today.AddDays(-10), Today.AddDays(-6))]);
        Assert.Equal(5, days.Count);
    }

    [Fact]
    public void More_than_ninety_days_is_an_overstay()
    {
        var status = EesCalculator.Status(Range(Today.AddDays(-95), 96), Today, inAreaNow: true);
        Assert.Equal(EesLevel.Overstay, status.Level);
        Assert.Null(status.CanStayUntil);
    }
}
