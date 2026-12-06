using ProMapCargo.OfflineRouting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Communication;

/// <summary>A photo, video or document sent with a private message.</summary>
/// <param name="Url">Where the two people of the conversation get it (api/messages/attachments/{messageId}).</param>
/// <param name="Kind">"image", "video", "pdf" or "file" (added 2026-12-06; IsImage stays for older apps).</param>
public sealed record DirectAttachmentDto(string Name, string ContentType, long SizeBytes, bool IsImage, string Url, string Kind = "file");

/// <summary>A private message as the phone and the web show it; Text is empty when only a file was sent.</summary>
public sealed record DirectMessageDto(Guid Id, Guid SenderUserId, Guid RecipientUserId, string? SenderName, string Text, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt, DirectAttachmentDto? Attachment = null);

/// <summary>Live answer: the other side read my messages up to now.</summary>
public sealed record DirectMessagesReadDto(Guid ReaderUserId, DateTimeOffset ReadAt);

/// <summary>
/// Private messages between any two accounts of the company: the list of everyone to write to,
/// one conversation, send (text, photo, document), read. Live over SignalR: "userMessage" to
/// both accounts' groups (every device of each), "userMessagesRead" to the writer when the
/// other side reads. A file is given only to the two people of its conversation.
/// </summary>
public interface IUserMessageService
{
    Task<IReadOnlyList<MessageContact>> ContactsAsync(CancellationToken ct);

    Task<IReadOnlyList<DirectMessageDto>> ConversationAsync(Guid otherUserId, CancellationToken ct);

    Task<DirectMessageDto> SendAsync(Guid recipientUserId, string? text, CancellationToken ct);

    /// <summary>A photo or document (PDF), with an optional text under it.</summary>
    Task<DirectMessageDto> SendFileAsync(Guid recipientUserId, IFormFile? file, string? text, CancellationToken ct);

    /// <summary>The file of a message, for its sender or recipient only.</summary>
    Task<(string Path, string ContentType, string FileName)> AttachmentAsync(Guid messageId, CancellationToken ct);

    Task ReadAsync(Guid otherUserId, CancellationToken ct);

    Task<int> UnreadAsync(CancellationToken ct);
}

public sealed class UserMessageService(ProMapCargoDbContext db, ICurrentUserContext current, IHubContext<NavigationHub> hub, FileStorageService files) : IUserMessageService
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
        var lastMessages = await db.UserMessages.AsNoTracking()
            .Where(x => x.CompanyId == company && (x.SenderUserId == me || x.RecipientUserId == me))
            .GroupBy(x => x.SenderUserId == me ? x.RecipientUserId : x.SenderUserId)
            .Select(g => new
            {
                Other = g.Key,
                Last = g.OrderByDescending(x => x.CreatedAt)
                    .Select(x => new { x.Text, x.AttachmentContentType, x.AttachmentName, x.CreatedAt, FromMe = x.SenderUserId == me })
                    .First(),
                Unread = g.Count(x => x.RecipientUserId == me && x.ReadAt == null),
            })
            .ToListAsync(ct);
        var summaries = lastMessages.Select(x => new ConversationSummary(
            x.Other,
            MessagePreview.Of(x.Last.Text, x.Last.AttachmentContentType, x.Last.AttachmentName),
            x.Last.CreatedAt,
            x.Last.FromMe,
            x.Unread));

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
        var clean = CleanText(text);
        if (clean.Length == 0)
        {
            throw new ValidationException("Poruka je prazna.");
        }

        var message = await NewMessageAsync(recipientUserId, clean, ct);
        return await SaveAndSendAsync(message, ct);
    }

    public async Task<DirectMessageDto> SendFileAsync(Guid recipientUserId, IFormFile? file, string? text, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            throw new ValidationException("Izaberite fotografiju ili fajl.");
        }

        var message = await NewMessageAsync(recipientUserId, CleanText(text), ct);
        StoredFile stored;
        try
        {
            stored = await files.SaveAsync(file, message.CompanyId, allowVideo: true, ct)
                     ?? throw new ValidationException("Izaberite fotografiju ili fajl.");
        }
        catch (ArgumentException ex) when (ex is not ValidationException)
        {
            // Too large, or not a photo / video / PDF (FileStorageService checks the content).
            throw new ValidationException(ex.Message);
        }

        message.AttachmentFileId = stored.Id;
        message.AttachmentName = string.IsNullOrWhiteSpace(stored.FileName) ? "fajl" : stored.FileName[..Math.Min(stored.FileName.Length, 255)];
        message.AttachmentContentType = stored.ContentType;
        message.AttachmentSizeBytes = stored.SizeBytes;
        return await SaveAndSendAsync(message, ct);
    }

    public async Task<(string Path, string ContentType, string FileName)> AttachmentAsync(Guid messageId, CancellationToken ct)
    {
        var (company, me) = Me();
        var message = await db.UserMessages.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == messageId && x.CompanyId == company && (x.SenderUserId == me || x.RecipientUserId == me), ct);
        var stored = message?.AttachmentFileId is Guid fileId
            ? await db.StoredFiles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == fileId && x.CompanyId == company, ct)
            : null;
        var path = stored is null ? null : files.FullPath(stored);
        return stored is not null && File.Exists(path)
            ? (path, stored.ContentType, message!.AttachmentName ?? stored.FileName)
            : throw new NotFoundException("NotFound", "Fajl nije pronađen.");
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

    private static string CleanText(string? text)
    {
        var clean = text?.Trim() ?? string.Empty;
        return clean.Length > MaxLength ? clean[..MaxLength] : clean;
    }

    private async Task<UserMessage> NewMessageAsync(Guid recipientUserId, string text, CancellationToken ct)
    {
        var (company, me) = Me();
        if (recipientUserId == me)
        {
            throw new ValidationException("Poruka se ne šalje samom sebi.");
        }

        if (!await ActivePeople(company).AnyAsync(x => x.Id == recipientUserId, ct))
        {
            throw new NotFoundException("NotFound", "Primalac nije pronađen.");
        }

        return new UserMessage
        {
            Id = Guid.NewGuid(),
            CompanyId = company,
            SenderUserId = me,
            RecipientUserId = recipientUserId,
            Text = text,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private async Task<DirectMessageDto> SaveAndSendAsync(UserMessage message, CancellationToken ct)
    {
        db.UserMessages.Add(message);
        await db.SaveChangesAsync(ct);

        var senderName = await db.Users.AsNoTracking().Where(x => x.Id == message.SenderUserId).Select(x => x.DisplayName).FirstOrDefaultAsync(ct);
        var dto = ToDto(message, senderName);
        await hub.Clients.Groups(NavigationHub.UserGroup(message.SenderUserId), NavigationHub.UserGroup(message.RecipientUserId)).SendAsync("userMessage", dto, ct);
        return dto;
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
        => new(
            x.Id,
            x.SenderUserId,
            x.RecipientUserId,
            senderName,
            x.Text,
            x.CreatedAt,
            x.ReadAt,
            x.AttachmentFileId is null
                ? null
                : new DirectAttachmentDto(
                    x.AttachmentName ?? "fajl",
                    x.AttachmentContentType ?? "application/octet-stream",
                    x.AttachmentSizeBytes ?? 0,
                    MessagePreview.IsImage(x.AttachmentContentType),
                    $"/api/messages/attachments/{x.Id}",
                    MessageContent.Kind(x.AttachmentContentType)));
}
