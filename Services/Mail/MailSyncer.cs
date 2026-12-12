using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models.Mail;

namespace ProMapCargo.Api.Services.Mail;

/// <summary>
/// Brings one account's cache up to date: new headers after the last UID (the newest 500 on the
/// first run), current flags, mail deleted elsewhere removed, a folder whose UIDVALIDITY changed
/// read again. A failure is written on the account; after 5 in a row it waits until the user saves
/// the account again. A password encrypted by another API's keys is left to that API.
/// </summary>
public sealed class MailSyncer(ProMapCargoDbContext db, IMailConnector connector, MailPasswordProtector protector)
{
    public const int FirstRunLimit = 500;
    public const int MaxFailures = 5;

    /// <summary>Unread mail in the account's inbox after the sync.</summary>
    /// <param name="retryPaused">Try an account paused after 5 failures (the sync service does it hourly).</param>
    public async Task<int> SyncAccountAsync(Guid accountId, CancellationToken ct, bool retryPaused = false)
    {
        var account = await db.MailAccounts.SingleOrDefaultAsync(x => x.Id == accountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return 0;
        }

        if (!account.IsActive || (account.FailureCount >= MaxFailures && !retryPaused))
        {
            return account.UnreadCount;
        }

        MailServerSettings settings;
        try
        {
            settings = MailAccountService.Settings(account, protector);
        }
        catch (CryptographicException)
        {
            return account.UnreadCount;
        }

        var folders = await db.MailFolders.Where(x => x.AccountId == account.Id).ToListAsync(ct).ConfigureAwait(false);
        var minUids = await db.MailMessages.Where(x => x.AccountId == account.Id)
            .GroupBy(x => x.FolderId).Select(g => new { g.Key, Min = g.Min(x => x.Uid) })
            .ToDictionaryAsync(x => x.Key, x => x.Min, ct).ConfigureAwait(false);
        var known = folders.ToDictionary(
            x => x.FullName,
            x => new FolderCursor(x.UidValidity, x.LastUid, minUids.GetValueOrDefault(x.Id, x.LastUid + 1)),
            StringComparer.Ordinal);

        IReadOnlyList<RemoteFolderState> states;
        try
        {
            states = await connector.SyncAsync(settings, known, FirstRunLimit, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            account.FailureCount++;
            account.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            return account.UnreadCount;
        }

        foreach (var state in states)
        {
            var folder = folders.FirstOrDefault(x => x.FullName == state.Folder.FullName);
            if (folder is null)
            {
                folder = new MailFolder { Id = Guid.NewGuid(), AccountId = account.Id, FullName = state.Folder.FullName };
                db.MailFolders.Add(folder);
                folders.Add(folder);
            }
            else if (folder.UidValidity != state.UidValidity)
            {
                // The server renumbered the folder: the cached UIDs mean other messages now.
                await db.MailMessages.Where(x => x.FolderId == folder.Id).ExecuteDeleteSafeAsync(db, ct).ConfigureAwait(false);
                folder.LastUid = 0;
            }

            folder.DisplayName = state.Folder.Name;
            folder.SpecialUse = state.Folder.SpecialUse;
            folder.UidValidity = state.UidValidity;
            folder.UnreadCount = state.Unread;
            folder.TotalCount = state.Total;

            var cached = await db.MailMessages.Where(x => x.FolderId == folder.Id).ToListAsync(ct).ConfigureAwait(false);
            var byUid = cached.ToDictionary(x => x.Uid);

            foreach (var summary in state.New.Where(x => !byUid.ContainsKey(x.Uid)))
            {
                var message = Message(summary, folder.Id, account.Id);
                db.MailMessages.Add(message);
                byUid[summary.Uid] = message;
            }

            foreach (var flags in state.Flags)
            {
                if (byUid.TryGetValue(flags.Uid, out var message))
                {
                    message.Seen = flags.Seen;
                    message.Flagged = flags.Flagged;
                    message.Answered = flags.Answered;
                }
            }

            db.MailMessages.RemoveRange(cached.Where(x => !state.AllUids.Contains(x.Uid)));

            if (state.New.Count > 0)
            {
                folder.LastUid = Math.Max(folder.LastUid, state.New.Max(x => x.Uid));
            }

            if (state.Folder.SpecialUse == "inbox")
            {
                account.UnreadCount = state.Unread;
            }
        }

        account.FailureCount = 0;
        account.LastError = null;
        account.LastSyncAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        return account.UnreadCount;
    }

    private static MailMessage Message(RemoteSummary s, Guid folderId, Guid accountId) => new()
    {
        Id = Guid.NewGuid(),
        FolderId = folderId,
        AccountId = accountId,
        Uid = s.Uid,
        MessageId = s.MessageId,
        InReplyTo = s.InReplyTo,
        FromName = s.FromName,
        FromAddress = s.FromAddress,
        ToList = s.To,
        CcList = s.Cc,
        Subject = s.Subject,
        Date = s.Date.ToUniversalTime(), // timestamptz accepts only UTC offsets
        Seen = s.Seen,
        Flagged = s.Flagged,
        Answered = s.Answered,
        HasAttachments = s.HasAttachments,
        Size = s.Size,
        Snippet = s.Snippet,
    };
}

/// <summary>The number on the sidebar's Mail item.</summary>
public static class MailUnread
{
    public static Task<int> CountAsync(ProMapCargoDbContext db, Guid userId, CancellationToken ct)
        => db.MailAccounts.Where(x => x.UserId == userId && x.IsActive).SumAsync(x => x.UnreadCount, ct);
}
