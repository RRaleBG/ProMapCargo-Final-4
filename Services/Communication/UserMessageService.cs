using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Communication;

/// <summary>A private message as the phone shows it.</summary>
public sealed record DirectMessageDto(Guid Id, Guid SenderUserId, Guid RecipientUserId, string? SenderName, string Text, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);

/// <summary>Live answer: the other side read my messages up to now.</summary>
public sealed record DirectMessagesReadDto(Guid ReaderUserId, DateTimeOffset ReadAt);

/// <summary>
/// Private messages between any two accounts of the company: the list of everyone to write to,
/// one conversation, send, read. Live over SignalR: "userMessage" to both accounts' groups
/// (every device of each), "userMessagesRead" to the writer when the other side reads.
/// </summary>
public interface IUserMessageService
{
    Task<IReadOnlyList<MessageContact>> ContactsAsync(CancellationToken ct);

    Task<IReadOnlyList<DirectMessageDto>> ConversationAsync(Guid otherUserId, CancellationToken ct);

    Task<DirectMessageDto> SendAsync(Guid recipientUserId, string? text, CancellationToken ct);

    Task ReadAsync(Guid otherUserId, CancellationToken ct);

    Task<int> UnreadAsync(CancellationToken ct);
}

public sealed class UserMessageService(ProMapCargoDbContext db, ICurrentUserContext current, IHubContext<NavigationHub> hub) : IUserMessageService
{
    private const int MaxLength = 2000;
    private const int ConversationTake = 300;

    public async Task<IReadOnlyList<MessageContact>> ContactsAsync(CancellationToken ct)
    {
        var (company, me) = Me();
        var people = await ActivePeople(company)
            .Where(x => x.Id != me)
            .Select(x => new { x.Id, x.DisplayName, x.Email, x.ProfileImageUrl })
            .ToListAsync(ct);
        var ids = people.Select(x => x.Id).ToList();
        var roles = await (from userRole in db.UserRoles
                           join role in db.Roles on userRole.RoleId equals role.Id
                           where ids.Contains(userRole.UserId)
                           select new { userRole.UserId, role.Name })
            .ToListAsync(ct);
        var summaries = await db.UserMessages.AsNoTracking()
            .Where(x => x.CompanyId == company && (x.SenderUserId == me || x.RecipientUserId == me))
            .GroupBy(x => x.SenderUserId == me ? x.RecipientUserId : x.SenderUserId)
            .Select(g => new ConversationSummary(
                g.Key,
                g.OrderByDescending(x => x.CreatedAt).Select(x => x.Text).First(),
                g.Max(x => x.CreatedAt),
                g.OrderByDescending(x => x.CreatedAt).Select(x => x.SenderUserId == me).First(),
                g.Count(x => x.RecipientUserId == me && x.ReadAt == null)))
            .ToListAsync(ct);

        return MessageContacts.Build(
            people.Select(x => new MessagePerson(
                x.Id,
                string.IsNullOrWhiteSpace(x.DisplayName) ? x.Email ?? "Korisnik" : x.DisplayName,
                roles.Where(r => r.UserId == x.Id && r.Name != null).Select(r => r.Name!).ToList(),
                x.ProfileImageUrl)),
            summaries);
    }

    public async Task<IReadOnlyList<DirectMessageDto>> ConversationAsync(Guid otherUserId, CancellationToken ct)
    {
        var (company, me) = Me();
        var messages = (await Between(company, me, otherUserId)
                .OrderByDescending(x => x.CreatedAt)
                .Take(ConversationTake)
                .ToListAsync(ct))
            .OrderBy(x => x.CreatedAt)
            .ToList();
        var senders = messages.Select(x => x.SenderUserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(x => senders.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.DisplayName, ct);
        return messages.Select(x => ToDto(x, names.GetValueOrDefault(x.SenderUserId))).ToList();
    }

    public async Task<DirectMessageDto> SendAsync(Guid recipientUserId, string? text, CancellationToken ct)
    {
        var (company, me) = Me();
        var clean = text?.Trim() ?? string.Empty;
        if (clean.Length == 0)
        {
            throw new ValidationException("Poruka je prazna.");
        }

        if (clean.Length > MaxLength)
        {
            clean = clean[..MaxLength];
        }

        if (recipientUserId == me)
        {
            throw new ValidationException("Poruka se ne šalje samom sebi.");
        }

        if (!await ActivePeople(company).AnyAsync(x => x.Id == recipientUserId, ct))
        {
            throw new NotFoundException("NotFound", "Primalac nije pronađen.");
        }

        var message = new UserMessage
        {
            Id = Guid.NewGuid(),
            CompanyId = company,
            SenderUserId = me,
            RecipientUserId = recipientUserId,
            Text = clean,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.UserMessages.Add(message);
        await db.SaveChangesAsync(ct);

        var senderName = await db.Users.AsNoTracking().Where(x => x.Id == me).Select(x => x.DisplayName).FirstOrDefaultAsync(ct);
        var dto = ToDto(message, senderName);
        await hub.Clients.Groups(NavigationHub.UserGroup(me), NavigationHub.UserGroup(recipientUserId)).SendAsync("userMessage", dto, ct);
        return dto;
    }

    public async Task ReadAsync(Guid otherUserId, CancellationToken ct)
    {
        var (company, me) = Me();
        var now = DateTimeOffset.UtcNow;
        var changed = await db.UserMessages
            .Where(x => x.CompanyId == company && x.SenderUserId == otherUserId && x.RecipientUserId == me && x.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReadAt, now), ct);
        if (changed > 0)
        {
            await hub.Clients.Group(NavigationHub.UserGroup(otherUserId)).SendAsync("userMessagesRead", new DirectMessagesReadDto(me, now), ct);
        }
    }

    public Task<int> UnreadAsync(CancellationToken ct)
    {
        var (company, me) = Me();
        return db.UserMessages.CountAsync(x => x.CompanyId == company && x.RecipientUserId == me && x.ReadAt == null, ct);
    }

    // Everyone who can be written to: an active account of the company that was given a role.
    private IQueryable<ApplicationUser> ActivePeople(Guid company)
        => db.Users.AsNoTracking().Where(x => x.CompanyId == company && x.IsActive && db.UserRoles.Any(r => r.UserId == x.Id));

    private IQueryable<UserMessage> Between(Guid company, Guid me, Guid other)
        => db.UserMessages.AsNoTracking().Where(x => x.CompanyId == company &&
            ((x.SenderUserId == me && x.RecipientUserId == other) || (x.SenderUserId == other && x.RecipientUserId == me)));

    private (Guid Company, Guid Me) Me()
        => current.CompanyId is Guid company && current.UserId is Guid me
            ? (company, me)
            : throw new PermissionDeniedException();

    private static DirectMessageDto ToDto(UserMessage x, string? senderName)
        => new(x.Id, x.SenderUserId, x.RecipientUserId, senderName, x.Text, x.CreatedAt, x.ReadAt);
}
