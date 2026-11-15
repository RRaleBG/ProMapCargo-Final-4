using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Communication;

/// <summary>
/// One thing the signed-in user should be told about, shown by the phone as a notification
/// also while the app is closed (the phone asks for the feed in the background).
/// </summary>
/// <param name="Kind">"alert", "message", "trip", "route", "cost", "approval": the phone picks the channel by it.</param>
public sealed record UserNotification(string Id, string Kind, string Title, string Text, DateTimeOffset At);

/// <summary>Answer of GET api/mobile/notifications: what is new since "after", and the moment to ask from next time.</summary>
public sealed record UserNotificationFeed(DateTimeOffset Now, IReadOnlyList<UserNotification> Items);

public interface INotificationFeed
{
    Task<UserNotificationFeed> SinceAsync(DateTimeOffset? after, CancellationToken ct);
}

/// <summary>
/// What is new for the signed-in user, by what he is in charge of:
/// - a driver: a trip given to him, a route sent by dispatch, a message from dispatch;
/// - whoever may read alerts or runs dispatch: new operational alerts, messages from drivers;
/// - whoever manages finance: costs waiting for approval;
/// - an Administrator or Master: registrations waiting for a role.
/// Nothing is stored about what was sent: the phone remembers the last moment it asked.
/// </summary>
public sealed class NotificationFeed(ProMapCargoDbContext db, ICurrentUserContext current) : INotificationFeed
{
    // A phone that was off for days does not get a wall of old notifications.
    private static readonly TimeSpan Oldest = TimeSpan.FromHours(24);
    private const int MaxPerKind = 10;

    public async Task<UserNotificationFeed> SinceAsync(DateTimeOffset? after, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var company = current.CompanyId ?? throw new UnauthorizedAccessException();
        var userId = current.UserId ?? throw new UnauthorizedAccessException();
        var since = after is { } asked && asked > now - Oldest ? asked : now - Oldest;
        var items = new List<UserNotification>();

        var driver = await db.Drivers.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == company && x.UserId == userId, ct);
        if (driver is not null)
        {
            var trips = await db.Trips.AsNoTracking()
                .Where(x => x.CompanyId == company && x.DriverId == driver.Id && x.CreatedAt > since &&
                            (x.Status == TripStatus.Planned || x.Status == TripStatus.Active))
                .OrderByDescending(x => x.CreatedAt).Take(MaxPerKind).ToListAsync(ct);
            items.AddRange(trips.Select(x => new UserNotification($"trip:{x.Id}", "trip", "Nova tura", $"Dodeljena vam je tura {x.TripNumber}. Otvorite aplikaciju za stanice i rutu.", x.CreatedAt)));

            var routes = await db.RouteDispatches.AsNoTracking()
                .Where(x => x.CompanyId == company && x.DriverId == driver.Id && x.CreatedAt > since &&
                            (x.Status == RouteDispatchStatus.Pending || x.Status == RouteDispatchStatus.Sent))
                .OrderByDescending(x => x.CreatedAt).Take(MaxPerKind).ToListAsync(ct);
            items.AddRange(routes.Select(x => new UserNotification($"route:{x.Id}", "route", "Ruta od dispečera", "Dispečer vam je poslao rutu. Prihvatite je ili odbijte u aplikaciji.", x.CreatedAt)));

            var fromDispatch = await db.DriverChatMessages.AsNoTracking()
                .Where(x => x.CompanyId == company && x.DriverId == driver.Id && !x.FromDriver && x.ReadAt == null && x.CreatedAt > since)
                .OrderByDescending(x => x.CreatedAt).Take(MaxPerKind).ToListAsync(ct);
            items.AddRange(fromDispatch.Select(x => new UserNotification($"message:{x.Id}", "message", $"Poruka: {x.SenderName ?? "dispečer"}", Short(x.Text), x.CreatedAt)));
        }

        var dispatch = current.Can("dispatch.manage") || current.Can("trips.manage");
        if (dispatch || current.Can("alerts.manage"))
        {
            var alerts = await db.OperationalAlerts.AsNoTracking()
                .Where(x => x.CompanyId == company && x.Status == "Open" && x.CreatedAt > since)
                .OrderByDescending(x => x.CreatedAt).Take(MaxPerKind).ToListAsync(ct);
            var vehicleIds = alerts.Where(x => x.VehicleId != null).Select(x => x.VehicleId!.Value).Distinct().ToList();
            var registrations = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == company && vehicleIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.Registration, ct);
            items.AddRange(alerts.Select(x => new UserNotification(
                $"alert:{x.Id}",
                "alert",
                $"{SeverityLabel(x.Severity)}: {x.Type}" + (x.VehicleId is { } v && registrations.TryGetValue(v, out var registration) ? $" · {registration}" : ""),
                Short(x.Message),
                x.CreatedAt)));
        }

        if (dispatch)
        {
            var fromDrivers = await db.DriverChatMessages.AsNoTracking()
                .Where(x => x.CompanyId == company && x.FromDriver && x.ReadAt == null && x.CreatedAt > since)
                .OrderByDescending(x => x.CreatedAt).Take(MaxPerKind).ToListAsync(ct);
            items.AddRange(fromDrivers.Select(x => new UserNotification($"message:{x.Id}", "message", $"Poruka: {x.SenderName ?? "vozač"}", Short(x.Text), x.CreatedAt)));
        }

        if (current.Can("finance.manage") || current.Can("dispatch.manage"))
        {
            var costs = await db.TransportCosts.AsNoTracking()
                .Where(x => x.CompanyId == company && x.Status == TransportCostStatus.Pending && x.CreatedAt > since)
                .OrderByDescending(x => x.CreatedAt).Take(MaxPerKind).ToListAsync(ct);
            items.AddRange(costs.Select(x => new UserNotification($"cost:{x.Id}", "cost", "Trošak čeka odobrenje", $"{CostLabels.Category(x.Category.ToString())}: {DisplayFormat.Number(x.Amount, 2, x.Currency)}", x.CreatedAt)));
        }

        if (current.IsAdministrator)
        {
            var waiting = await db.Users.AsNoTracking()
                .Where(x => x.CompanyId == null && x.IsActive && x.CreatedAt > since && !db.UserRoles.Any(role => role.UserId == x.Id))
                .OrderByDescending(x => x.CreatedAt).Take(MaxPerKind).ToListAsync(ct);
            items.AddRange(waiting.Select(x => new UserNotification($"approval:{x.Id}", "approval", "Nalog čeka odobrenje", $"{(string.IsNullOrWhiteSpace(x.DisplayName) ? x.Email : x.DisplayName)} se registrovao i čeka dodelu uloge.", x.CreatedAt)));
        }

        return new UserNotificationFeed(now, items.OrderBy(x => x.At).ToList());
    }

    private static string Short(string text) => text.Length <= 160 ? text : text[..157] + "…";

    private static string SeverityLabel(string severity) => severity switch
    {
        "Critical" => "Kritično",
        "High" => "Visoko",
        "Medium" => "Srednje",
        _ => "Upozorenje",
    };
}
