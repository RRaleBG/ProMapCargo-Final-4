using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models.Mail;
using ProMapCargo.Api.Services.Accounts;

namespace ProMapCargo.Api.Services.Mail;

/// <summary>Folder is inbox, sent, drafts, trash or archive; AccountId null means every account.</summary>
public sealed record MailListQuery(Guid? AccountId, string? Folder, string? Search, bool UnreadOnly, int Page);

public sealed record MailListItem(
    Guid Id, Guid AccountId, string AccountAddress, string FromName, string FromAddress, string To,
    string Subject, string Snippet, DateTimeOffset Date, bool Seen, bool Flagged, bool Answered, bool HasAttachments);

public sealed record MailListResult(IReadOnlyList<MailListItem> Items, int Total, int Page, int PageSize);

public sealed record MailMessageView(
    Guid Id, Guid AccountId, string AccountAddress, string? Folder,
    string FromName, string FromAddress, string To, string? Cc, string Subject, DateTimeOffset Date,
    bool Seen, bool Flagged, IReadOnlyList<RemoteAttachment> Attachments, string? BodyError,
    bool HasRemoteImages, string? QuoteText, string? MessageId);

public sealed record MailContact(string Name, string Address);

public sealed record MailFolderView(string Kind, string Name, int Unread, int Total);

public sealed record MailAccountSummary(
    Guid Id, string DisplayName, string Address, bool IsDefault, bool UseTemplate, bool HasSignature,
    int Unread, string? LastError, bool Paused, DateTimeOffset? LastSyncAt, IReadOnlyList<MailFolderView> Folders);

