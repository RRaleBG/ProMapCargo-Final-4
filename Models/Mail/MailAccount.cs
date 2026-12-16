namespace ProMapCargo.Api.Models.Mail;

public enum MailSecurity
{
    SslOnConnect,
    StartTls,
    None
}

/// <summary>
/// One IMAP/SMTP mailbox a user connected in Moj nalog (a ProMap mailcow box or Gmail, Yahoo, ...).
/// Only its owner sees it; the password is kept encrypted (MailPasswordProtector).
/// </summary>
public sealed class MailAccount
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid CompanyId { get; set; }
    public string DisplayName { get; set; } = "";
    public string Address { get; set; } = "";
    /// <summary>Preset key: promap, gmail, yahoo, outlook, other.</summary>
    public string Provider { get; set; } = "other";
    public string ImapHost { get; set; } = "";
    public int ImapPort { get; set; } = 993;
    public MailSecurity ImapSecurity { get; set; } = MailSecurity.SslOnConnect;
    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 587;
    public MailSecurity SmtpSecurity { get; set; } = MailSecurity.StartTls;
    public string UserName { get; set; } = "";
    public string ProtectedPassword { get; set; } = "";
    public string? SignatureHtml { get; set; }
    /// <summary>Wrap sent mail in the ProMap template by default.</summary>
    public bool UseTemplate { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>A mailbox the app created on mailcow for this user.</summary>
    public bool IsProMapBox { get; set; }
    public DateTimeOffset? LastSyncAt { get; set; }
    public string? LastError { get; set; }
    /// <summary>Failed syncs in a row; at 5 the account waits until it is saved again.</summary>
    public int FailureCount { get; set; }
    /// <summary>Unread messages in the inbox after the last sync.</summary>
    public int UnreadCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
