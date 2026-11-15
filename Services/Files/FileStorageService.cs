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

    private static readonly Dictionary<string, string> AllowedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".webp"] = "image/webp",
    };

    private string Root => configuration["Storage:UploadsPath"] is { Length: > 0 } path
        ? path
        : Path.Combine(environment.ContentRootPath, "App_Data", "uploads");

    /// <summary>Saves the upload and adds its record to the context (saved by the caller).</summary>
    public async Task<StoredFile?> SaveAsync(IFormFile? file, Guid companyId, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            return null;
        }

        var extension = Path.GetExtension(file.FileName);
        if (!AllowedTypes.TryGetValue(extension, out var contentType))
        {
            throw new ArgumentException("Dozvoljeni su samo PDF, JPG, PNG i WEBP fajlovi.");
        }

        if (file.Length > MaxBytes)
        {
            throw new ArgumentException("Fajl može imati najviše 10 MB.");
        }

        // The name can lie: the first bytes must match the type, so an HTML or script page
        // renamed to .pdf is not stored and later served from our origin.
        if (!await HasSignatureAsync(file, contentType, ct))
        {
            throw new ArgumentException("Sadržaj fajla ne odgovara njegovom tipu. Sačuvajte sliku kao JPG ili PNG pa pokušajte ponovo.");
        }

        var id = Guid.NewGuid();
        var relative = Path.Combine(companyId.ToString(), $"{id}{extension.ToLowerInvariant()}");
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

    public string FullPath(StoredFile file) => Path.Combine(Root, file.StoragePath);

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
