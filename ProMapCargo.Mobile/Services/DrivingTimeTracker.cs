using System.Text.Json;
using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Mobile.Services;

/// <summary>
/// Driving and rest time from the GPS speed, checked against EU 561/2006 (DrivingRules): the
/// stretches the truck moved are kept for 15 days (they survive an app restart), and the driver
/// gets a phone notification before a break, the end of the daily or weekly driving and the
/// weekly rest are due, and when one is exceeded. An estimate while the GPS runs (trip or
/// navigation): the tachograph is what counts.
/// </summary>
public sealed class DrivingTimeTracker
{
    private const double MovingKmh = 5;
    // A longer gap between fixes (GPS off, tunnel, app closed) is not counted as driving.
    private static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Keep = TimeSpan.FromDays(15);
    private const string StateKey = "driving_time.periods_v2";
    private const int NotificationId = 56_1;

    private readonly object sync = new();
    private readonly List<DrivePeriod> periods;
    private readonly HashSet<string> warned = [];
    private DateTimeOffset? lastFixAt;
    private DateTimeOffset? standingSince;
    private DateTimeOffset lastSaved = DateTimeOffset.MinValue;

    public DrivingTimeTracker(GpsTracker tracker)
    {
        periods = Load();
        tracker.LocationUpdated += OnLocationUpdated;
    }

    /// <summary>The figures changed (at most once a minute).</summary>
    public event EventHandler? Changed;

    public DrivingStatus Status
    {
        get
        {
            lock (sync)
            {
                return DrivingRules.Evaluate(periods.ToList(), DateTimeOffset.Now);
            }
        }
    }

    public TimeSpan DrivingToday => Status.Today;

    public TimeSpan DrivingSinceBreak => Status.SinceBreak;

    /// <summary>How long the truck has been standing, or null while driving.</summary>
    public TimeSpan? StandingFor
    {
        get
        {
            lock (sync)
            {
                return standingSince is { } since ? DateTimeOffset.Now - since : null;
            }
        }
    }

    public string Summary
    {
        get
        {
            var status = Status;
            if (status.Warnings.FirstOrDefault(w => w.Exceeded) is { } exceeded)
            {
                return exceeded.Key switch
                {
                    "break" => "Potrebna pauza!",
                    "day" => "Dnevna vožnja prekoračena!",
                    "weekly-rest" => "Nedeljni odmor kasni!",
                    _ => "Prekoračeno vreme vožnje!",
                };
            }

            if (status.Today < TimeSpan.FromMinutes(1))
            {
                return "Danas bez vožnje";
            }

            return StandingFor is { } standing && standing >= TimeSpan.FromMinutes(1)
                ? $"Danas {Format(status.Today)} · stoji {Format(standing)}"
                : $"Pauza za {Format(status.UntilBreak)} · danas još {Format(status.TodayLeft)}";
        }
    }

    public string Details
    {
        get
        {
            var status = Status;
            var lines = new List<string>
            {
                $"Vožnja bez pauze: {Format(status.SinceBreak)} od 4 h 30 min (pauza {(int)status.BreakNeeded.TotalMinutes} min)",
                $"Dnevna vožnja: {Format(status.Today)} od {Format(status.DailyLimit)}" +
                    (status.ExtendedDaysThisWeek > 0 ? $" (produženih dana ove nedelje: {status.ExtendedDaysThisWeek} od 2)" : ""),
                $"Ove nedelje: {Format(status.Week)} od 56 h",
                $"Dve nedelje: {Format(status.Fortnight)} od 90 h",
                status.WeeklyRestDueIn is { } due
                    ? due > TimeSpan.Zero ? $"Nedeljni odmor najkasnije za: {Format(due)}" : "Nedeljni odmor: trebalo je da počne"
                    : "Nedeljni odmor: telefon još nije video odmor od 24 h",
            };
            if (StandingFor is { } standing)
            {
                lines.Add($"Vozilo stoji: {Format(standing)}");
            }

            if (status.Warnings.Count > 0)
            {
                lines.Add(string.Empty);
                lines.AddRange(status.Warnings.Select(w => "• " + w.Text));
            }

            lines.Add(string.Empty);
            lines.Add("Procena po EU 561/2006 iz GPS brzine dok je tura ili navigacija uključena. Merodavan je tahograf.");
            return string.Join("\n", lines);
        }
    }

    public static string Format(TimeSpan time) => DrivingRules.Format(time);

    private void OnLocationUpdated(object? sender, Location location)
    {
        var now = location.Timestamp == default ? DateTimeOffset.Now : location.Timestamp.ToLocalTime();
        var speedKmh = location.Speed is { } mps and >= 0 ? mps * 3.6 : (double?)null;
        if (speedKmh is null)
        {
            return; // without speed the fix cannot tell driving from standing
        }

        bool raise;
        List<DrivePeriod> snapshot;
        lock (sync)
        {
            var gap = lastFixAt is { } previous ? now - previous : TimeSpan.Zero;
            lastFixAt = now;

            if (speedKmh > MovingKmh)
            {
                standingSince = null;
                if (gap > TimeSpan.Zero && gap <= MaxGap)
                {
                    var start = now - gap;
                    if (periods.Count > 0 && periods[^1].End >= start - TimeSpan.FromSeconds(1))
                    {
                        periods[^1] = periods[^1] with { End = now };
                    }
                    else
                    {
                        periods.Add(new DrivePeriod(start, now));
                    }
                }
            }
            else
            {
                standingSince ??= now;
            }

            raise = now - lastSaved >= TimeSpan.FromMinutes(1);
            if (raise)
            {
                lastSaved = now;
                periods.RemoveAll(p => p.End < now - Keep);
                Save(periods);
            }

            snapshot = periods.ToList();
        }

        if (raise)
        {
            Warn(DrivingRules.Evaluate(snapshot, now));
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    // Each warning once, until it is gone again (a break taken, a new day, a rest).
    private void Warn(DrivingStatus status)
    {
        var current = status.Warnings.Select(w => w.Key).ToHashSet();
        DrivingWarning? fresh;
        lock (sync)
        {
            warned.IntersectWith(current);
            fresh = status.Warnings.OrderByDescending(w => w.Exceeded).FirstOrDefault(w => !warned.Contains(w.Key));
            if (fresh is not null)
            {
                warned.Add(fresh.Key);
            }
        }

        if (fresh is not null)
        {
            LocalNotifications.Show(NotificationId, fresh.Exceeded ? "Vreme vožnje prekoračeno" : "Vreme vožnje", fresh.Text, "promap-alerts");
        }
    }

    private static List<DrivePeriod> Load()
    {
        try
        {
            var json = Preferences.Default.Get(StateKey, string.Empty);
            if (json.Length > 0 && JsonSerializer.Deserialize<List<DrivePeriod>>(json) is { } saved)
            {
                return saved;
            }
        }
        catch (JsonException)
        {
        }

        return [];
    }

    private static void Save(List<DrivePeriod> current)
        => Preferences.Default.Set(StateKey, JsonSerializer.Serialize(current));
}
