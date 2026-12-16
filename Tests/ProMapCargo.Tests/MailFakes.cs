using MimeKit;
using ProMapCargo.Api.Services.Accounts;
using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Tests;

internal sealed class FakeCurrentUser(Guid userId, Guid companyId) : ICurrentUserContext
{
    public Guid? UserId { get; set; } = userId;
    public Guid? CompanyId { get; set; } = companyId;
    public bool IsAuthenticated => true;
    public bool IsAdministrator => false;
    public bool IsInRole(string role) => false;
    public bool HasPermission(string permission) => permission == "mail.use";
}

/// <summary>A mail server in memory: folders with messages, failures on demand, sent mail recorded.</summary>
internal sealed class FakeMailConnector : IMailConnector
{
    public Exception? Failure { get; set; }
    public List<MailServerSettings> Tested { get; } = [];
    public List<(MimeMessage Message, string? SentFolder)> Sent { get; } = [];
    public Dictionary<string, FakeFolder> Folders { get; } = new(StringComparer.Ordinal);
    public int SyncCalls { get; private set; }

    public sealed class FakeFolder(string fullName, string? specialUse)
    {
        public RemoteFolder Folder { get; } = new(fullName, fullName, specialUse);
        public uint UidValidity { get; set; } = 1;
        public SortedDictionary<uint, RemoteSummary> Messages { get; } = [];
    }

    public FakeFolder Folder(string name, string? specialUse)
    {
        if (!Folders.TryGetValue(name, out var folder))
        {
            folder = new FakeFolder(name, specialUse);
            Folders[name] = folder;
        }

        return folder;
    }

    public static RemoteSummary Summary(uint uid, bool seen = false, string subject = "Ponuda")
        => new(uid, $"<m{uid}@test>", null, "Pera", "pera@firma.rs", "ja@firma.rs", null, subject,
            new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero).AddMinutes(uid), seen, false, false, false, 1000, "Tekst " + uid);

    public Task TestAsync(MailServerSettings settings, CancellationToken ct)
    {
        Tested.Add(settings);
        return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
    }

    public Task<IReadOnlyList<RemoteFolderState>> SyncAsync(MailServerSettings settings, IReadOnlyDictionary<string, FolderCursor> known, int firstRunLimit, CancellationToken ct)
    {
        SyncCalls++;
        if (Failure is not null)
        {
            return Task.FromException<IReadOnlyList<RemoteFolderState>>(Failure);
        }

        var states = new List<RemoteFolderState>();
        foreach (var folder in Folders.Values)
        {
            var fresh = !known.TryGetValue(folder.Folder.FullName, out var cursor) || cursor.UidValidity != folder.UidValidity;
            var all = folder.Messages.Values.ToList();
            var newOnes = fresh
                ? all.OrderByDescending(x => x.Uid).Take(firstRunLimit).OrderBy(x => x.Uid).ToList()
                : all.Where(x => x.Uid > cursor!.LastUid).ToList();
            var flags = fresh ? [] : all.Where(x => x.Uid >= cursor!.MinUid && x.Uid <= cursor.LastUid)
                .Select(x => new RemoteFlags(x.Uid, x.Seen, x.Flagged, x.Answered)).ToList();
            states.Add(new RemoteFolderState(folder.Folder, folder.UidValidity, newOnes, flags,
                folder.Messages.Keys.ToHashSet(), all.Count(x => !x.Seen), all.Count));
        }

        return Task.FromResult<IReadOnlyList<RemoteFolderState>>(states);
    }

    public Task<RemoteBody> GetBodyAsync(MailServerSettings settings, string folder, uint uid, CancellationToken ct)
        => Task.FromResult(new RemoteBody("<p>Telo " + uid + "</p>", "Telo " + uid, [], null));

    public Task SetFlagsAsync(MailServerSettings settings, string folder, uint uid, bool? seen, bool? flagged, CancellationToken ct)
    {
        var f = Folders[folder];
        var m = f.Messages[uid];
        f.Messages[uid] = m with { Seen = seen ?? m.Seen, Flagged = flagged ?? m.Flagged };
        return Task.CompletedTask;
    }

    public Task MoveAsync(MailServerSettings settings, string folder, uint uid, string targetFolder, CancellationToken ct)
    {
        var message = Folders[folder].Messages[uid];
        Folders[folder].Messages.Remove(uid);
        var target = Folders[targetFolder];
        var newUid = target.Messages.Count == 0 ? 1 : target.Messages.Keys.Max() + 1;
        target.Messages[newUid] = message with { Uid = newUid };
        return Task.CompletedTask;
    }

    /// <summary>SMTP delivers, but the copy to Sent fails.</summary>
    public bool SentCopyFails { get; set; }

    public Task<bool> SendAsync(MailServerSettings settings, MimeMessage message, string? sentFolder, CancellationToken ct)
    {
        if (Failure is not null)
        {
            return Task.FromException<bool>(Failure);
        }

        Sent.Add((message, sentFolder));
        return Task.FromResult(!SentCopyFails);
    }

    public Task<RemoteAttachmentContent?> GetAttachmentAsync(MailServerSettings settings, string folder, uint uid, int index, CancellationToken ct)
        => Task.FromResult<RemoteAttachmentContent?>(new RemoteAttachmentContent([1, 2, 3], "a.pdf", "application/pdf"));
}
