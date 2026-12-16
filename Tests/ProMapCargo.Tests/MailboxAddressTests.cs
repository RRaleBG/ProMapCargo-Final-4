using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Tests;

public class MailboxAddressTests
{
    private static readonly MailOptions Options = new();

    [Fact]
    public void Address_TransliteratesAndNumbersCollisions()
    {
        Assert.Equal("djordje.djukic.promapcargo@rajcicrados.rs",
            MailboxAddressBuilder.Build("Đorđe Đukić", _ => false, Options));

        var taken = new HashSet<string> { "djordje.djukic.promapcargo@rajcicrados.rs" };
        Assert.Equal("djordje.djukic2.promapcargo@rajcicrados.rs",
            MailboxAddressBuilder.Build("Đorđe Đukić", taken.Contains, Options));
    }

    [Fact]
    public void Address_SingleName()
        => Assert.Equal("rados.promapcargo@rajcicrados.rs", MailboxAddressBuilder.Build("Rados", _ => false, Options));

    [Fact]
    public void Address_CyrillicAndMiddleName_UsesFirstAndLast()
        => Assert.Equal("ana.petrovic.promapcargo@rajcicrados.rs", MailboxAddressBuilder.Build("Ана Марија Петровић", _ => false, Options));

    [Fact]
    public void Address_NoLetters_FallsBack()
        => Assert.Equal("korisnik.promapcargo@rajcicrados.rs", MailboxAddressBuilder.Build("  -- ", _ => false, Options));
}
