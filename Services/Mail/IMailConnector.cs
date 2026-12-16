using MimeKit;
using ProMapCargo.Api.Models.Mail;

namespace ProMapCargo.Api.Services.Mail;

public sealed record MailServerSettings(
    string ImapHost, int ImapPort, MailSecurity ImapSecurity,
    string SmtpHost, int SmtpPort, MailSecurity SmtpSecurity,
    string UserName, string Password);

/// <summary>An IMAP folder; SpecialUse is inbox, sent, drafts, trash, archive or junk.</summary>
public sealed record RemoteFolder(string FullName, string Name, string? SpecialUse);

/// <summary>What the cache knows about a folder: the sync continues after LastUid.</summary>
public sealed record FolderCursor(uint UidValidity, uint LastUid, uint MinUid);

public sealed record RemoteSummary(
    uint Uid, string? MessageId, string? InReplyTo,
    string FromName, string FromAddress, string To, string? Cc,
    string Subject, DateTimeOffset Date,
    bool Seen, bool Flagged, bool Answered, bool HasAttachments, int Size, string Snippet);

public sealed record RemoteFlags(uint Uid, bool Seen, bool Flagged, bool Answered);

/// <summary>
/// One synced folder: new messages after the cursor (or the newest ones on the first run),
/// current flags of the cached range, and every UID still on the server.
/// </summary>
public sealed record RemoteFolderState(
    RemoteFolder Folder, uint UidValidity,
    IReadOnlyList<RemoteSummary> New, IReadOnlyList<RemoteFlags> Flags, IReadOnlySet<uint> AllUids,
    int Unread, int Total);

public sealed record RemoteAttachment(int Index, string FileName, string ContentType, long Size, string? ContentId);

public sealed record RemoteBody(string? Html, string? Text, IReadOnlyList<RemoteAttachment> Attachments, string? References);

public sealed record RemoteAttachmentContent(byte[] Content, string FileName, string ContentType);

/// <summary>IMAP/SMTP access to one mail account (MailKitConnector; a fake in the tests).</summary>
public interface IMailConnector
{
    /// <summary>Signs in to IMAP and SMTP; throws with the server's reason when it fails.</summary>
    Task TestAsync(MailServerSettings settings, CancellationToken ct);

    /// <summary>
    /// Inbox, Sent, Drafts, Trash and Archive (special-use or usual names) in one connection.
    /// A folder missing from <paramref name="known"/> or with another UIDVALIDITY is read from
    /// scratch: its newest <paramref name="firstRunLimit"/> messages.
    /// </summary>
    Task<IReadOnlyList<RemoteFolderState>> SyncAsync(MailServerSettings settings, IReadOnlyDictionary<string, FolderCursor> known, int firstRunLimit, CancellationToken ct);

    Task<RemoteBody> GetBodyAsync(MailServerSettings settings, string folder, uint uid, CancellationToken ct);

    Task SetFlagsAsync(MailServerSettings settings, string folder, uint uid, bool? seen, bool? flagged, CancellationToken ct);

    /// <summary>Moves a message to another folder (Trash, Archive).</summary>
    Task MoveAsync(MailServerSettings settings, string folder, uint uid, string targetFolder, CancellationToken ct);

    /// <summary>Sends over SMTP and keeps a copy (seen) in <paramref name="sentFolder"/> when given.</summary>
    /// <summary>Sends over SMTP (throws when it was not sent); false when only the copy to Sent failed.</summary>
    Task<bool> SendAsync(MailServerSettings settings, MimeMessage message, string? sentFolder, CancellationToken ct);

    Task<RemoteAttachmentContent?> GetAttachmentAsync(MailServerSettings settings, string folder, uint uid, int index, CancellationToken ct);
}
