using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Tests;

public class MailFolderPickerTests
{
    [Fact]
    public void Pick_PrefersSpecialUse()
    {
        var picked = MailFolderPicker.Pick(
        [
            new RemoteFolder("INBOX", "INBOX", null),
            new RemoteFolder("[Gmail]/Sent Mail", "Sent Mail", "sent"),
            new RemoteFolder("Sent", "Sent", null),
            new RemoteFolder("[Gmail]/Trash", "Trash", "trash"),
            new RemoteFolder("[Gmail]/Spam", "Spam", "junk"),
        ]);

        Assert.Equal(["INBOX", "[Gmail]/Sent Mail", "[Gmail]/Trash"], picked.Select(x => x.FullName));
        Assert.Equal(["inbox", "sent", "trash"], picked.Select(x => x.SpecialUse));
    }

    [Fact]
    public void Pick_FallsBackToUsualNames()
    {
        var picked = MailFolderPicker.Pick(
        [
            new RemoteFolder("INBOX", "INBOX", null),
            new RemoteFolder("Poslato", "Poslato", null),
            new RemoteFolder("Deleted Items", "Deleted Items", null),
            new RemoteFolder("Drafts", "Drafts", null),
            new RemoteFolder("Archive", "Archive", null),
            new RemoteFolder("Projekti", "Projekti", null),
        ]);

        Assert.Equal(
            [("INBOX", "inbox"), ("Poslato", "sent"), ("Drafts", "drafts"), ("Deleted Items", "trash"), ("Archive", "archive")],
            picked.Select(x => (x.FullName, x.SpecialUse)));
    }
}
