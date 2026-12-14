namespace ProMapCargo.OfflineRouting;

/// <summary>A stretch of driving (the truck moved), from the phone's GPS.</summary>
public sealed record DrivePeriod(DateTimeOffset Start, DateTimeOffset End)
{
    public TimeSpan Duration => End > Start ? End - Start : TimeSpan.Zero;
}

/// <summary>One warning of the driving and rest rules; the key tells one warning from another.</summary>
public sealed record DrivingWarning(string Key, string Text, bool Exceeded);

/// <summary>Where the driver stands against EU 561/2006, now.</summary>
public sealed record DrivingStatus(
    TimeSpan SinceBreak,
    TimeSpan BreakNeeded,
    TimeSpan Today,
    TimeSpan DailyLimit,
    int ExtendedDaysThisWeek,
    TimeSpan Week,
    TimeSpan Fortnight,
    TimeSpan? WeeklyRestDueIn,
    IReadOnlyList<DrivingWarning> Warnings)
{
    public TimeSpan UntilBreak => DrivingRules.MaxContinuous - SinceBreak;

    public TimeSpan TodayLeft => DailyLimit - Today;
}

/// <summary>
/// Driving and rest time by EU regulation 561/2006, from the driving stretches the phone saw
/// (an estimate: the tachograph is what counts):
/// - after 4 h 30 min of driving a break of 45 min, which may be split into 15 + 30 min;
/// - daily driving (since the last daily rest of 9 h or more) 9 h, 10 h twice a week;
/// - 56 h in a calendar week (Monday-Sunday), 90 h in two weeks;
/// - a weekly rest (24 h or more) at the latest 6 x 24 h after the end of the previous one.
/// Time without driving counts as rest (the phone only sees driving while the GPS runs).
/// </summary>
public static class DrivingRules
{
    public static readonly TimeSpan MaxContinuous = TimeSpan.FromHours(4.5);
    public static readonly TimeSpan FullBreak = TimeSpan.FromMinutes(45);
    public static readonly TimeSpan FirstSplitBreak = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan SecondSplitBreak = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan DailyRest = TimeSpan.FromHours(9);
    public static readonly TimeSpan WeeklyRest = TimeSpan.FromHours(24);
    public static readonly TimeSpan DailyDriving = TimeSpan.FromHours(9);
    public static readonly TimeSpan ExtendedDailyDriving = TimeSpan.FromHours(10);
    public static readonly TimeSpan WeeklyDriving = TimeSpan.FromHours(56);
    public static readonly TimeSpan FortnightDriving = TimeSpan.FromHours(90);
    public static readonly TimeSpan WeeklyRestWithin = TimeSpan.FromHours(144);

    // Warn this long before a limit.
    private static readonly TimeSpan Ahead = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Driving stretches from stored position fixes (vehicle tracking or the phone, on the server):
    /// the time from a fix above <paramref name="movingKmh"/> to the next fix counts as driving when
    /// that next fix came within <paramref name="maxGap"/>; touching stretches are joined. A longer
    /// silence (no signal, device off) is not counted, as on the phone.
    /// </summary>
    public static List<DrivePeriod> PeriodsFromFixes(IEnumerable<(DateTimeOffset At, double? SpeedKmh)> fixes, TimeSpan maxGap, double movingKmh = 5)
    {
        var ordered = fixes.OrderBy(x => x.At).ToList();
        var periods = new List<DrivePeriod>();
        for (var i = 0; i < ordered.Count - 1; i++)
        {
            var (at, speed) = ordered[i];
            var next = ordered[i + 1].At;
            if (speed is not > 0 || speed <= movingKmh || next - at > maxGap || next <= at) continue;
            if (periods.Count > 0 && periods[^1].End >= at)
            {
                periods[^1] = periods[^1] with { End = next };
            }
            else
            {
                periods.Add(new DrivePeriod(at, next));
            }
        }

        return periods;
    }

