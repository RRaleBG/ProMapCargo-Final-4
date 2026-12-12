namespace ProMapCargo.Api.Services.Mail;

/// <summary>
/// The folders the app syncs: Inbox, Sent, Drafts, Trash and Archive. The server's special-use
/// marks win; without them the usual names (English and Serbian) are used.
/// </summary>
public static class MailFolderPicker
{
    public static readonly string[] Synced = ["inbox", "sent", "drafts", "trash", "archive"];

    private static readonly Dictionary<string, string[]> Names = new()
    {
        ["inbox"] = ["INBOX"],
        ["sent"] = ["Sent", "Sent Items", "Sent Mail", "Sent Messages", "Poslato", "Poslate", "Poslata pošta"],
        ["drafts"] = ["Drafts", "Draft", "Nacrti", "Koncepti"],
        ["trash"] = ["Trash", "Deleted Items", "Deleted Messages", "Deleted", "Bin", "Otpad", "Obrisano", "Korpa"],
        ["archive"] = ["Archive", "Archives", "Arhiva"],
    };

    /// <summary>One folder per kind, in the order of <see cref="Synced"/>, SpecialUse set.</summary>
    public static IReadOnlyList<RemoteFolder> Pick(IEnumerable<RemoteFolder> folders)
    {
        var list = folders.ToList();
        var picked = new List<RemoteFolder>();
        foreach (var kind in Synced)
        {
            var folder = list.FirstOrDefault(x => string.Equals(x.SpecialUse, kind, StringComparison.OrdinalIgnoreCase))
                ?? Names[kind].Select(name => list.FirstOrDefault(x =>
                        string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(x.FullName, name, StringComparison.OrdinalIgnoreCase)))
                    .FirstOrDefault(x => x is not null);
            if (folder is not null && picked.All(x => x.FullName != folder.FullName))
            {
                picked.Add(folder with { SpecialUse = kind });
            }
        }

        return picked;
    }
}
