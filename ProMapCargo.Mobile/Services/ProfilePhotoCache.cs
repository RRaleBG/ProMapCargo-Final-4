using System.Security.Cryptography;
using System.Text;

namespace ProMapCargo.Mobile.Services;

/// <summary>
/// Profile photos of the people in "Poruke", kept on the phone: the server serves them only
/// with the token (api/files), so an Image cannot load them by URL. One file per photo
/// address: a new photo has a new address and is downloaded once.
/// </summary>
public sealed class ProfilePhotoCache(ApiClient apiClient)
{
    private readonly SemaphoreSlim gate = new(2, 2);

    private static string Folder => Path.Combine(FileSystem.CacheDirectory, "profile-photos");

    /// <summary>The local file of the photo, downloaded if needed; null without a photo or without signal.</summary>
    public async Task<string?> GetAsync(string? photoUrl, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(photoUrl))
        {
            return null;
        }

        var path = Path.Combine(Folder, FileName(photoUrl));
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

            var bytes = await apiClient.DownloadPathAsync(photoUrl, cancellationToken).ConfigureAwait(false);
            if (bytes.Length == 0)
            {
                return null;
            }

            Directory.CreateDirectory(Folder);
            AtomicFile.WriteAllBytes(path, bytes);
            return path;
        }
        catch (Exception)
        {
            // No signal or the photo was removed: initials instead.
            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    private static string FileName(string photoUrl)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(photoUrl)))[..32].ToLowerInvariant() + ".img";
}
