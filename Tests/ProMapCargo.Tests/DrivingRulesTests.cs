using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Tests;

/// <summary>Driving and rest time by EU 561/2006 on the phone (M3).</summary>
public class DrivingRulesTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    // Wednesday 2026-12-09 06:00 UTC.
    private static readonly DateTimeOffset Day = new(2026, 12, 9, 6, 0, 0, TimeSpan.Zero);

    private static DrivePeriod D(double fromHours, double toHours) => new(Day.AddHours(fromHours), Day.AddHours(toHours));

    [Fact]
    public void Four_and_a_half_hours_without_a_break_is_exceeded()
    {
        var status = DrivingRules.Evaluate([D(0, 4.6)], Day.AddHours(4.6), Utc);

        Assert.Contains(status.Warnings, w => w.Key == "break" && w.Exceeded);
        Assert.Equal(TimeSpan.FromMinutes(45), status.BreakNeeded);
    }

    [Fact]
    public void A_45_minute_break_starts_the_count_again()
    {
        var status = DrivingRules.Evaluate([D(0, 4), D(4.75, 5.75)], Day.AddHours(5.75), Utc);

        Assert.Equal(TimeSpan.FromHours(1), status.SinceBreak);
        Assert.DoesNotContain(status.Warnings, w => w.Key.StartsWith("break"));
    }

    [Fact]
    public void A_split_break_is_15_then_30_minutes()
    {
        // 2 h, 15 min break, 2 h, then 20 min is not enough yet...
        var afterFirst = DrivingRules.Evaluate([D(0, 2), D(2.25, 4.25)], Day.AddHours(4.25), Utc);
        Assert.Equal(TimeSpan.FromMinutes(30), afterFirst.BreakNeeded);
        Assert.Equal(TimeSpan.FromHours(4), afterFirst.SinceBreak);

        // ...30 min after the 15 completes it.
        var afterSecond = DrivingRules.Evaluate([D(0, 2), D(2.25, 4.25), D(4.75, 5)], Day.AddHours(5), Utc);
        Assert.Equal(TimeSpan.FromMinutes(15), afterSecond.SinceBreak);
    }

    [Fact]
    public void Close_to_the_break_warns_before()
    {
        var status = DrivingRules.Evaluate([D(0, 4.3)], Day.AddHours(4.3), Utc);

        var warning = Assert.Single(status.Warnings);
        Assert.Equal("break-soon", warning.Key);
        Assert.False(warning.Exceeded);
    }

    [Fact]
    public void The_day_counts_from_the_last_daily_rest_and_allows_10_h_twice_a_week()
    {
        // Monday and Tuesday 10 h each (with breaks), today 9.5 h.
        var monday = Day.AddDays(-2);
        var periods = new List<DrivePeriod>();
        foreach (var start in new[] { monday, monday.AddDays(1) })
        {
            periods.Add(new(start, start.AddHours(4.5)));
            periods.Add(new(start.AddHours(5.25), start.AddHours(9.75)));
            periods.Add(new(start.AddHours(10.5), start.AddHours(11.5)));
        }

        periods.Add(D(0, 4.5));
        periods.Add(D(5.25, 9.75));
        periods.Add(D(10.5, 11));

        var status = DrivingRules.Evaluate(periods, Day.AddHours(11), Utc);

        Assert.Equal(2, status.ExtendedDaysThisWeek);
        Assert.Equal(TimeSpan.FromHours(9), status.DailyLimit);
        Assert.Equal(TimeSpan.FromHours(9.5), status.Today);
        Assert.Contains(status.Warnings, w => w.Key == "day" && w.Exceeded);
    }

    [Fact]
    public void The_weekly_rest_is_due_six_days_after_the_last_one()
    {
        // A 30-hour rest ended 138 h ago, then a working day every day: due in 6 h.
        var restEnd = Day.AddHours(-138);
        var periods = new List<DrivePeriod> { new(restEnd.AddHours(-40), restEnd.AddHours(-30)) };
        for (var k = 0; k < 6; k++)
        {
            periods.Add(new(restEnd.AddHours(24 * k), restEnd.AddHours(24 * k + 4)));
        }

        periods.Add(D(-0.5, 0));

        var status = DrivingRules.Evaluate(periods, Day, Utc);

        Assert.Equal(TimeSpan.FromHours(6), status.WeeklyRestDueIn);
        Assert.Contains(status.Warnings, w => w.Key == "weekly-rest-soon");
    }

    [Fact]
    public void Nothing_driven_has_no_warnings()
    {
        var status = DrivingRules.Evaluate([], Day, Utc);

        Assert.Empty(status.Warnings);
        Assert.Equal(TimeSpan.Zero, status.Today);
        Assert.Null(status.WeeklyRestDueIn);
    }

    [Fact]
    public void Fixes_make_driving_stretches_and_a_long_silence_is_not_driving()
    {
        // Every 20 s at 80 km/h for 1 h, standing 30 min, 1 h more, then the device goes quiet for 2 h.
        var fixes = new List<(DateTimeOffset, double?)>();
        for (var s = 0; s <= 3600; s += 20) fixes.Add((Day.AddSeconds(s), 80));
        fixes.Add((Day.AddSeconds(3620), 0));
        fixes.Add((Day.AddMinutes(90), 0));
        for (var s = 0; s <= 3600; s += 20) fixes.Add((Day.AddMinutes(91).AddSeconds(s), 80));
        fixes.Add((Day.AddMinutes(91).AddSeconds(3600).AddHours(2), 80));

        var periods = DrivingRules.PeriodsFromFixes(fixes, TimeSpan.FromMinutes(5));

        Assert.Equal(2, periods.Count);
        Assert.Equal(TimeSpan.FromSeconds(3620), periods[0].Duration);
        Assert.Equal(TimeSpan.FromHours(1), periods[1].Duration);
    }
}
