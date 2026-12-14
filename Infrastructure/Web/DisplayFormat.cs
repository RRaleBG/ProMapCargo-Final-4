using System.Globalization;

namespace ProMapCargo.Api.Infrastructure.Web;

/// <summary>
/// How server-rendered pages write numbers and times: Serbian (Latin) formatting and the
/// company's local time (Europe/Belgrade), also when the server itself runs in UTC (Docker).
/// </summary>
public static class DisplayFormat
{
    public static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("sr-Latn-RS");

    private static readonly TimeZoneInfo Zone = FindZone();

    /// <summary>Belgrade: the calendar of the dispatch (days, weeks).</summary>
    public static TimeZoneInfo TimeZone => Zone;

    public static DateTimeOffset Local(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, Zone);

    /// <summary>Serbian count: Count(1, "klijent", "klijenta", "klijenata") = "1 klijent", 3 = "3 klijenta", 5 = "5 klijenata".</summary>
    public static string Count(int n, string one, string few, string many)
    {
        var last = n % 10;
        var lastTwo = n % 100;
        var word = last == 1 && lastTwo != 11 ? one : last is >= 2 and <= 4 && lastTwo is < 12 or > 14 ? few : many;
        return $"{n} {word}";
    }

    /// <summary>"14.11.2026. 15:24".</summary>
    public static string DateTime(DateTimeOffset? value)
        => value is { } v ? Local(v).ToString("dd.MM.yyyy. HH:mm", Culture) : "—";

    /// <summary>"15:24", or "14.11. 15:24" when not today.</summary>
    public static string Time(DateTimeOffset? value)
    {
        if (value is not { } v) return "—";
        var local = Local(v);
        return local.Date == Local(DateTimeOffset.UtcNow).Date
            ? local.ToString("HH:mm", Culture)
            : local.ToString("dd.MM. HH:mm", Culture);
    }

    /// <summary>"upravo", "pre 5 min", "pre 2 h", "pre 3 d".</summary>
    public static string Ago(DateTimeOffset? value)
    {
        if (value is not { } v) return "—";
        var minutes = Math.Max(0, (DateTimeOffset.UtcNow - v).TotalMinutes);
        return minutes < 1 ? "upravo"
            : minutes < 60 ? $"pre {minutes:0} min"
            : minutes < 1440 ? $"pre {minutes / 60:0} h"
            : $"pre {minutes / 1440:0} d";
    }

    public static string Number(double? value, int decimals = 0, string? unit = null)
        => value is { } v ? v.ToString("N" + decimals, Culture) + (unit is null ? "" : " " + unit) : "—";

    public static string Number(decimal? value, int decimals = 0, string? unit = null)
        => value is { } v ? v.ToString("N" + decimals, Culture) + (unit is null ? "" : " " + unit) : "—";

    /// <summary>"12 km" / "850 m".</summary>
    public static string Distance(double? meters)
        => meters is not { } m ? "—" : m >= 1000 ? Number(m / 1000, m >= 10000 ? 0 : 1, "km") : Number(m, 0, "m");

    private static TimeZoneInfo FindZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Europe/Belgrade");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Central European Standard Time");
        }
    }
}
