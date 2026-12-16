using System.IO.Compression;

namespace ProMapCargo.Mobile.Maps;

/// <summary>
/// The map's files that come with the app. The label fonts are one zip, unpacked to the phone
/// on the first start of a version (MapLibre reads each letter range as its own file).
/// </summary>
public static class MapAssets
{
    private static Task<string>? glyphs;

    /// <summary>Address of the unpacked fonts, ending with a slash.</summary>
    public static Task<string> GlyphsUrlAsync()
    {
        // A failed try (full storage) is not kept: "Pokušaj ponovo" unpacks again.
        if (glyphs is null || glyphs.IsFaulted)
        {
            glyphs = Task.Run(UnpackGlyphsAsync);
        }

        return glyphs;
    }

    public static async Task<string> ReadTextAsync(string name)
    {
        await using var stream = await FileSystem.OpenAppPackageFileAsync(name).ConfigureAwait(false);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync().ConfigureAwait(false);
    }

    private static async Task<string> UnpackGlyphsAsync()
    {
        var root = Path.Combine(FileSystem.AppDataDirectory, "map-fonts");
        var folder = Path.Combine(root, AppInfo.Current.BuildString);
        if (!Directory.Exists(folder))
        {
            // Unpacked beside and renamed, so an interrupted start leaves no half set behind.
            var temporary = folder + ".tmp";
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }

            await using var asset = await FileSystem.OpenAppPackageFileAsync("map/glyphs.zip").ConfigureAwait(false);
            using var buffer = new MemoryStream();
            await asset.CopyToAsync(buffer).ConfigureAwait(false);
            using (var zip = new ZipArchive(buffer, ZipArchiveMode.Read))
            {
                zip.ExtractToDirectory(temporary);
            }

            Directory.Move(temporary, folder);
        }

        return $"file://{folder}/";
    }
}