/// <summary>
/// Reading the signed-in user's mail from the cache: lists, one message (body fetched from the
/// server the first time and kept), flags, moving to Trash or Archive, attachments. Every query
/// goes through the user's own accounts, so another user's message id finds nothing.
/// </summary>
public sealed class MailReadService(
    ProMapCargoDbContext db,
    ICurrentUserContext currentUser,
    IMailConnector connector,
    MailPasswordProtector protector,
    IMailSyncTrigger sync)
{
    public const int PageSize = 50;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<MailAccountSummary>> AccountsAsync(CancellationToken ct)
    {
        if (currentUser.UserId is not Guid userId)
        {
            return [];
        }

        var accounts = await db.MailAccounts.AsNoTracking().Where(x => x.UserId == userId && x.IsActive)
            .OrderByDescending(x => x.IsDefault).ThenBy(x => x.Address).ToListAsync(ct).ConfigureAwait(false);
        var ids = accounts.Select(x => x.Id).ToList();
        var folders = await db.MailFolders.AsNoTracking().Where(x => ids.Contains(x.AccountId) && x.SpecialUse != null).ToListAsync(ct).ConfigureAwait(false);
        return accounts.Select(a => new MailAccountSummary(
            a.Id, a.DisplayName, a.Address, a.IsDefault, a.UseTemplate, !string.IsNullOrEmpty(a.SignatureHtml),
            a.UnreadCount, a.LastError, a.FailureCount >= MailSyncer.MaxFailures, a.LastSyncAt,
            folders.Where(f => f.AccountId == a.Id)
                .OrderBy(f => Array.IndexOf(MailFolderPicker.Synced, f.SpecialUse))
                .Select(f => new MailFolderView(f.SpecialUse!, f.DisplayName, f.UnreadCount, f.TotalCount)).ToList())).ToList();
    }

    public async Task<MailListResult> ListAsync(MailListQuery query, CancellationToken ct)
    {
        var page = Math.Max(1, query.Page);
        if (currentUser.UserId is not Guid userId)
        {
            return new([], 0, page, PageSize);
        }

        var kind = string.IsNullOrWhiteSpace(query.Folder) ? "inbox" : query.Folder.Trim().ToLowerInvariant();
        var rows =
            from m in db.MailMessages.AsNoTracking()
            join f in db.MailFolders on m.FolderId equals f.Id
            join a in db.MailAccounts on m.AccountId equals a.Id
            where a.UserId == userId && a.IsActive && f.SpecialUse == kind
            select new { m, a.Address };
        if (query.AccountId is Guid accountId)
        {
            rows = rows.Where(x => x.m.AccountId == accountId);
        }

        if (query.UnreadOnly)
        {
            rows = rows.Where(x => !x.m.Seen);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var q = query.Search.Trim().ToLower();
            rows = rows.Where(x => x.m.Subject.ToLower().Contains(q) || x.m.FromName.ToLower().Contains(q)
                || x.m.FromAddress.ToLower().Contains(q) || x.m.ToList.ToLower().Contains(q) || x.m.Snippet.ToLower().Contains(q));
        }

        var total = await rows.CountAsync(ct).ConfigureAwait(false);
        var items = await rows.OrderByDescending(x => x.m.Date).Skip((page - 1) * PageSize).Take(PageSize)
            .Select(x => new MailListItem(x.m.Id, x.m.AccountId, x.Address, x.m.FromName, x.m.FromAddress, x.m.ToList,
                x.m.Subject, x.m.Snippet, x.m.Date, x.m.Seen, x.m.Flagged, x.m.Answered, x.m.HasAttachments))
            .ToListAsync(ct).ConfigureAwait(false);
        return new(items, total, page, PageSize);
    }

    /// <summary>The message (body fetched the first time), marked read; null when it is not the user's.</summary>
    public async Task<MailMessageView?> GetAsync(Guid id, CancellationToken ct)
    {
        if (await OwnedAsync(id, ct).ConfigureAwait(false) is not { } owned)
        {
            return null;
        }

        var (message, folder, account) = owned;
        var bodyError = await EnsureBodyAsync(message, folder, account, ct).ConfigureAwait(false);
        if (!message.Seen)
        {
            try
            {
                await connector.SetFlagsAsync(MailAccountService.Settings(account, protector), folder.FullName, message.Uid, true, null, ct).ConfigureAwait(false);
                MarkSeen(message, folder, account, true);
                sync.RequestSync(account.Id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Stays unread on the server; the next sync tells the truth.
            }
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return new MailMessageView(message.Id, account.Id, account.Address, folder.SpecialUse,
            message.FromName, message.FromAddress, message.ToList, message.CcList, message.Subject, message.Date,
            message.Seen, message.Flagged, Attachments(message), bodyError,
            message.BodyHtml is { Length: > 0 } html && MailHtml.HasBlockedImages(MailHtml.Sanitize(html, false)),
            Quote(message), message.MessageId);
    }

    /// <summary>The sanitized HTML document for the reader's iframe; null when it is not the user's.</summary>
    public async Task<string?> BodyHtmlAsync(Guid id, bool allowRemoteImages, string origin, CancellationToken ct)
    {
        if (await OwnedAsync(id, ct).ConfigureAwait(false) is not { } owned)
        {
            return null;
        }

        var (message, folder, account) = owned;
        await EnsureBodyAsync(message, folder, account, ct).ConfigureAwait(false);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        var attachments = Attachments(message);
        string? CidUrl(string cid)
            => attachments.FirstOrDefault(a => string.Equals(a.ContentId?.Trim('<', '>'), cid, StringComparison.OrdinalIgnoreCase)) is { } a
                ? $"{origin}/api/mail/messages/{message.Id}/attachments/{a.Index}"
                : null;

        var body = message.BodyHtml is { Length: > 0 } html
            ? MailHtml.Sanitize(html, allowRemoteImages, CidUrl)
            : message.BodyText is { Length: > 0 } text
                ? MailHtml.TextToHtml(text)
                : "<p style=\"color:#6b7c80\">Mail nema tekst.</p>";
        return MailHtml.Document(body);
    }

    public async Task<bool> SetFlagsAsync(Guid id, bool? seen, bool? flagged, CancellationToken ct)
    {
        if (await OwnedAsync(id, ct).ConfigureAwait(false) is not { } owned)
        {
            return false;
        }

        var (message, folder, account) = owned;
        await connector.SetFlagsAsync(MailAccountService.Settings(account, protector), folder.FullName, message.Uid, seen, flagged, ct).ConfigureAwait(false);
        if (seen is bool s)
        {
            MarkSeen(message, folder, account, s);
        }

        if (flagged is bool f)
        {
            message.Flagged = f;
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        sync.RequestSync(account.Id);
        return true;
    }

    /// <summary>Moves the mail to the account's Trash or Archive folder.</summary>
    public async Task<bool> MoveAsync(Guid id, string target, CancellationToken ct)
    {
        if (await OwnedAsync(id, ct).ConfigureAwait(false) is not { } owned || target is not ("trash" or "archive"))
        {
            return false;
        }

        var (message, folder, account) = owned;
        var targetFolder = await db.MailFolders.FirstOrDefaultAsync(x => x.AccountId == account.Id && x.SpecialUse == target, ct).ConfigureAwait(false);
        if (targetFolder is null || targetFolder.Id == folder.Id)
        {
            return false;
        }

        await connector.MoveAsync(MailAccountService.Settings(account, protector), folder.FullName, message.Uid, targetFolder.FullName, ct).ConfigureAwait(false);
        MarkSeen(message, folder, account, true);
        folder.TotalCount = Math.Max(0, folder.TotalCount - 1);
        db.MailMessages.Remove(message);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        sync.RequestSync(account.Id);
        return true;
    }

    public async Task<RemoteAttachmentContent?> GetAttachmentAsync(Guid id, int index, CancellationToken ct)
    {
        if (await OwnedAsync(id, ct).ConfigureAwait(false) is not { } owned)
        {
            return null;
        }

        var (message, folder, account) = owned;
        return await connector.GetAttachmentAsync(MailAccountService.Settings(account, protector), folder.FullName, message.Uid, index, ct).ConfigureAwait(false);
    }

    /// <summary>Suggestions for "Za": company accounts, clients with an address, people who wrote to the user.</summary>
    public async Task<IReadOnlyList<MailContact>> ContactsAsync(CancellationToken ct)
    {
        if (currentUser.UserId is not Guid userId || currentUser.CompanyId is not Guid companyId)
        {
            return [];
        }

        var users = await db.Users.AsNoTracking().Where(x => x.CompanyId == companyId && x.IsActive && x.Email != null)
            .Select(x => new MailContact(x.DisplayName ?? "", x.Email!)).ToListAsync(ct).ConfigureAwait(false);
        var customers = await db.Customers.AsNoTracking().Where(x => x.CompanyId == companyId && x.Email != null && x.Email != "")
            .Select(x => new MailContact(x.Name, x.Email!)).ToListAsync(ct).ConfigureAwait(false);
        var senders = await (
                from m in db.MailMessages.AsNoTracking()
                join a in db.MailAccounts on m.AccountId equals a.Id
                where a.UserId == userId && m.FromAddress != ""
                orderby m.Date descending
                select new MailContact(m.FromName, m.FromAddress))
            .Take(500).ToListAsync(ct).ConfigureAwait(false);

        return users.Concat(customers).Concat(senders)
            .Where(x => x.Address.Contains('@', StringComparison.Ordinal))
            .DistinctBy(x => x.Address.Trim().ToLowerInvariant())
            .Take(300)
            .ToList();
    }

    /// <summary>The cached message of a reply or forward, for the compose form.</summary>
    public async Task<MailMessage?> GetCachedAsync(Guid id, CancellationToken ct)
        => (await OwnedAsync(id, ct).ConfigureAwait(false))?.Message;

    private async Task<(MailMessage Message, MailFolder Folder, MailAccount Account)?> OwnedAsync(Guid id, CancellationToken ct)
    {
        if (currentUser.UserId is not Guid userId)
        {
            return null;
        }

        var row = await (
            from m in db.MailMessages
            join f in db.MailFolders on m.FolderId equals f.Id
            join a in db.MailAccounts on m.AccountId equals a.Id
            where m.Id == id && a.UserId == userId
            select new { m, f, a }).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        return row is null ? null : (row.m, row.f, row.a);
    }

    /// <summary>Fetches the body once; returns the reason when the server could not give it.</summary>
    private async Task<string?> EnsureBodyAsync(MailMessage message, MailFolder folder, MailAccount account, CancellationToken ct)
    {
        if (message.BodyFetchedAt is not null)
        {
            return null;
        }

        try
        {
            var body = await connector.GetBodyAsync(MailAccountService.Settings(account, protector), folder.FullName, message.Uid, ct).ConfigureAwait(false);
            message.BodyHtml = body.Html;
            message.BodyText = body.Text;
            message.References = body.References;
            message.AttachmentsJson = body.Attachments.Count == 0 ? null : JsonSerializer.Serialize(body.Attachments, Json);
            message.HasAttachments = body.Attachments.Any(a => a.ContentId is null);
            message.BodyFetchedAt = DateTimeOffset.UtcNow;
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return "Mail nije učitan sa servera: " + ex.Message;
        }
    }

    /// <summary>The text quoted in a reply or forward (at most 20,000 characters).</summary>
    private static string? Quote(MailMessage message)
    {
        var text = message.BodyText is { Length: > 0 } plain ? plain
            : message.BodyHtml is { Length: > 0 } html ? MailTemplate.HtmlToText(MailHtml.Sanitize(html, false))
            : null;
        return text is null ? null : text.Length > 20_000 ? text[..20_000] : text.Trim();
    }

    private static IReadOnlyList<RemoteAttachment> Attachments(MailMessage message)
        => string.IsNullOrEmpty(message.AttachmentsJson)
            ? []
            : JsonSerializer.Deserialize<List<RemoteAttachment>>(message.AttachmentsJson, Json) ?? [];

    private static void MarkSeen(MailMessage message, MailFolder folder, MailAccount account, bool seen)
    {
        if (message.Seen == seen)
        {
            return;
        }

        message.Seen = seen;
        var delta = seen ? -1 : 1;
        folder.UnreadCount = Math.Max(0, folder.UnreadCount + delta);
        if (folder.SpecialUse == "inbox")
        {
            account.UnreadCount = Math.Max(0, account.UnreadCount + delta);
        }
    }
}
