namespace ProMapCargo.Mobile.Models;

// Mail on the phone: the same api/mail the web /mail page uses (MailController). Accounts are
// connected on the web (Moj nalog -> Mail nalozi); the phone reads, answers and writes.

public sealed record MailFolderInfo(string Kind, string Name, int Unread, int Total);

public sealed record MailAccountInfo(
    Guid Id, string DisplayName, string Address, bool IsDefault, bool UseTemplate, bool HasSignature,
    int Unread, string? LastError, bool Paused, DateTimeOffset? LastSyncAt, IReadOnlyList<MailFolderInfo> Folders);

public sealed record MailListEntry(
    Guid Id, Guid AccountId, string AccountAddress, string FromName, string FromAddress, string To,
    string Subject, string Snippet, DateTimeOffset Date, bool Seen, bool Flagged, bool Answered, bool HasAttachments);

public sealed record MailListPage(IReadOnlyList<MailListEntry> Items, int Total, int Page, int PageSize);

public sealed record MailAttachmentInfo(int Index, string FileName, string ContentType, long Size, string? ContentId);

public sealed record MailMessageDetail(
    Guid Id, Guid AccountId, string AccountAddress, string? Folder,
    string FromName, string FromAddress, string To, string? Cc, string Subject, DateTimeOffset Date,
    bool Seen, bool Flagged, IReadOnlyList<MailAttachmentInfo> Attachments, string? BodyError,
    bool HasRemoteImages, string? QuoteText, string? MessageId);

/// <summary>A file picked for a new mail.</summary>
public sealed record MailOutgoingFile(string FileName, string ContentType, Func<Task<Stream>> Open);
