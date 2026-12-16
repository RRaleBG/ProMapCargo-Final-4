namespace ProMapCargo.Api.Models.Mail;

/// <summary>
/// Cached headers of one mail; the body is fetched from the server the first time it is opened.
/// </summary>
public sealed class MailMessage
{
    public Guid Id { get; set; }
    public Guid FolderId { get; set; }
    public Guid AccountId { get; set; }
    public uint Uid { get; set; }
    public string? MessageId { get; set; }
    public string? InReplyTo { get; set; }
    public string FromName { get; set; } = "";
    public string FromAddress { get; set; } = "";
    public string ToList { get; set; } = "";
    public string? CcList { get; set; }
    public string Subject { get; set; } = "";
    public DateTimeOffset Date { get; set; }
    public bool Seen { get; set; }
    public bool Flagged { get; set; }
    public bool Answered { get; set; }
    public bool HasAttachments { get; set; }
    public int Size { get; set; }
    public string Snippet { get; set; } = "";
    public string? BodyHtml { get; set; }
    public string? BodyText { get; set; }
    /// <summary>Attachments and inline images of the fetched body (JSON list of RemoteAttachment).</summary>
    public string? AttachmentsJson { get; set; }
    /// <summary>The References header of the fetched body, for replies.</summary>
    public string? References { get; set; }
    public DateTimeOffset? BodyFetchedAt { get; set; }
}
