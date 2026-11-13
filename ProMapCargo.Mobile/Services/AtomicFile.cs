namespace ProMapCargo.Mobile.Services;

/// <summary>
/// Writes a file through a temporary copy and a rename, so a crash, a killed app or a
/// reader at the same moment never sees an empty or half-written file (queues, manifests).
/// </summary>
public static class AtomicFile
{
    public static void WriteAllText(string path, string contents)
    {
        var tempPath = TempPathFor(path);
        File.WriteAllText(tempPath, contents);
        File.Move(tempPath, path, overwrite: true);
    }

    public static void WriteAllBytes(string path, byte[] bytes)
    {
        var tempPath = TempPathFor(path);
        File.WriteAllBytes(tempPath, bytes);
        File.Move(tempPath, path, overwrite: true);
    }

    // Unique per write: two writers of the same file never share a temporary copy.
    private static string TempPathFor(string path) => $"{path}.{Guid.NewGuid():N}.tmp";
}
