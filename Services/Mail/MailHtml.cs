using System.Net;
using AngleSharp.Dom;
using Ganss.Xss;

namespace ProMapCargo.Api.Services.Mail;

/// <summary>
/// Received mail HTML made safe to show: no scripts, event handlers, frames, forms or
/// javascript: links; links open in a new tab without the opener; remote images are kept out
/// (data-blocked-src) until the reader asks for them, so senders cannot track the opening.
/// Inline (cid:) images point at the attachment endpoint. The page also shows the result in a
/// sandboxed iframe with its own strict CSP, so this is the second line, not the only one.
/// </summary>
public static class MailHtml
{
    private static readonly string[] RemovedTags = ["form", "input", "button", "select", "option", "textarea", "iframe", "frame", "frameset", "object", "embed", "applet", "base", "link", "meta"];

    public static string Sanitize(string html, bool allowRemoteImages, Func<string, string?>? cidUrl = null)
    {
        var sanitizer = new HtmlSanitizer();
        foreach (var tag in RemovedTags)
        {
            sanitizer.AllowedTags.Remove(tag);
        }

        sanitizer.AllowedSchemes.Add("mailto");
        sanitizer.AllowedSchemes.Add("tel");
        sanitizer.AllowedSchemes.Add("cid");
        sanitizer.AllowedAttributes.Add("target");
        sanitizer.AllowedAttributes.Add("rel");
        sanitizer.PostProcessNode += (_, e) =>
        {
            if (e.Node is not IElement element)
            {
                return;
            }

            if (element.LocalName == "a" && element.HasAttribute("href"))
            {
                element.SetAttribute("target", "_blank");
                element.SetAttribute("rel", "noopener noreferrer");
            }
            else if (element.LocalName == "img" && element.GetAttribute("src") is { } src)
            {
                if (src.StartsWith("cid:", StringComparison.OrdinalIgnoreCase))
                {
                    var url = cidUrl?.Invoke(src[4..].Trim('<', '>'));
                    if (url is null)
                    {
                        element.RemoveAttribute("src");
                    }
                    else
                    {
                        element.SetAttribute("src", url);
                    }
                }
                else if (!allowRemoteImages && (src.StartsWith("http:", StringComparison.OrdinalIgnoreCase) || src.StartsWith("https:", StringComparison.OrdinalIgnoreCase) || src.StartsWith("//", StringComparison.Ordinal)))
                {
                    element.RemoveAttribute("src");
                    element.RemoveAttribute("srcset");
                    element.SetAttribute("data-blocked-src", src);
                }
            }
        };

        return sanitizer.Sanitize(html);
    }

    public static bool HasBlockedImages(string sanitizedHtml)
        => sanitizedHtml.Contains("data-blocked-src", StringComparison.Ordinal);

    /// <summary>A plain-text mail shown as HTML, line breaks kept.</summary>
    public static string TextToHtml(string text)
        => "<div style=\"white-space:pre-wrap\">" + WebUtility.HtmlEncode(text.Replace("\r\n", "\n", StringComparison.Ordinal)) + "</div>";

    /// <summary>The iframe document: sanitized body with light defaults (mail HTML brings its own styles).</summary>
    public static string Document(string body)
        => "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
            + "<style>html,body{margin:0;padding:0;background:#fff;color:#1f2d31;font:14px/1.55 Segoe UI,Roboto,Helvetica,Arial,sans-serif;word-wrap:break-word}"
            + "body{padding:16px}img{max-width:100%;height:auto}img[data-blocked-src]{display:inline-block;min-width:24px;min-height:24px;background:#eef2f3;outline:1px dashed #b7c4c6}"
            + "table{max-width:100%}pre{white-space:pre-wrap}blockquote{margin:0 0 0 8px;padding-left:10px;border-left:3px solid #cdd8da;color:#4b5d61}</style>"
            + "</head><body>" + body + "</body></html>";
}