    public static DrivingStatus Evaluate(IReadOnlyList<DrivePeriod> periods, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var drives = periods.Where(p => p.End > p.Start && p.Start <= now)
            .Select(p => p.End > now ? p with { End = now } : p)
            .OrderBy(p => p.Start)
            .ToList();

        // Rests: the gaps between the stretches, and the one going on now.
        var rests = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        for (var i = 1; i < drives.Count; i++)
        {
            if (drives[i].Start > drives[i - 1].End)
            {
                rests.Add((drives[i - 1].End, drives[i].Start));
            }
        }

        if (drives.Count > 0 && now > drives[^1].End)
        {
            rests.Add((drives[^1].End, now));
        }

        // Continuous driving and the break it needs (45, or 15 then 30).
        var sinceBreak = TimeSpan.Zero;
        var firstPart = false;
        for (var i = 0; i < drives.Count; i++)
        {
            if (i > 0)
            {
                (sinceBreak, firstPart) = AfterRest(drives[i].Start - drives[i - 1].End, sinceBreak, firstPart);
            }

            sinceBreak += drives[i].Duration;
        }

        if (drives.Count > 0)
        {
            (sinceBreak, firstPart) = AfterRest(now - drives[^1].End, sinceBreak, firstPart);
        }

        // Daily driving: since the end of the last rest of 9 h or more.
        var dailyRestEnd = rests.Where(r => r.End - r.Start >= DailyRest).Select(r => (DateTimeOffset?)r.End).LastOrDefault();
        var today = Sum(drives, dailyRestEnd ?? DateTimeOffset.MinValue, now);

        // Calendar weeks (Monday 00:00 local time) and the 10-h days of this one.
        var weekStart = WeekStart(now, zone);
        var week = Sum(drives, weekStart, now);
        var fortnight = Sum(drives, weekStart.AddDays(-7), now);
        var extended = DrivingDays(drives)
            .Count(d => d.Start >= weekStart && d.Driving > DailyDriving && d.End <= (dailyRestEnd ?? DateTimeOffset.MinValue));
        var dailyLimit = extended < 2 ? ExtendedDailyDriving : DailyDriving;

        // Weekly rest: 6 x 24 h after the end of the last rest of 24 h (unknown without one).
        var weeklyRestEnd = rests.Where(r => r.End - r.Start >= WeeklyRest).Select(r => (DateTimeOffset?)r.End).LastOrDefault();
        TimeSpan? weeklyDue = weeklyRestEnd is { } end ? end + WeeklyRestWithin - now : null;
        var resting = drives.Count == 0 || now > drives[^1].End;

        var warnings = new List<DrivingWarning>();
        var breakNeeded = firstPart ? SecondSplitBreak : FullBreak;
        if (sinceBreak > MaxContinuous)
        {
            warnings.Add(new("break", $"Vozite bez pauze duže od 4 h 30 min. Napravite pauzu od {Minutes(breakNeeded)}.", true));
        }
        else if (sinceBreak >= MaxContinuous - Ahead)
        {
            warnings.Add(new("break-soon", $"Pauza od {Minutes(breakNeeded)} za {Format(MaxContinuous - sinceBreak)} (4 h 30 min vožnje).", false));
        }

        if (today > dailyLimit)
        {
            warnings.Add(new("day", $"Dnevno vreme vožnje ({Format(dailyLimit)}) je prekoračeno. Potreban je dnevni odmor (11 h, skraćeni 9 h).", true));
        }
        else if (today >= dailyLimit - Ahead)
        {
            warnings.Add(new("day-soon", $"Dnevna vožnja ističe za {Format(dailyLimit - today)} (dozvoljeno danas {Format(dailyLimit)}).", false));
        }

        if (week > WeeklyDriving)
        {
            warnings.Add(new("week", "Nedeljno vreme vožnje (56 h) je prekoračeno.", true));
        }
        else if (week >= WeeklyDriving - TimeSpan.FromHours(1))
        {
            warnings.Add(new("week-soon", $"Do nedeljnog ograničenja od 56 h ostalo je {Format(WeeklyDriving - week)}.", false));
        }

        if (fortnight > FortnightDriving)
        {
            warnings.Add(new("fortnight", "Vreme vožnje u dve nedelje (90 h) je prekoračeno.", true));
        }

        if (weeklyDue is { } due && !(resting && now - drives[^1].End >= WeeklyRest))
        {
            if (due < TimeSpan.Zero)
            {
                warnings.Add(new("weekly-rest", "Nedeljni odmor (najmanje 24 h) je trebalo da počne. Planirajte ga odmah.", true));
            }
            else if (due <= TimeSpan.FromHours(12))
            {
                warnings.Add(new("weekly-rest-soon", $"Nedeljni odmor mora da počne za {Format(due)}.", false));
            }
        }

        return new DrivingStatus(sinceBreak, breakNeeded, today, dailyLimit, extended, week, fortnight, weeklyDue, warnings);
    }

    public static string Format(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        return time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes:00} min" : $"{time.Minutes} min";
    }

    private static string Minutes(TimeSpan time) => $"{(int)time.TotalMinutes} min";

    private static (TimeSpan SinceBreak, bool FirstPart) AfterRest(TimeSpan rest, TimeSpan sinceBreak, bool firstPart)
    {
        if (rest >= FullBreak || firstPart && rest >= SecondSplitBreak)
        {
            return (TimeSpan.Zero, false);
        }

        return (sinceBreak, firstPart || rest >= FirstSplitBreak);
    }

    private static TimeSpan Sum(List<DrivePeriod> drives, DateTimeOffset from, DateTimeOffset to)
    {
        var total = TimeSpan.Zero;
        foreach (var d in drives)
        {
            var start = d.Start > from ? d.Start : from;
            var end = d.End < to ? d.End : to;
            if (end > start) total += end - start;
        }

        return total;
    }

    // Driving days: the stretches between rests of 9 h or more.
    private static List<(DateTimeOffset Start, DateTimeOffset End, TimeSpan Driving)> DrivingDays(List<DrivePeriod> drives)
    {
        var days = new List<(DateTimeOffset, DateTimeOffset, TimeSpan)>();
        if (drives.Count == 0) return days;

        var start = drives[0].Start;
        var driving = TimeSpan.Zero;
        var end = drives[0].End;
        foreach (var d in drives)
        {
            if (d.Start - end >= DailyRest && driving > TimeSpan.Zero)
            {
                days.Add((start, end, driving));
                start = d.Start;
                driving = TimeSpan.Zero;
            }

            driving += d.Duration;
            end = d.End;
        }

        days.Add((start, end, driving));
        return days;
    }

    private static DateTimeOffset WeekStart(DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        var monday = local.Date.AddDays(-(((int)local.DayOfWeek + 6) % 7));
        return new DateTimeOffset(monday, zone.GetUtcOffset(monday));
    }
}
