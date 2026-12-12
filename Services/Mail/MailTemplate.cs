using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ProMapCargo.Api.Services.Mail;

/// <summary>Content of a system mail; IntroHtml is trusted HTML written by the app.</summary>
public sealed record MailTemplateContent(string Title, string IntroHtml, string? ButtonText, string? ButtonUrl, string? FooterNote);

/// <summary>Company data shown in the mail footer (Podešavanja · Podaci firme).</summary>
public sealed record CompanyMailInfo(string Name, string? Address, string? Phone, string? Email)
{
    public static readonly CompanyMailInfo Default = new("ProMap Cargo", null, null, null);

    public static CompanyMailInfo From(ProMapCargo.Api.Models.Company? company)
    {
        if (company is null)
        {
            return Default;
        }

        var place = string.Join(", ", new[] { company.Address, company.City }.Where(x => !string.IsNullOrWhiteSpace(x)));
        return new CompanyMailInfo(company.Name, place.Length > 0 ? place : null, company.DispatchPhone, company.Email);
    }
}

/// <summary>
/// The ProMap mail layout: table-based HTML with inline styles only (mail clients drop
/// stylesheets), dark header band with the wordmark, white card, teal button, company footer,
/// plus a plain-text alternative built from the same content.
/// </summary>
public static partial class MailTemplate
{
    private const string Dark = "#0b171b";
    private const string Teal = "#2dd4bf";
    private const string Emerald = "#10b981";
    private const string Muted = "#6b7c80";

    public static (string Html, string Text) Render(MailTemplateContent content, CompanyMailInfo company)
    {
        var card = new StringBuilder();
        card.Append("<h1 style=\"margin:0 0 16px;font-size:22px;line-height:1.3;color:#0b171b;\">")
            .Append(WebUtility.HtmlEncode(content.Title)).Append("</h1>");
        card.Append("<div style=\"font-size:15px;line-height:1.6;color:#1f2d31;\">").Append(content.IntroHtml).Append("</div>");

        if (!string.IsNullOrWhiteSpace(content.ButtonUrl) && !string.IsNullOrWhiteSpace(content.ButtonText))
        {
            card.Append("<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"margin:24px 0 8px;\"><tr>")
                .Append("<td style=\"border-radius:8px;background:").Append(Emerald).Append(";\">")
                .Append("<a href=\"").Append(WebUtility.HtmlEncode(content.ButtonUrl)).Append("\" ")
                .Append("style=\"display:inline-block;padding:12px 22px;font-size:15px;font-weight:600;color:#ffffff;text-decoration:none;border-radius:8px;\">")
                .Append(WebUtility.HtmlEncode(content.ButtonText)).Append("</a></td></tr></table>");
        }

        if (!string.IsNullOrWhiteSpace(content.FooterNote))
        {
            card.Append("<p style=\"margin:16px 0 0;font-size:13px;color:").Append(Muted).Append(";\">")
                .Append(WebUtility.HtmlEncode(content.FooterNote)).Append("</p>");
        }

        var html = Layout(card.ToString(), company);

        var text = new StringBuilder();
        text.AppendLine(content.Title).AppendLine();
        text.AppendLine(HtmlToText(content.IntroHtml));
        if (!string.IsNullOrWhiteSpace(content.ButtonUrl))
        {
            text.AppendLine().Append(content.ButtonText ?? "Link").Append(": ").AppendLine(content.ButtonUrl);
        }

        if (!string.IsNullOrWhiteSpace(content.FooterNote))
        {
            text.AppendLine().AppendLine(content.FooterNote);
        }

        text.AppendLine().AppendLine("--").Append(FooterText(company));
        return (html, text.ToString());
    }

    /// <summary>A mail the user wrote, framed in the ProMap layout ("ProMap šablon" on).</summary>
    public static string WrapUserBody(string bodyHtml, CompanyMailInfo company)
        => Layout("<div style=\"font-size:15px;line-height:1.6;color:#1f2d31;\">" + bodyHtml + "</div>", company);

    /// <summary>Plain text of trusted app HTML (paragraphs and breaks become new lines).</summary>
    public static string HtmlToText(string html)
    {
        var text = BlockBreak().Replace(html, "\n");
        text = Tag().Replace(text, "");
        text = WebUtility.HtmlDecode(text);
        return ManyNewLines().Replace(text, "\n\n").Trim();
    }

    private static string Layout(string cardHtml, CompanyMailInfo company)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html lang=\"sr\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"></head>");
        sb.Append("<body style=\"margin:0;padding:0;background:#eef2f3;font-family:Segoe UI,Roboto,Helvetica,Arial,sans-serif;\">");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:#eef2f3;\"><tr><td align=\"center\" style=\"padding:24px 12px;\">");
        sb.Append("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"max-width:600px;\">");
        sb.Append("<tr><td style=\"background:").Append(Dark).Append(";border-radius:12px 12px 0 0;padding:18px 28px;border-bottom:3px solid ").Append(Teal).Append(";\">")
            .Append("<span style=\"font-size:20px;font-weight:700;color:#ffffff;letter-spacing:.3px;\">ProMap <span style=\"color:").Append(Teal).Append(";\">Cargo</span></span>")
            .Append("</td></tr>");
        sb.Append("<tr><td style=\"background:#ffffff;padding:28px;\">").Append(cardHtml).Append("</td></tr>");
        sb.Append("<tr><td style=\"background:#f6f8f8;border-radius:0 0 12px 12px;padding:16px 28px;font-size:12px;line-height:1.6;color:").Append(Muted).Append(";\">")
            .Append(FooterHtml(company)).Append("</td></tr>");
        sb.Append("</table></td></tr></table></body></html>");
        return sb.ToString();
    }

    private static string FooterHtml(CompanyMailInfo company)
        => string.Join("<br>", FooterLines(company).Select(WebUtility.HtmlEncode));

    private static string FooterText(CompanyMailInfo company) => string.Join("\n", FooterLines(company));

    private static IEnumerable<string> FooterLines(CompanyMailInfo company)
    {
        yield return company.Name;
        var contact = string.Join(" · ", new[] { company.Address, company.Phone, company.Email }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (contact.Length > 0)
        {
            yield return contact;
        }

        yield return "Poslato iz ProMap Cargo";
    }

    [GeneratedRegex(@"<\s*(br|/p|/div|/li|/h\d)\s*/?\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockBreak();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ManyNewLines();
}
