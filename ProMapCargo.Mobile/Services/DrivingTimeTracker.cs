using System.Text.Json;

namespace ProMapCargo.Mobile.Services;

/// <summary>
/// Driving and standing time of the day from the GPS speed: driving today, driving since the
/// last stop of 15 minutes or more, and how long the truck has been standing now. Only
/// figures for the driver (no legal rules or warnings). Counts while the GPS runs (trip or
/// navigation) and survives an app restart; a new day starts from zero.
/// </summary>
public sealed class DrivingTimeTracker
{
    private const double MovingKmh = 5;
    private static readonly TimeSpan BreakAfter = TimeSpan.FromMinutes(15);
    // A longer gap between fixes (GPS off, tunnel, app closed) is not counted as either.
    private static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(2);
    private const string StateKey = "driving_time.state_v1";

    private readonly object sync = new();
    private State state;
    private DateTimeOffset? lastFixAt;
    private DateTimeOffset lastSaved = DateTimeOffset.MinValue;

    private sealed record State(DateOnly Day, double DrivingTodaySeconds, double DrivingSinceBreakSeconds, DateTimeOffset? StandingSince);

    public DrivingTimeTracker(GpsTracker tracker)
    {
        state = Load();
        tracker.LocationUpdated += OnLocationUpdated;
    }

    /// <summary>The figures changed (at most once a minute).</summary>
    public event EventHandler? Changed;

    public TimeSpan DrivingToday => TimeSpan.FromSeconds(Current().DrivingTodaySeconds);

    public TimeSpan DrivingSinceBreak => TimeSpan.FromSeconds(Current().DrivingSinceBreakSeconds);

    /// <summary>How long the truck has been standing, or null while driving.</summary>
    public TimeSpan? StandingFor => Current().StandingSince is { } since ? DateTimeOffset.Now - since : null;

    public string Summary
    {
        get
        {
            var today = DrivingToday;
            if (today < TimeSpan.FromMinutes(1))
            {
                return "Danas bez vožnje";
            }

            return StandingFor is { } standing && standing >= TimeSpan.FromMinutes(1)
                ? $"Danas {Format(today)} · stoji {Format(standing)}"
                : $"Danas {Format(today)} · bez prekida {Format(DrivingSinceBreak)}";
        }
    }

    public string Details
    {
        get
        {
            var standing = StandingFor;
            return $"Vožnja danas: {Format(DrivingToday)}\n" +
                   $"Vožnja od poslednjeg stajanja dužeg od 15 min: {Format(DrivingSinceBreak)}\n" +
                   (standing is { } s ? $"Vozilo stoji: {Format(s)}\n" : "Vozilo je u vožnji\n") +
                   "\nRačuna se iz GPS brzine dok je tura ili navigacija uključena.";
        }
    }

    public static string Format(TimeSpan time)
        => time.TotalHours >= 1 ? $"{(int)time.TotalHours} h {time.Minutes:00} min" : $"{Math.Max(0, time.Minutes)} min";

    private State Current()
    {
        lock (sync)
        {
            return RollOver(state, DateTimeOffset.Now);
        }
    }

    private static State RollOver(State current, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        return current.Day == today ? current : new State(today, 0, 0, current.StandingSince);
    }

    private void OnLocationUpdated(object? sender, Location location)
    {
        var now = location.Timestamp == default ? DateTimeOffset.Now : location.Timestamp.ToLocalTime();
        var speedKmh = location.Speed is { } mps and >= 0 ? mps * 3.6 : (double?)null;
        if (speedKmh is null)
        {
            return; // without speed the fix cannot tell driving from standing
        }

        bool raise;
        lock (sync)
        {
            var current = RollOver(state, now);
            var gap = lastFixAt is { } previous ? now - previous : TimeSpan.Zero;
            lastFixAt = now;

            if (speedKmh > MovingKmh)
            {
                var seconds = gap > TimeSpan.Zero && gap <= MaxGap ? gap.TotalSeconds : 0;
                // Standing long enough counts as a break: the uninterrupted driving starts again.
                var sinceBreak = current.StandingSince is { } since && now - since >= BreakAfter
                    ? seconds
                    : current.DrivingSinceBreakSeconds + seconds;
                current = current with
                {
                    DrivingTodaySeconds = current.DrivingTodaySeconds + seconds,
                    DrivingSinceBreakSeconds = sinceBreak,
                    StandingSince = null,
                };
            }
            else if (current.StandingSince is null)
            {
                current = current with { StandingSince = now };
            }

            state = current;
            raise = now - lastSaved >= TimeSpan.FromMinutes(1);
            if (raise)
            {
                lastSaved = now;
                Save(current);
            }
        }

        if (raise)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private static State Load()
    {
        try
        {
            var json = Preferences.Default.Get(StateKey, string.Empty);
            if (json.Length > 0 && JsonSerializer.Deserialize<State>(json) is { } saved)
            {
                return saved;
            }
        }
        catch (JsonException)
        {
        }

        return new State(DateOnly.FromDateTime(DateTime.Now), 0, 0, null);
    }

    private static void Save(State current)
        => Preferences.Default.Set(StateKey, JsonSerializer.Serialize(current));
}
