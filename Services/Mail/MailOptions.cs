namespace ProMapCargo.Api.Services.Mail;

/// <summary>Configuration section "Mail" (secrets only in api.env / user secrets).</summary>
public sealed class MailOptions
{
    public SystemMailOptions System { get; set; } = new();
    public MailcowOptions Mailcow { get; set; } = new();
    public string BoxDomain { get; set; } = "rajcicrados.rs";
    public string BoxSuffix { get; set; } = ".promapcargo";
    public int QuotaMb { get; set; } = 1024;
    /// <summary>
    /// Shared by dev and live (api.env / .env): the password of a ProMap mailbox is derived from it,
    /// so both environments can connect the same mailbox. Empty = random password per mailbox.
    /// </summary>
    public string? BoxSecret { get; set; }
    /// <summary>IMAP/SMTP host of the ProMap boxes.</summary>
    public string BoxHost { get; set; } = "mail.rajcicrados.rs";
}

/// <summary>The app's own sender (password reset, confirmations, welcome mail).</summary>
public sealed class SystemMailOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string From { get; set; } = "promapcargo@rajcicrados.rs";
    public string FromName { get; set; } = "ProMap Cargo";
}

public sealed class MailcowOptions
{
    public string? BaseUrl { get; set; }
    public string? ApiKey { get; set; }
}
