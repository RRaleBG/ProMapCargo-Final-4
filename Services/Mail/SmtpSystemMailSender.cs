using System.Net;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Identity;

namespace ProMapCargo.Api.Services.Mail;

/// <summary>Mail the app itself sends (password reset, confirmation, welcome) in the ProMap layout.</summary>
public interface ISystemMailSender
{
    /// <summary>False while Mail:System:Host is not configured.</summary>
    bool CanSend { get; }

    Task SendAsync(string toAddress, string? toName, string subject, MailTemplateContent content, CancellationToken ct);
}

/// <summary>Used while no SMTP server is configured: sends nothing.</summary>
public sealed class NullSystemMailSender(ILogger<NullSystemMailSender> logger) : ISystemMailSender
{
    public bool CanSend => false;

    public Task SendAsync(string toAddress, string? toName, string subject, MailTemplateContent content, CancellationToken ct)
    {
        logger.LogInformation("System mail \"{Subject}\" not sent: no SMTP server configured.", subject);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Sends from promapcargo@rajcicrados.rs over SMTP (STARTTLS, port 587) as multipart/alternative
/// (HTML + plain text). The footer carries the recipient's company when the address belongs to a user.
/// Links with tokens are never logged (S8).
/// </summary>
public sealed class SmtpSystemMailSender(
    IOptions<MailOptions> options,
    ProMapCargoDbContext db,
    ILogger<SmtpSystemMailSender> logger) : ISystemMailSender, IIdentityEmailSender
{
    private readonly SystemMailOptions system = options.Value.System;

    public bool CanSend => !string.IsNullOrWhiteSpace(system.Host);

    public async Task SendAsync(string toAddress, string? toName, string subject, MailTemplateContent content, CancellationToken ct)
    {
        var company = await CompanyForAsync(toAddress, ct).ConfigureAwait(false);
        var (html, text) = MailTemplate.Render(content, company);

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(system.FromName, system.From));
        message.To.Add(new MailboxAddress(toName ?? "", toAddress));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = html, TextBody = text }.ToMessageBody();

        using var client = new SmtpClient();
        await client.ConnectAsync(system.Host, system.Port, system.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, ct).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(system.UserName))
        {
            await client.AuthenticateAsync(system.UserName, system.Password ?? "", ct).ConfigureAwait(false);
        }

        await client.SendAsync(message, ct).ConfigureAwait(false);
        await client.DisconnectAsync(true, ct).ConfigureAwait(false);
        logger.LogInformation("System mail \"{Subject}\" sent.", subject);
    }

    public Task SendPasswordResetLinkAsync(string email, string resetLink, CancellationToken cancellationToken = default)
        => SendAsync(email, null, "Promena lozinke · ProMap Cargo", new MailTemplateContent(
            "Promena lozinke",
            "<p>Zatražena je nova lozinka za vaš ProMap Cargo nalog.</p><p>Kliknite na dugme da postavite novu lozinku. Link važi ograničeno vreme.</p>",
            "Postavi novu lozinku",
            resetLink,
            "Ako niste vi tražili promenu, zanemarite ovaj mail: lozinka ostaje ista."), cancellationToken);

    public Task SendEmailConfirmationLinkAsync(string email, string confirmationLink, CancellationToken cancellationToken = default)
        => SendAsync(email, null, "Potvrdite adresu · ProMap Cargo", new MailTemplateContent(
            "Potvrdite adresu",
            "<p>Potvrdite da je <strong>" + WebUtility.HtmlEncode(email) + "</strong> vaša adresa za ProMap Cargo.</p>",
            "Potvrdi adresu",
            confirmationLink,
            "Ako niste vi napravili nalog, zanemarite ovaj mail."), cancellationToken);

    private async Task<CompanyMailInfo> CompanyForAsync(string address, CancellationToken ct)
    {
        var normalized = address.Trim().ToUpperInvariant();
        var company = await db.Companies.AsNoTracking()
            .Where(c => db.Users.Any(u => u.NormalizedEmail == normalized && u.CompanyId == c.Id))
            .FirstOrDefaultAsync(ct).ConfigureAwait(false);

        if (company is null)
        {
            return CompanyMailInfo.Default;
        }

        var place = string.Join(", ", new[] { company.Address, company.City }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return new CompanyMailInfo(company.Name, place.Length > 0 ? place : null, company.DispatchPhone, company.Email);
    }
}
