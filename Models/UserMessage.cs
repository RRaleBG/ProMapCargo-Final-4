namespace ProMapCargo.Api.Models;

/// <summary>
/// A private message between two accounts of the same company (anyone to anyone: driver,
/// dispatcher, administrator). The older driver-to-dispatch chat stays in driver_chat_messages.
/// </summary>
public sealed class UserMessage
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid SenderUserId { get; set; }
    public Guid RecipientUserId { get; set; }
    /// <summary>The message text; empty when only a file was sent.</summary>
    public string Text { get; set; } = "";
    /// <summary>A photo or document sent with the message (stored_files, company folder).</summary>
    public Guid? AttachmentFileId { get; set; }
    public string? AttachmentName { get; set; }
    public string? AttachmentContentType { get; set; }
    public long? AttachmentSizeBytes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>When the recipient read it (null: unread).</summary>
    public DateTimeOffset? ReadAt { get; set; }
}
