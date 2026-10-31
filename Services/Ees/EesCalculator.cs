namespace ProMapCargo.Api.Services.Ees;

/// <summary>
/// The Schengen short-stay rule that the EU Entry/Exit System (EES) counts at the border:
/// a third-country national (a Serbian driver) may stay at most 90 days in any 180-day period.
/// Every calendar day spent in the area counts in full, the day of entry and of exit included.
/// </summary>
public static class EesCalculator
{
    public const int MaxDays = 90;
    public const int WindowDays = 180;

    /// <summary>Schengen members (29 since Bulgaria and Romania joined fully on 1 January 2025).</summary>
    public static readonly IReadOnlySet<string> SchengenCountries = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "AT", "BE", "BG", "CH", "CZ", "DE", "DK", "EE", "ES", "FI", "FR", "GR", "HR", "HU", "IS",
        "IT", "LI", "LT", "LU", "LV", "MT", "NL", "NO", "PL", "PT", "RO", "SE", "SI", "SK",
    };

    /// <summary>Days of the 180-day window ending on <paramref name="day"/> that were spent in the area.</summary>
    public static int UsedOn(IReadOnlySet<DateOnly> days, DateOnly day)
    {
        var from = day.AddDays(-(WindowDays - 1));
        return days.Count(d => d >= from && d <= day);
    }

    /// <summary>
    /// Last day the driver can stay without a break when he is (or enters) in the area on
    /// <paramref name="start"/>; null when even that day would break the rule.
    /// </summary>
    public static DateOnly? LastAllowedDay(IReadOnlySet<DateOnly> days, DateOnly start)
    {
        var planned = new HashSet<DateOnly>(days);
        DateOnly? last = null;
        for (var day = start; day < start.AddDays(MaxDays + WindowDays); day = day.AddDays(1))
        {
            planned.Add(day);
            if (UsedOn(planned, day) > MaxDays)
            {
                break;
            }

            last = day;
        }

        return last;
    }

    /// <summary>First day from <paramref name="from"/> on when at least <paramref name="needed"/> days are free again.</summary>
    public static DateOnly FirstDayWithFree(IReadOnlySet<DateOnly> days, DateOnly from, int needed)
    {
        for (var day = from; ; day = day.AddDays(1))
        {
            // Future days are not planned: only past days drop out of the window.
            if (MaxDays - UsedOn(days, day) >= needed)
            {
                return day;
            }
        }
    }

    /// <summary>
    /// Days in the area: every day with a GPS fix in a member state, plus days without any fix
    /// that lie between a day ending in the area and a day starting in it (phone off while
    /// parked in Germany), plus the manually entered stays.
    /// </summary>
    public static SortedSet<DateOnly> SchengenDays(
        IEnumerable<CountryDay> gpsDays,
        IEnumerable<(DateOnly From, DateOnly To)> manualStays)
    {
        var result = new SortedSet<DateOnly>();
        var byDay = gpsDays.GroupBy(d => d.Day).OrderBy(g => g.Key).ToList();

        for (var i = 0; i < byDay.Count; i++)
        {
            if (byDay[i].Any(d => SchengenCountries.Contains(d.CountryCode)))
            {
                result.Add(byDay[i].Key);
            }

            if (i + 1 >= byDay.Count)
            {
                continue;
            }

            var endedIn = byDay[i].MaxBy(d => d.LastSeenAt)!.CountryCode;
            var startedIn = byDay[i + 1].MinBy(d => d.FirstSeenAt)!.CountryCode;
            if (SchengenCountries.Contains(endedIn) && SchengenCountries.Contains(startedIn))
            {
                for (var gap = byDay[i].Key.AddDays(1); gap < byDay[i + 1].Key; gap = gap.AddDays(1))
                {
                    result.Add(gap);
                }
            }
        }

        foreach (var (from, to) in manualStays)
        {
            for (var day = from; day <= to; day = day.AddDays(1))
            {
                result.Add(day);
            }
        }

        return result;
    }

    public static EesStatus Status(IReadOnlySet<DateOnly> days, DateOnly today, bool inAreaNow)
    {
        var used = UsedOn(days, today);
        var remaining = Math.Max(0, MaxDays - used);
        // Staying (or entering) today, without a break: the last day that keeps the rule.
        var lastDay = LastAllowedDay(days, today);

        // The days that drop out of the window in the next 30 days (they free up again).
        var freed = new List<EesFreedDay>();
        for (var day = today.AddDays(1); day <= today.AddDays(30); day = day.AddDays(1))
        {
            if (days.Contains(day.AddDays(-WindowDays)))
            {
                freed.Add(new EesFreedDay(day, MaxDays - UsedOn(days, day)));
            }
        }

        var level = used > MaxDays ? EesLevel.Overstay
            : remaining <= 10 ? EesLevel.Critical
            : remaining <= 30 ? EesLevel.Warning
            : EesLevel.Ok;

        return new EesStatus(
            today,
            used,
            remaining,
            // 100 = the whole allowance is free, 0 = nothing left.
            Score: (int)Math.Round(remaining * 100.0 / MaxDays),
            level,
            inAreaNow,
            lastDay,
            remaining == 0 ? FirstDayWithFree(days, today.AddDays(1), 1) : null,
            today.AddDays(-(WindowDays - 1)),
            freed,
            Periods(days, today.AddDays(-(WindowDays - 1)), today));
    }

    /// <summary>Consecutive days in the area, as from-to periods, inside the window.</summary>
    private static List<EesPeriod> Periods(IReadOnlySet<DateOnly> days, DateOnly from, DateOnly to)
    {
        var periods = new List<EesPeriod>();
        DateOnly? start = null;
        DateOnly previous = default;
        foreach (var day in days.Where(d => d >= from && d <= to).Order())
        {
            if (start is null || day != previous.AddDays(1))
            {
                if (start is not null)
                {
                    periods.Add(new EesPeriod(start.Value, previous, previous.DayNumber - start.Value.DayNumber + 1));
                }

                start = day;
            }

            previous = day;
        }

        if (start is not null)
        {
            periods.Add(new EesPeriod(start.Value, previous, previous.DayNumber - start.Value.DayNumber + 1));
        }

        return periods;
    }
}

public sealed record CountryDay(DateOnly Day, string CountryCode, DateTimeOffset FirstSeenAt, DateTimeOffset LastSeenAt);

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<EesLevel>))]
public enum EesLevel { Ok, Warning, Critical, Overstay }

public sealed record EesFreedDay(DateOnly Date, int RemainingThatDay);

public sealed record EesPeriod(DateOnly From, DateOnly To, int Days);

public sealed record EesStatus(
    DateOnly Today,
    int UsedDays,
    int RemainingDays,
    int Score,
    EesLevel Level,
    bool InSchengenNow,
    DateOnly? CanStayUntil,
    DateOnly? NextEntryPossibleOn,
    DateOnly WindowStart,
    IReadOnlyList<EesFreedDay> FreesUp,
    IReadOnlyList<EesPeriod> Periods);
