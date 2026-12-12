using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Models.Mail;
using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Tests;

public class MailAccountServiceTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private readonly Guid me = Guid.NewGuid();
    private readonly Guid other = Guid.NewGuid();
    private readonly FakeMailConnector connector = new();
    private readonly MailPasswordProtector protector = new(new EphemeralDataProtectionProvider());

    private MailAccountService Service(ProMapCargo.Api.Data.ProMapCargoDbContext db, Guid user)
        => new(db, new FakeCurrentUser(user, Company), connector, protector);

    private static MailAccountInput Gmail(string password = "app-pass-1234", Guid? id = null)
        => new(id, "gmail", "Moj Gmail", "ja@gmail.com", null, null, null, null, null, null, null, password, "Pozdrav,\nPera", false);

    [Fact]
    public async Task Save_FirstAccount_IsDefault()
    {
        using var db = MailTestDb.Create();

        var result = await Service(db, me).SaveAsync(Gmail(), CancellationToken.None);

        Assert.True(result.Success, result.Message);
        var saved = await db.MailAccounts.SingleAsync();
        Assert.True(saved.IsDefault);
        Assert.Equal(me, saved.UserId);
        Assert.Equal("imap.gmail.com", saved.ImapHost);
        Assert.Equal(993, saved.ImapPort);
        Assert.Equal("smtp.gmail.com", saved.SmtpHost);
        Assert.Equal("ja@gmail.com", saved.UserName);
        Assert.Equal("app-pass-1234", protector.Unprotect(saved.ProtectedPassword));
        Assert.Equal("Pozdrav,<br>Pera", saved.SignatureHtml);
    }

    [Fact]
    public async Task Save_FailedConnection_NotSaved()
    {
        using var db = MailTestDb.Create();
        connector.Failure = new InvalidOperationException("Authentication failed.");

        var result = await Service(db, me).SaveAsync(Gmail(), CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("Authentication failed.", result.Message);
        Assert.Equal(0, await db.MailAccounts.CountAsync());
    }

    [Fact]
    public async Task Save_EmptyPasswordOnEdit_KeepsOld()
    {
        using var db = MailTestDb.Create();
        var service = Service(db, me);
        var created = await service.SaveAsync(Gmail(), CancellationToken.None);

        var edited = await service.SaveAsync(Gmail(password: "", id: created.Account!.Id) with { DisplayName = "Gmail posao" }, CancellationToken.None);

        Assert.True(edited.Success, edited.Message);
        var saved = await db.MailAccounts.SingleAsync();
        Assert.Equal("Gmail posao", saved.DisplayName);
        Assert.Equal("app-pass-1234", protector.Unprotect(saved.ProtectedPassword));
        Assert.Equal("app-pass-1234", connector.Tested.Last().Password);
    }

    [Fact]
    public async Task Accounts_OfAnotherUser_NotFound()
    {
        using var db = MailTestDb.Create();
        var mine = await Service(db, other).SaveAsync(Gmail(), CancellationToken.None);
        var stranger = Service(db, me);

        Assert.Empty(await stranger.ListAsync(CancellationToken.None));
        Assert.Null(await stranger.GetSettingsAsync(mine.Account!.Id, CancellationToken.None));
        Assert.False(await stranger.DeleteAsync(mine.Account.Id, CancellationToken.None));
        Assert.False((await stranger.SaveAsync(Gmail(id: mine.Account.Id), CancellationToken.None)).Success);
        Assert.Equal(1, await db.MailAccounts.CountAsync(x => x.UserId == other));
    }

    [Fact]
    public async Task SetDefault_MovesTheMark()
    {
        using var db = MailTestDb.Create();
        var service = Service(db, me);
        var first = await service.SaveAsync(Gmail(), CancellationToken.None);
        var second = await service.SaveAsync(Gmail() with { Address = "drugi@gmail.com" }, CancellationToken.None);

        Assert.True(await service.SetDefaultAsync(second.Account!.Id, CancellationToken.None));

        Assert.False((await db.MailAccounts.SingleAsync(x => x.Id == first.Account!.Id)).IsDefault);
        Assert.True((await db.MailAccounts.SingleAsync(x => x.Id == second.Account.Id)).IsDefault);
    }

    [Fact]
    public async Task Delete_ProMapBox_Refused()
    {
        using var db = MailTestDb.Create();
        var box = new MailAccount { Id = Guid.NewGuid(), UserId = me, CompanyId = Company, Address = "pera.promapcargo@rajcicrados.rs", IsProMapBox = true };
        db.MailAccounts.Add(box);
        await db.SaveChangesAsync();

        Assert.False(await Service(db, me).DeleteAsync(box.Id, CancellationToken.None));
        Assert.Equal(1, await db.MailAccounts.CountAsync());
    }
}
