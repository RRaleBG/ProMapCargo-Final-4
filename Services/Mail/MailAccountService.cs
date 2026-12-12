using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models.Mail;
using ProMapCargo.Api.Services.Accounts;

namespace ProMapCargo.Api.Services.Mail;

public sealed record MailAccountView(
    Guid Id, string DisplayName, string Address, string Provider,
    string ImapHost, int ImapPort, MailSecurity ImapSecurity,
    string SmtpHost, int SmtpPort, MailSecurity SmtpSecurity,
    string UserName, string? SignatureText, bool UseTemplate, bool IsDefault, bool IsActive, bool IsProMapBox,
    DateTimeOffset? LastSyncAt, string? LastError, int FailureCount, int UnreadCount);

/// <summary>A mail account as typed in Moj nalog; empty password on edit keeps the saved one.</summary>
public sealed record MailAccountInput(
    Guid? Id, string Provider, string DisplayName, string Address,
    string? ImapHost, int? ImapPort, MailSecurity? ImapSecurity,
    string? SmtpHost, int? SmtpPort, MailSecurity? SmtpSecurity,
    string? UserName, string? Password, string? SignatureText, bool UseTemplate);

public sealed record MailAccountSaveResult(bool Success, string Message, MailAccountView? Account);

/// <summary>
/// The signed-in user's own mail accounts (nobody else's, administrators included). Saving tests
/// the connection first, so a wrong password or server is never stored; deleting removes only
/// ProMap's cached copy, never mail on the server. ProMap mailboxes are removed by the administrator.
/// </summary>
public sealed class MailAccountService(
    ProMapCargoDbContext db,
    ICurrentUserContext currentUser,
    IMailConnector connector,
    MailPasswordProtector protector)
{
    public const int MaxSignatureLength = 2000;

    public async Task<IReadOnlyList<MailAccountView>> ListAsync(CancellationToken ct)
    {
        if (currentUser.UserId is not Guid userId)
        {
            return [];
        }

        var accounts = await db.MailAccounts.AsNoTracking()
            .Where(x => x.UserId == userId)
            .OrderByDescending(x => x.IsDefault).ThenBy(x => x.Address)
            .ToListAsync(ct).ConfigureAwait(false);
        return accounts.Select(View).ToList();
    }

    /// <summary>The account if it belongs to the signed-in user, else null.</summary>
    public async Task<MailAccount?> GetOwnedAsync(Guid id, CancellationToken ct)
        => currentUser.UserId is Guid userId
            ? await db.MailAccounts.SingleOrDefaultAsync(x => x.Id == id && x.UserId == userId, ct).ConfigureAwait(false)
            : null;

    public async Task<MailServerSettings?> GetSettingsAsync(Guid id, CancellationToken ct)
        => await GetOwnedAsync(id, ct).ConfigureAwait(false) is { } account ? Settings(account, protector) : null;

    public static MailServerSettings Settings(MailAccount account, MailPasswordProtector protector)
        => new(account.ImapHost, account.ImapPort, account.ImapSecurity, account.SmtpHost, account.SmtpPort, account.SmtpSecurity,
            account.UserName, protector.Unprotect(account.ProtectedPassword));

    public async Task<MailAccountSaveResult> SaveAsync(MailAccountInput input, CancellationToken ct)
    {
        if (currentUser.UserId is not Guid userId || currentUser.CompanyId is not Guid companyId)
        {
            return new(false, "Prijavite se.", null);
        }

        MailAccount? account = null;
        if (input.Id is Guid id)
        {
            account = await GetOwnedAsync(id, ct).ConfigureAwait(false);
            if (account is null)
            {
                return new(false, "Mail nalog nije pronađen.", null);
            }
        }

        var signature = SignatureHtml(input.SignatureText);
        if (signature?.Length > MaxSignatureLength * 2)
        {
            return new(false, "Potpis je predugačak.", null);
        }

        // ProMap mailboxes: the server data and password come from the app, only the look is edited.
        if (account?.IsProMapBox == true)
        {
            account.DisplayName = Clean(input.DisplayName) ?? account.DisplayName;
            account.SignatureHtml = signature;
            account.UseTemplate = input.UseTemplate;
            // Saving is the way back after five failed syncs, for ProMap boxes too.
            account.FailureCount = 0;
            account.LastError = null;
            Audit("Mail.AccountSaved", account);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return new(true, "Mail nalog je sačuvan.", View(account));
        }

        var address = Clean(input.Address)?.ToLowerInvariant();
        if (address is null || !address.Contains('@', StringComparison.Ordinal) || address.Length > 320)
        {
            return new(false, "Unesite ispravnu mail adresu.", null);
        }

        var preset = MailProviderPresets.Find(input.Provider) ?? MailProviderPresets.Find("other")!;
        var manual = preset.Key == "other";
        var imapHost = manual ? Clean(input.ImapHost) : preset.ImapHost;
        var smtpHost = manual ? Clean(input.SmtpHost) : preset.SmtpHost;
        if (imapHost is null || smtpHost is null)
        {
            return new(false, "Unesite IMAP i SMTP server.", null);
        }

        if (manual)
        {
            if (input.ImapSecurity == MailSecurity.None || input.SmtpSecurity == MailSecurity.None)
            {
                return new(false, "Veza bez šifrovanja nije dozvoljena (lozinka bi išla otvoreno).", null);
            }

            if (!await MailHostGuard.IsAllowedAsync(imapHost, ct).ConfigureAwait(false) || !await MailHostGuard.IsAllowedAsync(smtpHost, ct).ConfigureAwait(false))
            {
                return new(false, "Ovaj server nije dozvoljen.", null);
            }
        }

        var password = string.IsNullOrEmpty(input.Password)
            ? account is null ? null : protector.Unprotect(account.ProtectedPassword)
            : input.Password;
        if (password is null)
        {
            return new(false, "Unesite lozinku.", null);
        }

        var settings = new MailServerSettings(
            imapHost, manual ? input.ImapPort ?? preset.ImapPort : preset.ImapPort, manual ? input.ImapSecurity ?? preset.ImapSecurity : preset.ImapSecurity,
            smtpHost, manual ? input.SmtpPort ?? preset.SmtpPort : preset.SmtpPort, manual ? input.SmtpSecurity ?? preset.SmtpSecurity : preset.SmtpSecurity,
            Clean(input.UserName) ?? address, password);

        if (await db.MailAccounts.AnyAsync(x => x.UserId == userId && x.Address == address && x.Id != (account == null ? Guid.Empty : account.Id), ct).ConfigureAwait(false))
        {
            return new(false, "Ova adresa je već povezana.", null);
        }

        try
        {
            await connector.TestAsync(settings, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(false, "Veza nije uspela: " + ex.Message, null);
        }

        if (account is null)
        {
            account = new MailAccount
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                CompanyId = companyId,
                IsDefault = !await db.MailAccounts.AnyAsync(x => x.UserId == userId, ct).ConfigureAwait(false),
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.MailAccounts.Add(account);
        }
        else if (!string.Equals(account.Address, address, StringComparison.OrdinalIgnoreCase))
        {
            // Another mailbox behind the same account: the old cache does not belong to it.
            await db.MailMessages.Where(x => x.AccountId == account.Id).ExecuteDeleteSafeAsync(db, ct).ConfigureAwait(false);
            await db.MailFolders.Where(x => x.AccountId == account.Id).ExecuteDeleteSafeAsync(db, ct).ConfigureAwait(false);
            account.UnreadCount = 0;
        }

        account.DisplayName = Clean(input.DisplayName) ?? address;
        account.Address = address;
        account.Provider = preset.Key;
        account.ImapHost = settings.ImapHost;
        account.ImapPort = settings.ImapPort;
        account.ImapSecurity = settings.ImapSecurity;
        account.SmtpHost = settings.SmtpHost;
        account.SmtpPort = settings.SmtpPort;
        account.SmtpSecurity = settings.SmtpSecurity;
        account.UserName = settings.UserName;
        account.ProtectedPassword = protector.Protect(password);
        account.SignatureHtml = signature;
        account.UseTemplate = input.UseTemplate;
        account.IsActive = true;
        // Saving again is the way back after five failed syncs.
        account.FailureCount = 0;
        account.LastError = null;
        Audit("Mail.AccountSaved", account);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return new(true, "Mail nalog je povezan.", View(account));
    }

    /// <summary>Address and provider only, never the password.</summary>
    private void Audit(string action, MailAccount account)
        => db.AuditLogs.Add(new ProMapCargo.Api.Models.AuditLog
        {
            Id = Guid.NewGuid(),
            CompanyId = account.CompanyId,
            UserId = account.UserId,
            Action = action,
            EntityType = nameof(MailAccount),
            EntityId = account.Id.ToString(),
            NewValueJson = System.Text.Json.JsonSerializer.Serialize(new { address = account.Address, provider = account.Provider }),
            CreatedAt = DateTimeOffset.UtcNow,
        });

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct)
    {
        var account = await GetOwnedAsync(id, ct).ConfigureAwait(false);
        if (account is null || account.IsProMapBox)
        {
            return false;
        }

        db.MailAccounts.Remove(account);
        Audit("Mail.AccountRemoved", account);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        if (account.IsDefault && await db.MailAccounts.Where(x => x.UserId == account.UserId).OrderBy(x => x.CreatedAt).FirstOrDefaultAsync(ct).ConfigureAwait(false) is { } next)
        {
            next.IsDefault = true;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        return true;
    }

    public async Task<bool> SetDefaultAsync(Guid id, CancellationToken ct)
    {
        var account = await GetOwnedAsync(id, ct).ConfigureAwait(false);
        if (account is null)
        {
            return false;
        }

        foreach (var mine in await db.MailAccounts.Where(x => x.UserId == account.UserId).ToListAsync(ct).ConfigureAwait(false))
        {
            mine.IsDefault = mine.Id == account.Id;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return true;
    }

    /// <summary>The signature is typed as plain text; stored as HTML with line breaks.</summary>
    public static string? SignatureHtml(string? text)
    {
        var clean = text?.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        return string.IsNullOrEmpty(clean) ? null : WebUtility.HtmlEncode(clean).Replace("\n", "<br>", StringComparison.Ordinal);
    }

    public static string? SignatureText(string? html)
        => html is null ? null : WebUtility.HtmlDecode(html.Replace("<br>", "\n", StringComparison.Ordinal));

    public static MailAccountView View(MailAccount x)
        => new(x.Id, x.DisplayName, x.Address, x.Provider, x.ImapHost, x.ImapPort, x.ImapSecurity, x.SmtpHost, x.SmtpPort, x.SmtpSecurity,
            x.UserName, SignatureText(x.SignatureHtml), x.UseTemplate, x.IsDefault, x.IsActive, x.IsProMapBox,
            x.LastSyncAt, x.LastError, x.FailureCount, x.UnreadCount);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

internal static class MailQueryExtensions
{
    /// <summary>ExecuteDelete on PostgreSQL; the in-memory test database cannot run it, so it removes the rows.</summary>
    public static async Task ExecuteDeleteSafeAsync<T>(this IQueryable<T> query, ProMapCargoDbContext db, CancellationToken ct) where T : class
    {
        if (db.Database.IsRelational())
        {
            await query.ExecuteDeleteAsync(ct).ConfigureAwait(false);
            return;
        }

        db.Set<T>().RemoveRange(await query.ToListAsync(ct).ConfigureAwait(false));
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}
