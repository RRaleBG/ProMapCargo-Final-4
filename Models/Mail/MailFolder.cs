namespace ProMapCargo.Api.Models.Mail;

/// <summary>A synced IMAP folder (Inbox, Sent, Drafts, Trash, Archive) and how far it was read.</summary>
public sealed class MailFolder
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string FullName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    /// <summary>inbox, sent, drafts, trash, archive or junk.</summary>
    public string? SpecialUse { get; set; }
    public uint UidValidity { get; set; }
    public uint LastUid { get; set; }
    public int UnreadCount { get; set; }
    public int TotalCount { get; set; }
}
