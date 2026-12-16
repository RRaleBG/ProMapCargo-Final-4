using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models.Mail;
using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Tests;

public class MailReadServiceTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private readonly Guid me = Guid.NewGuid();
    private readonly FakeMailConnector server = new();
    private readonly MailPasswordProtector protector = new(new EphemeralDataProtectionProvider());
    private readonly ProMapCargoDbContext db = MailTestDb.Create();
    private readonly NoSyncTrigger sync = new();
    private readonly MailAccount account;
    private readonly MailFolder inbox;
    private readonly MailFolder trash;

    public MailReadServiceTests()
    {
        account = new MailAccount
        {
            Id = Guid.NewGuid(), UserId = me, CompanyId = Company, Address = "ja@firma.rs", DisplayName = "Ja",
            ImapHost = "i", SmtpHost = "s", UserName = "ja@firma.rs", ProtectedPassword = protector.Protect("p"), UnreadCount = 2,
        };
        inbox = new MailFolder { Id = Guid.NewGuid(), AccountId = account.Id, FullName = "INBOX", DisplayName = "INBOX", SpecialUse = "inbox" };
        trash = new MailFolder { Id = Guid.NewGuid(), AccountId = account.Id, FullName = "Trash", DisplayName = "Trash", SpecialUse = "trash" };
        db.MailAccounts.Add(account);
        db.MailFolders.AddRange(inbox, trash);
        db.MailMessages.AddRange(
            Message(1, "Ponuda za Minhen", seen: false),
            Message(2, "Faktura 12/2026", seen: false),
            Message(3, "Stara poruka", seen: true));
        db.SaveChanges();
        server.Folder("INBOX", "inbox");
        server.Folder("Trash", "trash");
        foreach (var uid in new uint[] { 1, 2, 3 })
        {
            server.Folders["INBOX"].Messages[uid] = FakeMailConnector.Summary(uid);
        }
    }

    private MailMessage Message(uint uid, string subject, bool seen) => new()
    {
        Id = Guid.NewGuid(), AccountId = account.Id, FolderId = inbox.Id, Uid = uid, Subject = subject, Seen = seen,
        FromName = "Kupac", FromAddress = "kupac@primer.rs", Date = new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero).AddHours(uid),
    };

    private MailReadService Service(Guid? user = null)
        => new(db, new FakeCurrentUser(user ?? me, Company), server, protector, sync);

    [Fact]
    public async Task List_NewestFirst_WithSearchAndUnread()
    {
        var all = await Service().ListAsync(new MailListQuery(null, "inbox", null, false, 1), CancellationToken.None);
        var search = await Service().ListAsync(new MailListQuery(account.Id, "inbox", "minhen", false, 1), CancellationToken.None);
        var unread = await Service().ListAsync(new MailListQuery(null, "inbox", null, true, 1), CancellationToken.None);

        Assert.Equal(["Stara poruka", "Faktura 12/2026", "Ponuda za Minhen"], all.Items.Select(x => x.Subject));
        Assert.Equal(3, all.Total);
        Assert.Equal(["Ponuda za Minhen"], search.Items.Select(x => x.Subject));
        Assert.Equal(2, unread.Total);
    }

    [Fact]
    public async Task Get_FetchesBodyOnce_AndMarksSeen()
    {
        var id = await db.MailMessages.Where(x => x.Uid == 1).Select(x => x.Id).SingleAsync();

        var view = await Service().GetAsync(id, CancellationToken.None);

        Assert.NotNull(view);
        Assert.Equal("Ponuda za Minhen", view.Subject);
        Assert.Equal("Telo 1", view.QuoteText);
        Assert.False(view.HasRemoteImages);
        var cached = await db.MailMessages.SingleAsync(x => x.Id == id);
        Assert.True(cached.Seen);
        Assert.Equal("<p>Telo 1</p>", cached.BodyHtml);
        Assert.NotNull(cached.BodyFetchedAt);
        Assert.True(server.Folders["INBOX"].Messages[1].Seen);
        Assert.Equal(1, (await db.MailAccounts.SingleAsync()).UnreadCount);
    }

    [Fact]
    public async Task Message_OfAnotherUsersAccount_NotFound()
    {
        var id = await db.MailMessages.Select(x => x.Id).FirstAsync();
        var stranger = Service(Guid.NewGuid());

        Assert.Null(await stranger.GetAsync(id, CancellationToken.None));
        Assert.Null(await stranger.BodyHtmlAsync(id, false, "https://promap.rs", CancellationToken.None));
        Assert.False(await stranger.SetFlagsAsync(id, true, null, CancellationToken.None));
        Assert.False(await stranger.MoveAsync(id, "trash", CancellationToken.None));
        Assert.Null(await stranger.GetAttachmentAsync(id, 0, CancellationToken.None));
        Assert.Empty((await stranger.ListAsync(new MailListQuery(null, "inbox", null, false, 1), CancellationToken.None)).Items);
        Assert.Equal(3, await db.MailMessages.CountAsync());
    }

    [Fact]
    public async Task Move_ToTrash_MovesOnServerAndDropsCache()
    {
        var id = await db.MailMessages.Where(x => x.Uid == 2).Select(x => x.Id).SingleAsync();

        Assert.True(await Service().MoveAsync(id, "trash", CancellationToken.None));

        Assert.False(server.Folders["INBOX"].Messages.ContainsKey(2));
        Assert.Single(server.Folders["Trash"].Messages);
        Assert.False(await db.MailMessages.AnyAsync(x => x.Id == id));
        Assert.Contains(account.Id, sync.Requested);
    }

    [Fact]
    public async Task BodyHtml_IsSanitizedDocument()
    {
        var message = await db.MailMessages.SingleAsync(x => x.Uid == 3);
        message.BodyHtml = "<p>Hi</p><script>x()</script><img src=\"https://t.example/a.gif\">";
        message.BodyFetchedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();

        var html = await Service().BodyHtmlAsync(message.Id, false, "https://promap.rs", CancellationToken.None);

        Assert.NotNull(html);
        Assert.Contains("<p>Hi</p>", html);
        Assert.DoesNotContain("<script", html);
        Assert.Contains("data-blocked-src", html);
    }

    [Fact]
    public async Task Contacts_FromCompanyUsersCustomersAndSenders()
    {
        db.Users.Add(new ProMapCargo.Api.Identity.ApplicationUser { Id = Guid.NewGuid(), CompanyId = Company, DisplayName = "Mika Dispečer", Email = "mika@firma.rs", IsActive = true });
        db.Users.Add(new ProMapCargo.Api.Identity.ApplicationUser { Id = Guid.NewGuid(), CompanyId = Guid.NewGuid(), DisplayName = "Tuđin", Email = "tudjin@druga.rs", IsActive = true });
        db.Customers.Add(new ProMapCargo.Api.Models.Customer { Id = Guid.NewGuid(), CompanyId = Company, Name = "Kupac DOO", Email = "nabavka@kupac.rs" });
        await db.SaveChangesAsync();

        var contacts = await Service().ContactsAsync(CancellationToken.None);

        var addresses = contacts.Select(x => x.Address).ToList();
        Assert.Contains("mika@firma.rs", addresses);
        Assert.Contains("nabavka@kupac.rs", addresses);
        Assert.Contains("kupac@primer.rs", addresses);
        Assert.DoesNotContain("tudjin@druga.rs", addresses);
        Assert.Equal(addresses.Count, addresses.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}
