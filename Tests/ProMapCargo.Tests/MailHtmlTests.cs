using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Tests;

public class MailHtmlTests
{
    private const string Hostile =
        "<p onclick=\"steal()\">Zdravo</p><script>alert(1)</script>"
        + "<a href=\"javascript:alert(1)\">a</a><a href=\"https://firma.rs/ponuda\">ponuda</a>"
        + "<img src=\"https://tracker.example/p.gif\" alt=\"t\"><iframe src=\"https://x.example\"></iframe>"
        + "<form action=\"https://x.example\"><input name=\"p\"><button>OK</button></form>";

    [Fact]
    public void Sanitizer_StripsScriptsAndBlocksRemoteImages()
    {
        var html = MailHtml.Sanitize(Hostile, allowRemoteImages: false);

        Assert.Contains("Zdravo", html);
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("onclick", html);
        Assert.DoesNotContain("javascript:", html);
        Assert.DoesNotContain("<iframe", html);
        Assert.DoesNotContain("<form", html);
        Assert.DoesNotContain("<input", html);
        Assert.DoesNotContain(" src=\"https://tracker.example", html);
        Assert.Contains("data-blocked-src=\"https://tracker.example/p.gif\"", html);
        Assert.Contains("href=\"https://firma.rs/ponuda\"", html);
        Assert.Contains("target=\"_blank\"", html);
        Assert.Contains("rel=\"noopener noreferrer\"", html);
        Assert.True(MailHtml.HasBlockedImages(html));
    }

    [Fact]
    public void Sanitizer_AllowRemoteImages_KeepsSrc()
    {
        var html = MailHtml.Sanitize(Hostile, allowRemoteImages: true);

        Assert.Contains("src=\"https://tracker.example/p.gif\"", html);
        Assert.DoesNotContain("data-blocked-src", html);
        Assert.DoesNotContain("<script", html);
    }

    [Fact]
    public void Sanitizer_CidImage_UsesAttachmentUrl()
    {
        var html = MailHtml.Sanitize("<img src=\"cid:logo@firma\"><img src=\"cid:nema\">", false,
            cid => cid == "logo@firma" ? "/api/mail/messages/1/attachments/0" : null);

        Assert.Contains("src=\"/api/mail/messages/1/attachments/0\"", html);
        Assert.DoesNotContain("cid:", html);
    }

    [Fact]
    public void TextToHtml_EscapesAndKeepsLines()
        => Assert.Equal("<div style=\"white-space:pre-wrap\">a &lt;b&gt;\nc</div>", MailHtml.TextToHtml("a <b>\r\nc"));
}
