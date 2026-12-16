using ProMapCargo.Api.Models.Mail;

namespace ProMapCargo.Api.Services.Mail;

public sealed record MailProviderPreset(
    string Key, string Label,
    string ImapHost, int ImapPort, MailSecurity ImapSecurity,
    string SmtpHost, int SmtpPort, MailSecurity SmtpSecurity,
    string? Hint);

/// <summary>Server settings of the common providers, so the user types only address and password.</summary>
public static class MailProviderPresets
{
    public static readonly IReadOnlyList<MailProviderPreset> All =
    [
        new("promap", "ProMap mail", "mail.rajcicrados.rs", 993, MailSecurity.SslOnConnect, "mail.rajcicrados.rs", 587, MailSecurity.StartTls,
            null),
        new("gmail", "Gmail", "imap.gmail.com", 993, MailSecurity.SslOnConnect, "smtp.gmail.com", 587, MailSecurity.StartTls,
            "Gmail traži lozinku za aplikaciju: Google nalog · Bezbednost · Verifikacija u 2 koraka · Lozinke za aplikacije."),
        new("yahoo", "Yahoo", "imap.mail.yahoo.com", 993, MailSecurity.SslOnConnect, "smtp.mail.yahoo.com", 587, MailSecurity.StartTls,
            "Yahoo traži lozinku za aplikaciju: Account Info · Account Security · Generate app password."),
        new("outlook", "Outlook.com / Hotmail", "outlook.office365.com", 993, MailSecurity.SslOnConnect, "smtp-mail.outlook.com", 587, MailSecurity.StartTls,
            "Radi samo ako Microsoft za vaš nalog dozvoljava prijavu lozinkom (IMAP)."),
        new("other", "Ostalo (ručno)", "", 993, MailSecurity.SslOnConnect, "", 587, MailSecurity.StartTls,
            "Podatke o serveru (IMAP i SMTP) daje vaš mail provajder."),
    ];

    public static MailProviderPreset? Find(string? key)
        => All.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
}
