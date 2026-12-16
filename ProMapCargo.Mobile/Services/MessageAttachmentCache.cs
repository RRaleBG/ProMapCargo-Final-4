namespace ProMapCargo.Mobile.Services;

/// <summary>
/// Files of private messages (photos, videos, PDF) kept on the phone: the server serves them only
/// with the token, so they are downloaded once (streamed, a video can be 50 MB) and then shown
/// or opened from here, also without signal.
/// </summary>
public sealed class MessageAttachmentCache(ApiClient apiClient)
{
    private readonly SemaphoreSlim gate = new(2, 2);

    private static string Folder => Path.Combine(FileSystem.CacheDirectory, "message-files");

    /// <summary>The local file of the message's attachment if it is already on the phone.</summary>
    public static string? Cached(Guid messageId, DirectAttachment attachment)
    {
        var path = PathOf(messageId, attachment);
        return File.Exists(path) ? path : null;
    }

    /// <summary>The local file, downloaded if needed; null without signal or when the file is gone.</summary>
    public async Task<string?> GetAsync(Guid messageId, DirectAttachment attachment, CancellationToken cancellationToken)
    {
        var path = PathOf(messageId, attachment);
        if (File.Exists(path))
        {
            return path;
        }

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (File.Exists(path))
            {
                return path;
            }

            Directory.CreateDirectory(Folder);
            await apiClient.DownloadPathToFileAsync(attachment.Url, path, cancellationToken).ConfigureAwait(false);
            return path;
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    // The extension matters: the phone's viewer picks the app by it (video player, PDF reader).
    private static string PathOf(Guid messageId, DirectAttachment attachment)
    {
        var extension = attachment.ContentType.ToLowerInvariant() switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            "image/gif" => ".gif",
            "video/mp4" => ".mp4",
            "video/quicktime" => ".mov",
            "video/3gpp" => ".3gp",
            "video/webm" => ".webm",
            "application/pdf" => ".pdf",
            _ => Path.GetExtension(attachment.Name) is { Length: > 0 } ext ? ext.ToLowerInvariant() : ".bin",
        };
        return Path.Combine(Folder, $"{messageId:N}{extension}");
    }
}
