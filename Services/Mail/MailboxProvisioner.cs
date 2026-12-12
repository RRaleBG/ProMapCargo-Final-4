using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Models.Mail;

namespace ProMapCargo.Api.Services.Mail;

/// <summary>
/// Creates a user's ProMap mailbox on mailcow (ime.prezime.promapcargo@rajcicrados.rs, 1 GB) and
/// connects it to the user's mail in the app: the random password is kept only encrypted, the
/// user never types it. Deactivating the user turns the mailbox off (mail is kept).
/// </summary>
public sealed class MailboxProvisioner(
    ProMapCargoDbContext db,
    MailcowClient mailcow,
    MailPasswordProtector protector,
    IOptions<MailOptions> options,
    ILogger<MailboxProvisioner> logger)
{
    private const string PasswordChars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789-_.";
    private readonly MailOptions mail = options.Value;

    /// <summary>False while the mailcow API key is not configured.</summary>
    public bool IsAvailable => mailcow.IsConfigured;

    /// <summary>A ProMap address not used by any account, user or mailcow mailbox.</summary>
    public async Task<string> FreeAddressAsync(string displayName, CancellationToken ct)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var suffix = mail.BoxSuffix + "@" + mail.BoxDomain;
        foreach (var address in await db.MailAccounts.Where(x => x.Address.EndsWith(suffix)).Select(x => x.Address).ToListAsync(ct).ConfigureAwait(false))
        {
            used.Add(address);
        }

        var upperSuffix = suffix.ToUpperInvariant();
        foreach (var email in await db.Users.Where(x => x.NormalizedEmail != null && x.NormalizedEmail.EndsWith(upperSuffix)).Select(x => x.NormalizedEmail!).ToListAsync(ct).ConfigureAwait(false))
        {
            used.Add(email);
        }

        for (var attempt = 0; attempt < 50; attempt++)
        {
            var candidate = MailboxAddressBuilder.Build(displayName, used.Contains, mail);
            if (!await mailcow.MailboxExistsAsync(candidate, ct).ConfigureAwait(false))
            {
                return candidate;
            }

            used.Add(candidate);
        }

        throw new MailcowException("Nije pronađena slobodna mail adresa.");
    }

    /// <summary>Creates the mailbox (address from FreeAddressAsync, or a new one) and the user's mail account.</summary>
    public async Task<MailAccount> CreateForUserAsync(ApplicationUser user, string? address, CancellationToken ct)
    {
        if (user.CompanyId is not Guid companyId)
        {
            throw new InvalidOperationException("Korisnik nema firmu.");
        }

        if (await db.MailAccounts.AnyAsync(x => x.UserId == user.Id && x.IsProMapBox, ct).ConfigureAwait(false))
        {
            throw new MailcowException("Korisnik već ima ProMap mail.");
        }

        var name = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Email ?? "" : user.DisplayName;
        address ??= await FreeAddressAsync(name, ct).ConfigureAwait(false);
        var password = RandomNumberGenerator.GetString(PasswordChars, 24);
        var localPart = address[..address.IndexOf('@')];

        await mailcow.AddMailboxAsync(localPart, name, password, mail.QuotaMb, ct).ConfigureAwait(false);

        var account = new MailAccount
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            CompanyId = companyId,
            DisplayName = name,
            Address = address,
            Provider = "promap",
            ImapHost = mail.BoxHost,
            ImapPort = 993,
            ImapSecurity = MailSecurity.SslOnConnect,
            SmtpHost = mail.BoxHost,
            SmtpPort = 587,
            SmtpSecurity = MailSecurity.StartTls,
            UserName = address,
            ProtectedPassword = protector.Protect(password),
            IsProMapBox = true,
            IsDefault = !await db.MailAccounts.AnyAsync(x => x.UserId == user.Id, ct).ConfigureAwait(false),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.MailAccounts.Add(account);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        logger.LogInformation("ProMap mailbox created for user {UserId}.", user.Id);
        return account;
    }

    /// <summary>
    /// Turns all of the user's mail accounts on or off in the app (deactivated users keep their
    /// mail but nothing syncs) and their ProMap mailboxes on mailcow. Returns the mailboxes mailcow
    /// could not switch.
    /// </summary>
    public async Task<IReadOnlyList<string>> SetUserActiveAsync(Guid userId, bool active, CancellationToken ct)
    {
        var failed = new List<string>();
        var accounts = await db.MailAccounts.Where(x => x.UserId == userId).ToListAsync(ct).ConfigureAwait(false);
        foreach (var account in accounts)
        {
            account.IsActive = active;
            if (!account.IsProMapBox || !mailcow.IsConfigured)
            {
                continue;
            }

            try
            {
                await mailcow.SetActiveAsync(account.Address, active, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is MailcowException or HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                logger.LogWarning(ex, "mailcow did not switch mailbox of user {UserId}.", userId);
                failed.Add(account.Address);
            }
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return failed;
    }

    /// <summary>
    /// The address for a new ProMap mailbox: the user's login when it already is an unused ProMap
    /// address (a mailbox that failed to be made at sign-up), else a free one.
    /// </summary>
    public async Task<string> AddressForUserAsync(ApplicationUser user, CancellationToken ct)
    {
        var login = user.Email?.Trim().ToLowerInvariant();
        if (login is not null && login.EndsWith(mail.BoxSuffix + "@" + mail.BoxDomain, StringComparison.Ordinal)
            && !await db.MailAccounts.AnyAsync(x => x.Address == login, ct).ConfigureAwait(false)
            && !await mailcow.MailboxExistsAsync(login, ct).ConfigureAwait(false))
        {
            return login;
        }

        return await FreeAddressAsync(string.IsNullOrWhiteSpace(user.DisplayName) ? user.Email ?? "" : user.DisplayName, ct).ConfigureAwait(false);
    }
}
