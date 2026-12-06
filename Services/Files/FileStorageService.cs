using System.Text.Json;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Files;

/// <summary>
/// Receipts and scanned documents: stored on disk under Storage:UploadsPath (default
/// App_Data/uploads), one folder per company; the database keeps the reference.
/// </summary>
public sealed class FileStorageService(ProMapCargoDbContext db, ICurrentUserContext current, IConfiguration configuration, IWebHostEnvironment environment)
{
    public const long MaxBytes = 10 * 1024 * 1024;

    /// <summary>Videos are accepted only where the caller allows them (private messages): a phone video is larger.</summary>
    public const long MaxVideoBytes = 50 * 1024 * 1024;

    private static readonly Dictionary<string, string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".webp"] = "image/webp",
        [".gif"] = "image/gif",
    };

    private string Root => configuration["Storage:UploadsPath"] is { Length: > 0 } path
        ? path
        : Path.Combine(environment.ContentRootPath, "App_Data", "uploads");

    /// <summary>Saves the upload and adds its record to the context (saved by the caller).</summary>
    public Task<StoredFile?> SaveAsync(IFormFile? file, Guid companyId, CancellationToken ct)
        => SaveAsync(file, companyId, allowVideo: false, ct);

    /// <summary>
    /// The same, and with allowVideo also MP4, MOV, 3GP and WEBM videos up to 50 MB (recognised by
    /// their content like the pictures).
    /// </summary>
    public async Task<StoredFile?> SaveAsync(IFormFile? file, Guid companyId, bool allowVideo, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return null;
        }

        var video = allowVideo ? await SniffVideoAsync(file, ct) : null;
        if (video is not null && file.Length > MaxVideoBytes)
        {
            throw new ArgumentException("Video može imati najviše 50 MB.");
        }

        if (video is null && file.Length > MaxBytes)
        {
            throw new ArgumentException("Fajl može imati najviše 10 MB.");
        }

        // What the file is comes from its first bytes, not from its name or the browser's
        // label. Pictures are often named wrongly (a WEBP or JPEG saved as "slika.png", a
        // photo without an extension): they are stored as what they really are. A name that
        // lies about anything else (an HTML page renamed to .pdf) is still refused.
        string extension;
        string contentType;
        if (video is { } clip)
        {
            (extension, contentType) = clip;
        }
        else if (await SniffImageAsync(file, ct) is { } image)
        {
            (extension, contentType) = image;
        }
        else
        {
            extension = Path.GetExtension(file.FileName);
            if (await IsHeicAsync(file, ct))
            {
                throw new ArgumentException("HEIC slike (iPhone) nisu podržane. Sačuvajte sliku kao JPG ili PNG pa pokušajte ponovo.");
            }

            if (!AllowedTypes.TryGetValue(extension, out contentType!) || contentType != "application/pdf")
            {
                throw new ArgumentException(allowVideo
                    ? "Dozvoljeni su slike (JPG, PNG, WEBP, GIF), PDF i video (MP4, MOV, 3GP, WEBM)."
                    : "Dozvoljeni su PDF fajlovi i slike JPG, PNG, WEBP i GIF.");
            }

            if (!await HasSignatureAsync(file, contentType, ct))
            {
                throw new ArgumentException("Fajl nije ispravan PDF.");
            }
        }

        var id = Guid.NewGuid();
        // Stored with "/" whatever the server runs on: the same database serves the API on Windows
        // (development) and in Docker (Linux), where "company\file.jpg" would be one odd file name.
        var relative = $"{companyId}/{id}{extension.ToLowerInvariant()}";
        var fullPath = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        await using (var stream = File.Create(fullPath))
        {
            await file.CopyToAsync(stream, ct);
        }

        var stored = new StoredFile
        {
            Id = id,
            CompanyId = companyId,
            FileName = Path.GetFileName(file.FileName),
            ContentType = contentType,
            SizeBytes = file.Length,
            StoragePath = relative,
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedByUserId = current.UserId,
        };
        db.StoredFiles.Add(stored);
        return stored;
    }

    public string FullPath(StoredFile file)
        => Path.Combine(Root, file.StoragePath.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar));

    private static async Task<byte[]> HeadAsync(IFormFile file, int count, CancellationToken ct)
    {
        var head = new byte[count];
        await using var stream = file.OpenReadStream();
        var read = await stream.ReadAtLeastAsync(head, count, throwOnEndOfStream: false, ct);
        return read == count ? head : head[..read];
    }

    /// <summary>The picture format the content really has (and the extension it is stored with), or null.</summary>
    private static async Task<(string Extension, string ContentType)?> SniffImageAsync(IFormFile file, CancellationToken ct)
    {
        var head = await HeadAsync(file, 12, ct);
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return (".jpg", "image/jpeg");
        if (head.Length >= 8 && head.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return (".png", "image/png");
        if (head.Length >= 12 && head.AsSpan(0, 4).SequenceEqual("RIFF"u8) && head.AsSpan(8, 4).SequenceEqual("WEBP"u8)) return (".webp", "image/webp");
        if (head.Length >= 6 && (head.AsSpan(0, 6).SequenceEqual("GIF87a"u8) || head.AsSpan(0, 6).SequenceEqual("GIF89a"u8))) return (".gif", "image/gif");
        return null;
    }

    /// <summary>
    /// The video format the content really has: ISO media ("....ftyp" + brand: MP4 and phone
    /// recordings, QuickTime MOV, 3GP) or Matroska/WEBM. HEIC/AVIF pictures share the "ftyp" box
    /// and are not videos.
    /// </summary>
    private static async Task<(string Extension, string ContentType)?> SniffVideoAsync(IFormFile file, CancellationToken ct)
    {
        var head = await HeadAsync(file, 12, ct);
        if (head.Length >= 4 && head[0] == 0x1A && head[1] == 0x45 && head[2] == 0xDF && head[3] == 0xA3) return (".webm", "video/webm");
        if (head.Length < 12 || !head.AsSpan(4, 4).SequenceEqual("ftyp"u8)) return null;
        var brand = System.Text.Encoding.ASCII.GetString(head, 8, 4);
        return brand switch
        {
            "heic" or "heix" or "hevc" or "hevx" or "mif1" or "msf1" or "avif" or "avis" => null,
            "qt  " => (".mov", "video/quicktime"),
            _ when brand.StartsWith("3g", StringComparison.Ordinal) => (".3gp", "video/3gpp"),
            _ => (".mp4", "video/mp4"),
        };
    }

    // "....ftypheic" and its relatives: photos from an iPhone, which browsers cannot show.
    private static async Task<bool> IsHeicAsync(IFormFile file, CancellationToken ct)
    {
        var head = await HeadAsync(file, 12, ct);
        if (head.Length < 12 || !head.AsSpan(4, 4).SequenceEqual("ftyp"u8)) return false;
        var brand = System.Text.Encoding.ASCII.GetString(head, 8, 4);
        return brand is "heic" or "heix" or "hevc" or "hevx" or "mif1" or "msf1";
    }

    private static async Task<bool> HasSignatureAsync(IFormFile file, string contentType, CancellationToken ct)
    {
        if (contentType == "image/webp")
        {
            // "RIFF" + 4 bytes of size + "WEBP".
            var riff = new byte[12];
            await using var webp = file.OpenReadStream();
            return await webp.ReadAtLeastAsync(riff, riff.Length, throwOnEndOfStream: false, ct) == riff.Length
                   && riff.AsSpan(0, 4).SequenceEqual("RIFF"u8) && riff.AsSpan(8, 4).SequenceEqual("WEBP"u8);
        }

        byte[] expected = contentType switch
        {
            "application/pdf" => "%PDF"u8.ToArray(),
            "image/jpeg" => [0xFF, 0xD8, 0xFF],
            "image/png" => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
            _ => [],
        };

        var head = new byte[expected.Length];
        await using var stream = file.OpenReadStream();
        var read = await stream.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
        return read == head.Length && head.AsSpan().SequenceEqual(expected);
    }
}
