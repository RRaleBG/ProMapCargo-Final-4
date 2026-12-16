using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Identity;
using ProMapCargo.Api.Models.Mail;
using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Tests;

/// <summary>
/// Dev and live share the mailcow server: with the same Mail:BoxSecret both derive the same
/// password of a ProMap mailbox, so one mailbox can be connected in both databases, and
/// "Napravi ProMap mail" connects the user's existing mailbox instead of making a second one.
/// </summary>
public class MailSharedBoxTests
{
    private const string Secret = "zajednicka-tajna-za-sanduce-123";
    private static readonly Guid Company = Guid.NewGuid();
    private readonly ProMapCargoDbContext db = MailTestDb.Create();

    private static MailOptions Options(string? secret = Secret) => new()
    {
        BoxSecret = secret,
        Mailcow = new MailcowOptions { BaseUrl = "https://mail.rajcicrados.rs", ApiKey = "KEY" },
    };

    private static MailPasswordProtector Protector(string? secret = Secret)
        => new(new EphemeralDataProtectionProvider(), Microsoft.Extensions.Options.Options.Create(Options(secret)));

    /// <summary>Answers mailcow by URL; records every request.</summary>
    private sealed class MailcowServer : HttpMessageHandler
    {
        public Dictionary<string, string> Mailboxes { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(string Path, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
            Requests.Add((path, request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)));
            var body = "[{\"type\":\"success\",\"msg\":[\"ok\"]}]";
            if (path.StartsWith("/api/v1/get/mailbox/", StringComparison.Ordinal))
            {
                var address = path["/api/v1/get/mailbox/".Length..];
                body = Mailboxes.TryGetValue(address, out var name)
                    ? JsonSerializer.Serialize(new { username = address, name })
                    : "{}";
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private (MailboxProvisioner Provisioner, MailcowServer Server) Provisioner(string? secret = Secret)
    {
        var server = new MailcowServer();
        var options = Microsoft.Extensions.Options.Options.Create(Options(secret));
        var provisioner = new MailboxProvisioner(db, new MailcowClient(new HttpClient(server), options), Protector(secret), options,
            NullLogger<MailboxProvisioner>.Instance);
        return (provisioner, server);
    }

    private ApplicationUser User(string name = "Admin", string email = "admin@admin.com")
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(), CompanyId = Company, DisplayName = name, Email = email, NormalizedEmail = email.ToUpperInvariant(),
        };
        db.Users.Add(user);
        db.SaveChanges();
        return user;
    }

    [Fact]
    public void BoxPassword_SameSecret_SameOnEveryKeyRing()
    {
        // Two protectors = two environments with their own data-protection keys.
        var dev = Protector().BoxPassword("Admin.ProMapCargo@rajcicrados.rs");
        var live = Protector().BoxPassword("admin.promapcargo@rajcicrados.rs");

        Assert.NotNull(dev);
        Assert.Equal(dev, live);
        Assert.Equal(24, dev!.Length);
        Assert.NotEqual(dev, Protector().BoxPassword("pera.peric.promapcargo@rajcicrados.rs"));
        Assert.NotEqual(dev, Protector("druga-tajna-za-sanduce-456").BoxPassword("admin.promapcargo@rajcicrados.rs"));
        Assert.Null(Protector(null).BoxPassword("admin.promapcargo@rajcicrados.rs"));
    }

    [Fact]
    public void PasswordFor_ProMapBox_UsesDerivedPassword_OtherAccountsTheStoredOne()
    {
        var protector = Protector();
        var box = new MailAccount { Address = "admin.promapcargo@rajcicrados.rs", IsProMapBox = true, ProtectedPassword = protector.Protect("stara-nasumicna") };
        var gmail = new MailAccount { Address = "ja@gmail.com", IsProMapBox = false, ProtectedPassword = protector.Protect("gmail-lozinka") };

        Assert.Equal(protector.BoxPassword(box.Address), protector.PasswordFor(box));
        Assert.Equal("gmail-lozinka", protector.PasswordFor(gmail));
        var withoutSecret = Protector(null);
        Assert.Equal("stara-nasumicna", withoutSecret.PasswordFor(new MailAccount { Address = box.Address, IsProMapBox = true, ProtectedPassword = withoutSecret.Protect("stara-nasumicna") }));
    }

