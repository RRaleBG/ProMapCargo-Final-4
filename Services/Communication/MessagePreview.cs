using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Api.Services.Communication;

/// <summary>
/// One line for a private message where there is no room for the message itself: the list of
/// people and the phone notification. A message with only a file says what was sent.
/// </summary>
public static class MessagePreview
{
    public static bool IsImage(string? contentType)
        => contentType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true;

    public static string Of(string? text, string? attachmentContentType, string? attachmentName)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        if (attachmentContentType is null)
        {
            return string.Empty;
        }

        return MessageContent.Kind(attachmentContentType) switch
        {
            "image" => "Fotografija",
            "video" => "Video",
            "pdf" => $"PDF: {attachmentName ?? "dokument"}",
            _ => $"Fajl: {attachmentName ?? "dokument"}",
        };
    }
}
