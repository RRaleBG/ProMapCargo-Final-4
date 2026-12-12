using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Time.Testing;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models.Mail;
using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Tests;

public class MailSendServiceTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private readonly Guid me = Guid.NewGuid();
    private readonly FakeMailConnector server = new();
    private readonly MailPasswordProtector protector = new(new EphemeralDataProtectionProvider());
    private readonly ProMapCargoDbContext db = MailTestDb.Create();
    private readonly FakeTimeProvider clock = new(new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.Zero));
    private readonly MailSendLimiter limiter;
    private readonly MailAccount account;
    private readonly MailFolder sent;

    public MailSendServiceTests()
    {
        limiter = new MailSendLimiter(clock);
        account = new MailAccount
        {
            Id = Guid.NewGuid(), UserId = me, CompanyId = Company, DisplayName = "Pera Perić", Address = "pera@firma.rs",
            ImapHost = "imap.firma.rs", SmtpHost = "smtp.firma.rs", UserName = "pera@firma.rs",
            ProtectedPassword = protector.Protect("lozinka"), SignatureHtml = "Pera Perić<br>Firma d.o.o.",
        };
        sent = new MailFolder { Id = Guid.NewGuid(), AccountId = account.Id, FullName = "Sent", SpecialUse = "sent" };
        db.MailAccounts.Add(account);
        db.MailFolders.Add(sent);
        db.SaveChanges();
    }

    private MailSendService Service(Guid? user = null)
        => new(db, new FakeCurrentUser(user ?? me, Company), server, protector, limiter, new NoSyncTrigger());

    private MailSendInput Input(string html = "<p>Zdravo</p>", Guid? replyTo = null, IReadOnlyList<MailAttachmentInput>? attachments = null)
        => new(account.Id, "kupac@primer.rs", null, null, "Ponuda", html, false, replyTo, attachments ?? []);

    [Fact]
    public async Task Build_AppendsSignatureOnce()
    {
        var service = Service();

        var plain = await service.BuildAsync(Input(), account, CancellationToken.None);
        var already = await service.BuildAsync(Input("<p>Zdravo</p><div data-pm-signature>Pera Perić<br>Firma d.o.o.</div>"), account, CancellationToken.None);

        Assert.Single(System.Text.RegularExpressions.Regex.Matches(plain.HtmlBody ?? "", "Firma d.o.o."));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(already.HtmlBody ?? "", "Firma d.o.o."));
        Assert.Contains("Zdravo", plain.TextBody);
        Assert.Equal("pera@firma.rs", plain.From.Mailboxes.Single().Address);
        Assert.Equal("kupac@primer.rs", plain.To.Mailboxes.Single().Address);
    }

    [Fact]
    public async Task Build_Reply_SetsInReplyToAndReferences()
    {
        var inbox = new MailFolder { Id = Guid.NewGuid(), AccountId = account.Id, FullName = "INBOX", SpecialUse = "inbox" };
        var original = new MailMessage
        {
            Id = Guid.NewGuid(), AccountId = account.Id, FolderId = inbox.Id, Uid = 5, MessageId = "<m1@test>",
            References = "<m0@test>", Subject = "Ponuda", FromAddress = "kupac@primer.rs",
        };
        db.MailFolders.Add(inbox);
        db.MailMessages.Add(original);
        await db.SaveChangesAsync();

        var message = await Service().BuildAsync(Input(replyTo: original.Id), account, CancellationToken.None);

        Assert.Equal("m1@test", message.InReplyTo);
        Assert.Equal(["m0@test", "m1@test"], message.References.ToArray());
    }

    [Fact]
    public async Task Send_GoesOutWithSentFolder()
    {
        var result = await Service().SendAsync(Input(), CancellationToken.None);

        Assert.True(result.Success, result.Message);
        var (message, folder) = Assert.Single(server.Sent);
        Assert.Equal("Sent", folder);
        Assert.Equal("Ponuda", message.Subject);
    }

    [Fact]
    public async Task Send_OverHourlyLimit_Refused()
    {
        var service = Service();
        for (var i = 0; i < MailSendLimiter.PerHour; i++)
        {
            Assert.True((await service.SendAsync(Input(), CancellationToken.None)).Success);
        }

        var refused = await service.SendAsync(Input(), CancellationToken.None);

        Assert.False(refused.Success);
        Assert.Equal(429, refused.StatusCode);
        Assert.Equal("Previše poslatih mailova, pokušajte za nekoliko minuta.", refused.Message);
        Assert.Equal(MailSendLimiter.PerHour, server.Sent.Count);

        clock.Advance(TimeSpan.FromMinutes(61));
        Assert.True((await service.SendAsync(Input(), CancellationToken.None)).Success);
    }

    [Fact]
    public async Task Send_AttachmentsOver25Mb_Refused()
    {
        var big = new MailAttachmentInput("veliki.pdf", "application/pdf", new byte[MailSendService.MaxAttachmentBytes + 1]);

        var result = await Service().SendAsync(Input(attachments: [big]), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(400, result.StatusCode);
        Assert.Empty(server.Sent);
    }

    [Fact]
    public async Task Send_FromAnotherUsersAccount_NotFound()
    {
        var result = await Service(Guid.NewGuid()).SendAsync(Input(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(404, result.StatusCode);
        Assert.Empty(server.Sent);
    }

    [Fact]
    public async Task Send_BadAddress_Refused()
    {
        var result = await Service().SendAsync(Input() with { To = "nije adresa" }, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Equal(400, result.StatusCode);
    }
}

internal sealed class NoSyncTrigger : IMailSyncTrigger
{
    public List<Guid> Requested { get; } = [];
    public void RequestSync(Guid accountId) => Requested.Add(accountId);
}
