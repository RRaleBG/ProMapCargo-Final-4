using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models.Mail;
using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Tests;

public class MailSyncerTests
{
    private readonly FakeMailConnector server = new();
    private readonly MailPasswordProtector protector = new(new EphemeralDataProtectionProvider());
    private readonly ProMapCargoDbContext db = MailTestDb.Create();
    private readonly Guid user = Guid.NewGuid();
    private readonly MailAccount account;

    public MailSyncerTests()
    {
        account = new MailAccount
        {
            Id = Guid.NewGuid(), UserId = user, CompanyId = Guid.NewGuid(), Address = "ja@firma.rs",
            ImapHost = "imap.firma.rs", SmtpHost = "smtp.firma.rs", UserName = "ja@firma.rs",
            ProtectedPassword = protector.Protect("lozinka"),
        };
        db.MailAccounts.Add(account);
        db.SaveChanges();
    }

    private MailSyncer Syncer() => new(db, server, protector);

    private FakeMailConnector.FakeFolder Inbox(params uint[] uids)
    {
        var inbox = server.Folder("INBOX", "inbox");
        foreach (var uid in uids)
        {
            inbox.Messages[uid] = FakeMailConnector.Summary(uid);
        }

        return inbox;
    }

    private Task<List<uint>> CachedUids() => db.MailMessages.OrderBy(x => x.Uid).Select(x => x.Uid).ToListAsync();

    [Fact]
    public async Task Sync_DateWithOffset_StoredAsUtc()
    {
        // Npgsql refuses a DateTimeOffset with a non-zero offset for timestamptz (live failure: +01:00).
        var inbox = Inbox(1);
        var local = new DateTimeOffset(2026, 12, 12, 21, 0, 0, TimeSpan.FromHours(1));
        inbox.Messages[1] = inbox.Messages[1] with { Date = local };

        await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);

        var saved = await db.MailMessages.SingleAsync();
        Assert.Equal(TimeSpan.Zero, saved.Date.Offset);
        Assert.Equal(local.UtcDateTime, saved.Date.UtcDateTime);
    }

    [Fact]
    public async Task Sync_NewMessages_Inserted()
    {
        var inbox = Inbox(1, 2, 3);
        inbox.Messages[1] = inbox.Messages[1] with { Seen = true };
        server.Folder("Sent", "sent").Messages[7] = FakeMailConnector.Summary(7, seen: true, subject: "Odgovor");

        var unread = await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);

        Assert.Equal(2, unread);
        Assert.Equal([1u, 2u, 3u, 7u], await CachedUids());
        var saved = await db.MailAccounts.SingleAsync();
        Assert.Equal(2, saved.UnreadCount);
        Assert.NotNull(saved.LastSyncAt);
        Assert.Equal(0, saved.FailureCount);
        var inboxFolder = await db.MailFolders.SingleAsync(x => x.SpecialUse == "inbox");
        Assert.Equal(3u, inboxFolder.LastUid);
        var first = await db.MailMessages.SingleAsync(x => x.Uid == 1);
        Assert.True(first.Seen);
        Assert.Equal("pera@firma.rs", first.FromAddress);
        Assert.Equal(inboxFolder.Id, first.FolderId);
    }

    [Fact]
    public async Task Sync_SecondRun_AddsOnlyNew()
    {
        var inbox = Inbox(1, 2);
        await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);
        inbox.Messages[3] = FakeMailConnector.Summary(3);

        await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);

        Assert.Equal([1u, 2u, 3u], await CachedUids());
    }

    [Fact]
    public async Task Sync_UidValidityChange_RebuildsFolder()
    {
        var inbox = Inbox(1, 2, 3);
        await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);
        inbox.UidValidity = 2;
        inbox.Messages.Clear();
        inbox.Messages[1] = FakeMailConnector.Summary(1, subject: "Novo 1");
        inbox.Messages[2] = FakeMailConnector.Summary(2, subject: "Novo 2");

        await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);

        Assert.Equal(["Novo 1", "Novo 2"], await db.MailMessages.OrderBy(x => x.Uid).Select(x => x.Subject).ToListAsync());
        Assert.Equal(2u, (await db.MailFolders.SingleAsync()).UidValidity);
    }

    [Fact]
    public async Task Sync_RemovedOnServer_RemovedFromCache()
    {
        var inbox = Inbox(1, 2, 3);
        await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);
        inbox.Messages.Remove(2);

        await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);

        Assert.Equal([1u, 3u], await CachedUids());
    }

    [Fact]
    public async Task Sync_FlagsUpdated()
    {
        var inbox = Inbox(1, 2);
        await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);
        inbox.Messages[2] = inbox.Messages[2] with { Seen = true, Flagged = true };

        var unread = await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);

        var second = await db.MailMessages.SingleAsync(x => x.Uid == 2);
        Assert.True(second.Seen);
        Assert.True(second.Flagged);
        Assert.Equal(1, unread);
    }

    [Fact]
    public async Task Sync_FiveFailures_PausesAccount()
    {
        Inbox(1);
        server.Failure = new InvalidOperationException("Authentication failed.");

        for (var i = 0; i < 7; i++)
        {
            await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);
        }

        var saved = await db.MailAccounts.SingleAsync();
        Assert.Equal(5, saved.FailureCount);
        Assert.Equal("Authentication failed.", saved.LastError);
        Assert.Equal(5, server.SyncCalls);
    }

    [Fact]
    public async Task Sync_SuccessAfterFailure_ResetsCount()
    {
        Inbox(1);
        server.Failure = new InvalidOperationException("Timeout");
        await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);
        server.Failure = null;

        await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);

        var saved = await db.MailAccounts.SingleAsync();
        Assert.Equal(0, saved.FailureCount);
        Assert.Null(saved.LastError);
    }

    [Fact]
    public async Task Sync_FirstRun_TakesNewest500()
    {
        Inbox(Enumerable.Range(1, 600).Select(x => (uint)x).ToArray());

        await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);

        var uids = await CachedUids();
        Assert.Equal(500, uids.Count);
        Assert.Equal(101u, uids[0]);
        Assert.Equal(600u, uids[^1]);
    }

    [Fact]
    public async Task Sync_PasswordOfAnotherKeyRing_SkippedWithoutFailure()
    {
        Inbox(1);
        account.ProtectedPassword = new MailPasswordProtector(new EphemeralDataProtectionProvider()).Protect("x");
        await db.SaveChangesAsync();

        await Syncer().SyncAccountAsync(account.Id, CancellationToken.None);

        Assert.Equal(0, server.SyncCalls);
        Assert.Equal(0, (await db.MailAccounts.SingleAsync()).FailureCount);
    }

    [Fact]
    public async Task Unread_SumsActiveAccountsOfUser()
    {
        account.UnreadCount = 3;
        db.MailAccounts.Add(new MailAccount { Id = Guid.NewGuid(), UserId = user, Address = "b@x.rs", UnreadCount = 4 });
        db.MailAccounts.Add(new MailAccount { Id = Guid.NewGuid(), UserId = user, Address = "c@x.rs", UnreadCount = 9, IsActive = false });
        db.MailAccounts.Add(new MailAccount { Id = Guid.NewGuid(), UserId = Guid.NewGuid(), Address = "d@x.rs", UnreadCount = 5 });
        await db.SaveChangesAsync();

        Assert.Equal(7, await MailUnread.CountAsync(db, user, CancellationToken.None));
    }
}
