using System.Net;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models.Mail;
using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Tests;

/// <summary>Findings of the final mail review, each pinned by a test.</summary>
public class MailReviewFixTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private readonly Guid me = Guid.NewGuid();
    private readonly FakeMailConnector server = new();
    private readonly MailPasswordProtector protector = new(new EphemeralDataProtectionProvider());
    private readonly ProMapCargoDbContext db = MailTestDb.Create();

    private MailAccount Account(bool proMap = false, int failures = 0, string address = "ja@firma.rs")
    {
        var account = new MailAccount
        {
            Id = Guid.NewGuid(), UserId = me, CompanyId = Company, DisplayName = address, Address = address,
            Provider = proMap ? "promap" : "other", ImapHost = "imap.firma.rs", SmtpHost = "smtp.firma.rs", UserName = address,
            ProtectedPassword = protector.Protect("lozinka"), IsProMapBox = proMap, FailureCount = failures,
            LastError = failures > 0 ? "Server ne odgovara" : null,
        };
        db.MailAccounts.Add(account);
        db.SaveChanges();
        return account;
    }

    private MailAccountService Accounts() => new(db, new FakeCurrentUser(me, Company), server, protector);

    // Important 1: a paused ProMap box comes back.
    [Fact]
    public async Task Save_PausedProMapBox_ClearsPause()
    {
        var box = Account(proMap: true, failures: MailSyncer.MaxFailures);

        var result = await Accounts().SaveAsync(new(box.Id, "promap", "Posao", box.Address, null, null, null, null, null, null, null, null, null, false), CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal(0, box.FailureCount);
        Assert.Null(box.LastError);
    }

    [Fact]
    public async Task Sync_PausedAccount_RetriedWhenAsked()
    {
        var account = Account(failures: MailSyncer.MaxFailures);
        server.Folder("INBOX", "inbox").Messages[1] = FakeMailConnector.Summary(1);

        await new MailSyncer(db, server, protector).SyncAccountAsync(account.Id, CancellationToken.None);
        Assert.Equal(0, server.SyncCalls);

        await new MailSyncer(db, server, protector).SyncAccountAsync(account.Id, CancellationToken.None, retryPaused: true);
        Assert.Equal(1, server.SyncCalls);
        Assert.Equal(0, account.FailureCount);
        Assert.Null(account.LastError);
    }

    // Important 2: the mail went out even when the copy to Sent failed.
    [Fact]
    public async Task Send_SentCopyFails_StillSent()
    {
        var account = Account();
        db.MailFolders.Add(new MailFolder { Id = Guid.NewGuid(), AccountId = account.Id, FullName = "Sent", SpecialUse = "sent" });
        db.SaveChanges();
        server.SentCopyFails = true;
        var service = new MailSendService(db, new FakeCurrentUser(me, Company), server, protector,
            new MailSendLimiter(new FakeTimeProvider(DateTimeOffset.UtcNow)), new NoSyncTrigger());

        var result = await service.SendAsync(new(account.Id, "kupac@primer.rs", null, null, "Ponuda", "<p>Zdravo</p>", false, null, []), CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Contains("Poslato", result.Message);
        Assert.Single(server.Sent);
        Assert.Contains(db.AuditLogs, x => x.Action == "Mail.Sent");
    }

    // Important 3: inline images travel inside the body as data: URIs.
    [Fact]
    public void EmbedCid_ReplacesKnownCidWithDataUri()
    {
        var html = MailHtml.EmbedCid("<p><img src=\"cid:logo@x\"><img src='cid:missing'></p>",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["logo@x"] = "data:image/png;base64,AAAA" });

        Assert.Contains("src=\"data:image/png;base64,AAAA\"", html);
        Assert.Contains("cid:missing", html);
    }

    [Fact]
    public void Sanitize_KeepsDataImages_DropsDataLinksAndSvg()
    {
        var html = MailHtml.Sanitize(
            "<img src=\"data:image/png;base64,AAAA\"><img src=\"data:image/svg+xml;base64,PHN2Zz4=\"><a href=\"data:text/html,<script>alert(1)</script>\">x</a>",
            false);

        Assert.Contains("src=\"data:image/png;base64,AAAA\"", html);
        Assert.DoesNotContain("svg+xml", html);
        Assert.DoesNotContain("data:text/html", html);
    }

    // Important 4: one account is never synced twice at the same time.
    [Fact]
    public void SyncGate_SecondRequestWhileRunning_RunsOnceMoreAfter()
    {
        var gate = new MailSyncGate();
        var id = Guid.NewGuid();

        Assert.True(gate.TryEnter(id));
        Assert.False(gate.TryEnter(id));
        Assert.False(gate.TryEnter(id));
        Assert.True(gate.Exit(id));    // asked again while running: one more run
        Assert.True(gate.TryEnter(id));
        Assert.False(gate.Exit(id));   // nothing waiting
        Assert.True(gate.TryEnter(id));
    }

    // Important 5: connecting and removing accounts is audited without the password.
    [Fact]
    public async Task SaveAndDelete_AreAudited_WithoutPassword()
    {
        var saved = await Accounts().SaveAsync(new(null, "gmail", "Moj Gmail", "ja@gmail.com", null, null, null, null, null, null, null, "tajna-lozinka-99", null, false), CancellationToken.None);
        Assert.True(saved.Success, saved.Message);
        Assert.True(await Accounts().DeleteAsync(saved.Account!.Id, CancellationToken.None));

        var logs = await db.AuditLogs.ToListAsync();
        Assert.Contains(logs, x => x.Action == "Mail.AccountSaved" && x.NewValueJson!.Contains("ja@gmail.com"));
        Assert.Contains(logs, x => x.Action == "Mail.AccountRemoved");
        Assert.DoesNotContain(logs, x => (x.NewValueJson ?? "").Contains("tajna-lozinka-99"));
    }

    // Minor 3 graded up: no connections to the server's own network, no plain-text passwords.
    [Theory]
    [InlineData("127.0.0.1", MailSecurity.SslOnConnect)]
    [InlineData("10.0.0.5", MailSecurity.SslOnConnect)]
    [InlineData("192.168.1.2", MailSecurity.SslOnConnect)]
    [InlineData("169.254.169.254", MailSecurity.SslOnConnect)]
    [InlineData("::1", MailSecurity.SslOnConnect)]
    [InlineData("8.8.8.8", MailSecurity.None)]
    public async Task Save_OtherServer_InternalHostOrPlainText_Refused(string host, MailSecurity security)
    {
        var result = await Accounts().SaveAsync(new(null, "other", "Server", "ja@primer.rs", host, 993, security, host, 587, MailSecurity.StartTls, null, "lozinka", null, false), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Empty(server.Tested);
    }

    // Important 6 and 7: mailcow problems do not leave the app half switched or on a lost address.
    private sealed class MailcowHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }

    private MailboxProvisioner Provisioner(HttpStatusCode status, string body)
    {
        var options = Microsoft.Extensions.Options.Options.Create(new MailOptions
        {
            Mailcow = new MailcowOptions { BaseUrl = "https://mail.rajcicrados.rs", ApiKey = "KEY" },
        });
        return new MailboxProvisioner(db, new MailcowClient(new HttpClient(new MailcowHandler(status, body)), options), protector, options,
            NullLogger<MailboxProvisioner>.Instance);
    }

    [Fact]
    public async Task SetUserActive_MailcowDown_StillSwitchesAllAccountsAndReports()
    {
        var box = Account(proMap: true, address: "pera.peric.promapcargo@rajcicrados.rs");
        var gmail = Account(address: "pera@gmail.com");

        var failed = await Provisioner(HttpStatusCode.BadGateway, "{}").SetUserActiveAsync(me, false, CancellationToken.None);

        Assert.Equal([box.Address], failed);
        Assert.False((await db.MailAccounts.SingleAsync(x => x.Id == box.Id)).IsActive);
        Assert.False((await db.MailAccounts.SingleAsync(x => x.Id == gmail.Id)).IsActive);
    }

    [Fact]
    public async Task AddressForUser_LoginIsAnUnusedProMapAddress_ReusesIt()
    {
        var user = new ProMapCargo.Api.Identity.ApplicationUser
        {
            Id = me, CompanyId = Company, DisplayName = "Pera Perić",
            Email = "pera.peric.promapcargo@rajcicrados.rs", NormalizedEmail = "PERA.PERIC.PROMAPCARGO@RAJCICRADOS.RS",
        };
        db.Users.Add(user);
        db.SaveChanges();

        var address = await Provisioner(HttpStatusCode.OK, "{}").AddressForUserAsync(user, CancellationToken.None);

        Assert.Equal("pera.peric.promapcargo@rajcicrados.rs", address);
    }
}
