using ProMapCargo.Api.Identity;

namespace ProMapCargo.Api.Services.Communication;

/// <summary>An account that can be written to, with its roles (names as stored).</summary>
public sealed record MessagePerson(Guid UserId, string Name, IReadOnlyList<string> Roles, string? PhotoUrl = null);

/// <summary>The last message and unread count of one conversation, seen from the signed-in user.</summary>
public sealed record ConversationSummary(Guid OtherUserId, string LastText, DateTimeOffset LastAt, bool LastFromMe, int Unread);

/// <summary>One row of "Poruke": who, what role, the last message and how many are unread.</summary>
/// <param name="PhotoUrl">The profile photo (api/files/..., needs sign-in), null without one.</param>
public sealed record MessageContact(Guid UserId, string Name, string Role, string? LastText, DateTimeOffset? LastAt, bool LastFromMe, int Unread, string? PhotoUrl = null);

/// <summary>
/// The list of everyone to write to: unread conversations first, then the most recent ones,
/// then everyone else by name. The role shown is the highest one the account has.
/// </summary>
public static class MessageContacts
{
    private static readonly string[] RoleOrder = [AppRoles.Master, AppRoles.Administrator, AppRoles.Dispatcher, "Moderator", AppRoles.Driver];

    public static IReadOnlyList<MessageContact> Build(IEnumerable<MessagePerson> people, IEnumerable<ConversationSummary> summaries)
    {
        var byUser = summaries.ToDictionary(x => x.OtherUserId);
        return people
            .Select(person => byUser.TryGetValue(person.UserId, out var s)
                ? new MessageContact(person.UserId, person.Name, RoleLabel(person.Roles), s.LastText, s.LastAt, s.LastFromMe, s.Unread, person.PhotoUrl)
                : new MessageContact(person.UserId, person.Name, RoleLabel(person.Roles), null, null, false, 0, person.PhotoUrl))
            .OrderByDescending(x => x.Unread > 0)
            .ThenByDescending(x => x.LastAt ?? DateTimeOffset.MinValue)
            .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static string RoleLabel(IReadOnlyList<string> roles)
    {
        var highest = RoleOrder.FirstOrDefault(roles.Contains) ?? roles.FirstOrDefault();
        return highest is null ? string.Empty : AppRoles.Label(highest);
    }
}