    [Fact]
    public async Task Create_WithSecret_MailboxGetsTheDerivedPassword()
    {
        var (provisioner, server) = Provisioner();
        var user = User("Pera Perić", "pera@firma.rs");

        var account = await provisioner.CreateForUserAsync(user, "pera.peric.promapcargo@rajcicrados.rs", CancellationToken.None);

        var add = server.Requests.Single(r => r.Path == "/api/v1/add/mailbox");
        using var json = JsonDocument.Parse(add.Body!);
        Assert.Equal(Protector().BoxPassword(account.Address), json.RootElement.GetProperty("password").GetString());
    }

    [Fact]
    public async Task ExistingBox_SameNameNotLinkedHere_Found()
    {
        var (provisioner, server) = Provisioner();
        server.Mailboxes["admin.promapcargo@rajcicrados.rs"] = "Admin";

        Assert.Equal("admin.promapcargo@rajcicrados.rs", await provisioner.ExistingBoxForUserAsync(User(), CancellationToken.None));
    }

    [Fact]
    public async Task ExistingBox_OtherPersonsName_NotFound()
    {
        var (provisioner, server) = Provisioner();
        server.Mailboxes["admin.promapcargo@rajcicrados.rs"] = "Neko Drugi";

        Assert.Null(await provisioner.ExistingBoxForUserAsync(User(), CancellationToken.None));
    }

    [Fact]
    public async Task ExistingBox_WithoutSecret_NotFound()
    {
        var (provisioner, server) = Provisioner(secret: null);
        server.Mailboxes["admin.promapcargo@rajcicrados.rs"] = "Admin";

        Assert.Null(await provisioner.ExistingBoxForUserAsync(User(), CancellationToken.None));
    }

    [Fact]
    public async Task ExistingBox_AlreadyLinkedInThisDatabase_NotFoundAgain()
    {
        var (provisioner, server) = Provisioner();
        server.Mailboxes["admin.promapcargo@rajcicrados.rs"] = "Admin";
        db.MailAccounts.Add(new MailAccount
        {
            Id = Guid.NewGuid(), UserId = Guid.NewGuid(), CompanyId = Company, Address = "admin.promapcargo@rajcicrados.rs",
            ImapHost = "mail.rajcicrados.rs", SmtpHost = "mail.rajcicrados.rs", UserName = "admin.promapcargo@rajcicrados.rs",
            ProtectedPassword = "dp1:x", IsProMapBox = true,
        });
        db.SaveChanges();

        Assert.Null(await provisioner.ExistingBoxForUserAsync(User(), CancellationToken.None));
    }

    [Fact]
    public async Task LinkExisting_SetsDerivedPasswordAndAddsTheAccount()
    {
        var (provisioner, server) = Provisioner();
        server.Mailboxes["admin.promapcargo@rajcicrados.rs"] = "Admin";
        var user = User();

        var account = await provisioner.LinkExistingAsync(user, "admin.promapcargo@rajcicrados.rs", CancellationToken.None);

        var edit = server.Requests.Single(r => r.Path == "/api/v1/edit/mailbox");
        using var json = JsonDocument.Parse(edit.Body!);
        var derived = Protector().BoxPassword("admin.promapcargo@rajcicrados.rs");
        Assert.Equal("admin.promapcargo@rajcicrados.rs", json.RootElement.GetProperty("items")[0].GetString());
        Assert.Equal(derived, json.RootElement.GetProperty("attr").GetProperty("password").GetString());
        Assert.Equal(derived, json.RootElement.GetProperty("attr").GetProperty("password2").GetString());
        Assert.DoesNotContain(server.Requests, r => r.Path == "/api/v1/add/mailbox");
        var saved = await db.MailAccounts.SingleAsync();
        Assert.Equal(user.Id, saved.UserId);
        Assert.True(saved.IsProMapBox);
        Assert.Equal("admin.promapcargo@rajcicrados.rs", saved.Address);
        Assert.Equal("mail.rajcicrados.rs", saved.ImapHost);
    }
}
