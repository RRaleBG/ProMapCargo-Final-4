using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Tests;

public class MailTemplateTests
{
    private static readonly CompanyMailInfo Company = new("Rajčić Transport", "Bulevar 1, Beograd", "+381 11 123", "office@firma.rs");

    [Fact]
    public void Render_EscapesTitleAndContainsCompany()
    {
        var (html, text) = MailTemplate.Render(
            new MailTemplateContent("<b>x</b>", "<p>Zdravo</p>", null, null, null), Company);

        Assert.Contains("&lt;b&gt;x&lt;/b&gt;", html);
        Assert.DoesNotContain("<b>x</b>", html);
        Assert.Contains("Rajčić Transport", html);
        Assert.Contains("Rajčić Transport", text);
        Assert.Contains("<p>Zdravo</p>", html);
        Assert.Contains("Zdravo", text);
        Assert.DoesNotContain("<p>", text);
    }

    [Fact]
    public void Render_ButtonOnlyWhenUrl()
    {
        var withButton = MailTemplate.Render(
            new MailTemplateContent("Promena lozinke", "<p>Link</p>", "Postavi lozinku", "https://promapcargo.rajcicrados.rs/x?a=1&b=2", null), Company);
        var without = MailTemplate.Render(
            new MailTemplateContent("Promena lozinke", "<p>Link</p>", "Postavi lozinku", null, null), Company);

        Assert.Contains("href=\"https://promapcargo.rajcicrados.rs/x?a=1&amp;b=2\"", withButton.Html);
        Assert.Contains("Postavi lozinku", withButton.Html);
        Assert.Contains("https://promapcargo.rajcicrados.rs/x?a=1&b=2", withButton.Text);
        Assert.DoesNotContain("Postavi lozinku", without.Html);
    }

    [Fact]
    public void WrapUserBody_KeepsBody()
    {
        var html = MailTemplate.WrapUserBody("<p>Poštovani,</p><p>u prilogu je faktura.</p>", Company);

        Assert.Contains("<p>Poštovani,</p><p>u prilogu je faktura.</p>", html);
        Assert.Contains("Rajčić Transport", html);
        Assert.Contains("ProMap Cargo", html);
    }
}
