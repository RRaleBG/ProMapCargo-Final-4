using ProMapCargo.Api.Infrastructure.Web;

namespace ProMapCargo.Api.Services.Fleet;

public enum ServiceState
{
    /// <summary>No interval set, or no starting point (no service entry and no odometer).</summary>
    Unknown,
    Ok,
    Soon,
    Overdue,
}

/// <summary>The next regular service of a vehicle and how far away it is.</summary>
public sealed record ServiceDue(
    ServiceState State,
    int? DueKm,
    DateOnly? DueDate,
    int? KmLeft,
    int? DaysLeft,
    DateOnly? LastServiceDate,
    int? LastServiceKm)
{
    /// <summary>"za 4.200 km / 23 dana", "kasni 1.500 km", for the pages and the alert.</summary>
    public string Text
    {
        get
        {
            var parts = new List<string>();
            if (KmLeft is { } km) parts.Add(km >= 0 ? $"za {Km(km)} km" : $"kasni {Km(-km)} km");
            if (DaysLeft is { } days) parts.Add(days >= 0 ? $"za {days} dana" : $"kasni {-days} dana");
            return parts.Count == 0 ? "unesite poslednji servis sa kilometražom" : string.Join(" / ", parts);
        }
    }

    private static string Km(int value) => value.ToString("N0", DisplayFormat.Culture);
}

/// <summary>
/// Regular service by km and by date (W2): the next service is the interval after the last
/// service entry (ServiceMinor / ServiceMajor in the vehicle log), whichever comes first.
/// Km are counted from the last service entry with an odometer reading; months from the last
/// service, or from when the vehicle was entered when it has none yet. "Soon" is <see cref="SoonKm"/> or
/// <see cref="SoonDays"/> before it.
/// </summary>
public static class MaintenancePlan
{
    public const int SoonKm = 2000;
    public const int SoonDays = 30;

    public static ServiceDue Next(
        int? intervalKm,
        int? intervalMonths,
        int? odometerKm,
        DateOnly today,
        DateOnly? lastServiceDate,
        int? lastServiceKm,
        DateOnly vehicleSince)
    {
        if (intervalKm is not > 0 && intervalMonths is not > 0)
        {
            return new ServiceDue(ServiceState.Unknown, null, null, null, null, lastServiceDate, lastServiceKm);
        }

        int? dueKm = null, kmLeft = null, daysLeft = null;
        DateOnly? dueDate = null;

        if (intervalKm is > 0 && lastServiceKm is { } fromKm)
        {
            dueKm = fromKm + intervalKm.Value;
            if (odometerKm is { } now)
            {
                kmLeft = dueKm - now;
            }
        }

        if (intervalMonths is > 0)
        {
            dueDate = (lastServiceDate ?? vehicleSince).AddMonths(intervalMonths.Value);
            daysLeft = dueDate.Value.DayNumber - today.DayNumber;
        }

        var state = kmLeft is null && daysLeft is null
            ? ServiceState.Unknown
            : kmLeft < 0 || daysLeft < 0
                ? ServiceState.Overdue
                : kmLeft <= SoonKm || daysLeft <= SoonDays
                    ? ServiceState.Soon
                    : ServiceState.Ok;

        return new ServiceDue(state, dueKm, dueDate, kmLeft, daysLeft, lastServiceDate, lastServiceKm);
    }
}
