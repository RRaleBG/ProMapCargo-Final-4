using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Search;
using MailKit.Security;
using MimeKit;
using ProMapCargo.Api.Models.Mail;

namespace ProMapCargo.Api.Services.Mail;

/// <summary>
/// IMAP and SMTP through MailKit. Every call opens its own connection (sync every 2 minutes,
/// a few clicks in between), so no connection is kept per user.
/// </summary>
public sealed class MailKitConnector : IMailConnector
{
    private const int MaxInlineImageBytes = 2 * 1024 * 1024;
    private const int MaxInlineBytes = 8 * 1024 * 1024;

    /// <summary>New messages read per folder in one sync; the rest follow in the next ones.</summary>
    private const int MaxNewPerSync = 500;
    /// <summary>Flags are refreshed for the newest cached messages only.</summary>
    private const int MaxFlagRefresh = 2000;
    private const int TimeoutMs = 30_000;

    public async Task TestAsync(MailServerSettings settings, CancellationToken ct)
    {
        using (var imap = await ImapAsync(settings, ct).ConfigureAwait(false))
        {
            await imap.DisconnectAsync(true, ct).ConfigureAwait(false);
        }

        using var smtp = await SmtpAsync(settings, ct).ConfigureAwait(false);
        await smtp.DisconnectAsync(true, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<RemoteFolderState>> SyncAsync(MailServerSettings settings, IReadOnlyDictionary<string, FolderCursor> known, int firstRunLimit, CancellationToken ct)
    {
        using var client = await ImapAsync(settings, ct).ConfigureAwait(false);
        var folders = new Dictionary<string, IMailFolder>(StringComparer.Ordinal) { [client.Inbox.FullName] = client.Inbox };
        if (client.PersonalNamespaces.Count > 0)
        {
            foreach (var folder in await client.GetFoldersAsync(client.PersonalNamespaces[0], false, ct).ConfigureAwait(false))
            {
                folders.TryAdd(folder.FullName, folder);
            }
        }

        var remote = folders.Values.Select(f => new RemoteFolder(f.FullName, f.Name, f == client.Inbox ? "inbox" : SpecialUse(f.Attributes)));
        var states = new List<RemoteFolderState>();
        foreach (var picked in MailFolderPicker.Pick(remote))
        {
            var folder = folders[picked.FullName];
            await folder.OpenAsync(FolderAccess.ReadOnly, ct).ConfigureAwait(false);
            var uids = await folder.SearchAsync(SearchQuery.All, ct).ConfigureAwait(false);
            var unread = (await folder.SearchAsync(SearchQuery.NotSeen, ct).ConfigureAwait(false)).Count;
            var fresh = !known.TryGetValue(picked.FullName, out var cursor) || cursor.UidValidity != folder.UidValidity;

            var newUids = fresh
                ? uids.OrderByDescending(x => x.Id).Take(firstRunLimit).OrderBy(x => x.Id).ToList()
                : uids.Where(x => x.Id > cursor!.LastUid).OrderBy(x => x.Id).Take(MaxNewPerSync).ToList();
            var summaries = newUids.Count == 0
                ? []
                : await folder.FetchAsync(newUids, new FetchRequest(
                    MessageSummaryItems.UniqueId | MessageSummaryItems.Envelope | MessageSummaryItems.Flags
                    | MessageSummaryItems.InternalDate | MessageSummaryItems.Size | MessageSummaryItems.PreviewText
                    | MessageSummaryItems.BodyStructure), ct).ConfigureAwait(false);

            IReadOnlyList<RemoteFlags> flags = [];
            if (!fresh)
            {
                var cached = uids.Where(x => x.Id >= cursor!.MinUid && x.Id <= cursor.LastUid).OrderByDescending(x => x.Id).Take(MaxFlagRefresh).ToList();
                if (cached.Count > 0)
                {
                    var fetched = await folder.FetchAsync(cached, new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.Flags), ct).ConfigureAwait(false);
                    flags = fetched.Select(x => new RemoteFlags(x.UniqueId.Id, Has(x, MessageFlags.Seen), Has(x, MessageFlags.Flagged), Has(x, MessageFlags.Answered))).ToList();
                }
            }

            states.Add(new RemoteFolderState(picked, folder.UidValidity, summaries.Select(Summary).ToList(), flags,
                uids.Select(x => x.Id).ToHashSet(), unread, uids.Count));
            await folder.CloseAsync(false, ct).ConfigureAwait(false);
        }

        await client.DisconnectAsync(true, ct).ConfigureAwait(false);
        return states;
    }

    public async Task<RemoteBody> GetBodyAsync(MailServerSettings settings, string folder, uint uid, CancellationToken ct)
    {
        var message = await MessageAsync(settings, folder, uid, ct).ConfigureAwait(false);
        var parts = Parts(message).ToList();
        var contents = parts.Select(Decode).ToList();
        var attachments = parts.Select((part, index) => new RemoteAttachment(
            index, FileName(part, index), part.ContentType.MimeType, contents[index].LongLength, part.ContentId)).ToList();

        // Inline (cid:) images go into the body as data: URIs: the sandboxed reader frame cannot send
        // the sign-in cookie, and one IMAP connection per picture would hit provider limits.
        var inline = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        long inlineBytes = 0;
        for (var i = 0; i < parts.Count; i++)
        {
            var cid = parts[i].ContentId?.Trim('<', '>');
            if (string.IsNullOrEmpty(cid) || !MailHtml.IsInlineImageType(parts[i].ContentType.MimeType)
                || contents[i].Length > MaxInlineImageBytes || inlineBytes + contents[i].Length > MaxInlineBytes)
            {
                continue;
            }

            inlineBytes += contents[i].Length;
            inline[cid] = $"data:{parts[i].ContentType.MimeType.ToLowerInvariant()};base64,{Convert.ToBase64String(contents[i])}";
        }

        var html = message.HtmlBody is { } h && inline.Count > 0 ? MailHtml.EmbedCid(h, inline) : message.HtmlBody;
        return new RemoteBody(html, message.TextBody, attachments,
            message.References.Count == 0 ? null : string.Join(" ", message.References.Select(x => "<" + x + ">")));
    }

    public async Task<RemoteAttachmentContent?> GetAttachmentAsync(MailServerSettings settings, string folder, uint uid, int index, CancellationToken ct)
    {
        var message = await MessageAsync(settings, folder, uid, ct).ConfigureAwait(false);
        var part = Parts(message).ElementAtOrDefault(index);
        return part is null ? null : new RemoteAttachmentContent(Decode(part), FileName(part, index), part.ContentType.MimeType);
    }

    public async Task SetFlagsAsync(MailServerSettings settings, string folder, uint uid, bool? seen, bool? flagged, CancellationToken ct)
    {
        using var client = await ImapAsync(settings, ct).ConfigureAwait(false);
        var mailFolder = await FolderAsync(client, folder, ct).ConfigureAwait(false);
        await mailFolder.OpenAsync(FolderAccess.ReadWrite, ct).ConfigureAwait(false);
        var id = new UniqueId(uid);
        await StoreAsync(mailFolder, id, MessageFlags.Seen, seen, ct).ConfigureAwait(false);
        await StoreAsync(mailFolder, id, MessageFlags.Flagged, flagged, ct).ConfigureAwait(false);
        await client.DisconnectAsync(true, ct).ConfigureAwait(false);
    }

    public async Task MoveAsync(MailServerSettings settings, string folder, uint uid, string targetFolder, CancellationToken ct)
    {
        using var client = await ImapAsync(settings, ct).ConfigureAwait(false);
        var source = await FolderAsync(client, folder, ct).ConfigureAwait(false);
        var target = await FolderAsync(client, targetFolder, ct).ConfigureAwait(false);
        await source.OpenAsync(FolderAccess.ReadWrite, ct).ConfigureAwait(false);
        await source.MoveToAsync([new UniqueId(uid)], new MoveRequest(target), ct).ConfigureAwait(false);
        await client.DisconnectAsync(true, ct).ConfigureAwait(false);
    }

    public async Task<bool> SendAsync(MailServerSettings settings, MimeMessage message, string? sentFolder, CancellationToken ct)
    {
        using (var smtp = await SmtpAsync(settings, ct).ConfigureAwait(false))
        {
            await smtp.SendAsync(message, ct).ConfigureAwait(false);
            await smtp.DisconnectAsync(true, ct).ConfigureAwait(false);
        }

        // Gmail files sent mail by itself; elsewhere the copy goes to Sent over IMAP.
        if (sentFolder is null || settings.SmtpHost.EndsWith("gmail.com", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // The mail is already out: a failed copy (full mailbox, IMAP hiccup) must not look like a failed send.
        try
        {
            using var client = await ImapAsync(settings, ct).ConfigureAwait(false);
            var sent = await FolderAsync(client, sentFolder, ct).ConfigureAwait(false);
            await sent.OpenAsync(FolderAccess.ReadWrite, ct).ConfigureAwait(false);
            await sent.AppendAsync(new AppendRequest(message, MessageFlags.Seen), ct).ConfigureAwait(false);
            await client.DisconnectAsync(true, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private static async Task<MimeMessage> MessageAsync(MailServerSettings settings, string folder, uint uid, CancellationToken ct)
    {
        using var client = await ImapAsync(settings, ct).ConfigureAwait(false);
        var mailFolder = await FolderAsync(client, folder, ct).ConfigureAwait(false);
        await mailFolder.OpenAsync(FolderAccess.ReadOnly, ct).ConfigureAwait(false);
        var message = await mailFolder.GetMessageAsync(new UniqueId(uid), ct).ConfigureAwait(false);
        await client.DisconnectAsync(true, ct).ConfigureAwait(false);
        return message;
    }

    private static async Task<ImapClient> ImapAsync(MailServerSettings s, CancellationToken ct)
    {
        var client = new ImapClient { Timeout = TimeoutMs };
        try
        {
            await client.ConnectAsync(s.ImapHost, s.ImapPort, Socket(s.ImapSecurity), ct).ConfigureAwait(false);
            await client.AuthenticateAsync(s.UserName, s.Password, ct).ConfigureAwait(false);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task<SmtpClient> SmtpAsync(MailServerSettings s, CancellationToken ct)
    {
        var client = new SmtpClient { Timeout = TimeoutMs };
        try
        {
            await client.ConnectAsync(s.SmtpHost, s.SmtpPort, Socket(s.SmtpSecurity), ct).ConfigureAwait(false);
            if (client.AuthenticationMechanisms.Count > 0)
            {
                await client.AuthenticateAsync(s.UserName, s.Password, ct).ConfigureAwait(false);
            }

            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task<IMailFolder> FolderAsync(ImapClient client, string fullName, CancellationToken ct)
        => string.Equals(fullName, client.Inbox.FullName, StringComparison.OrdinalIgnoreCase)
            ? client.Inbox
            : await client.GetFolderAsync(fullName, ct).ConfigureAwait(false);

    private static Task StoreAsync(IMailFolder folder, UniqueId id, MessageFlags flag, bool? value, CancellationToken ct)
        => value switch
        {
            true => folder.AddFlagsAsync(id, flag, true, ct),
            false => folder.RemoveFlagsAsync(id, flag, true, ct),
            null => Task.CompletedTask,
        };

    private static SecureSocketOptions Socket(MailSecurity security) => security switch
    {
        MailSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
        MailSecurity.StartTls => SecureSocketOptions.StartTls,
        _ => SecureSocketOptions.None,
    };

    private static string? SpecialUse(FolderAttributes attributes)
        => attributes.HasFlag(FolderAttributes.Sent) ? "sent"
            : attributes.HasFlag(FolderAttributes.Drafts) ? "drafts"
            : attributes.HasFlag(FolderAttributes.Trash) ? "trash"
            : attributes.HasFlag(FolderAttributes.Archive) ? "archive"
            : attributes.HasFlag(FolderAttributes.Junk) ? "junk"
            : null;

    private static bool Has(IMessageSummary summary, MessageFlags flag) => summary.Flags is { } flags && flags.HasFlag(flag);

    private static RemoteSummary Summary(IMessageSummary s)
    {
        var envelope = s.Envelope;
        var from = envelope?.From.Mailboxes.FirstOrDefault();
        return new RemoteSummary(
            s.UniqueId.Id,
            Cut(envelope?.MessageId, 998),
            Cut(envelope?.InReplyTo, 998),
            Cut(from?.Name, 320) ?? "",
            Cut(from?.Address, 320) ?? "",
            envelope is null ? "" : string.Join(", ", envelope.To.Mailboxes.Select(x => x.ToString())),
            envelope is null || envelope.Cc.Count == 0 ? null : string.Join(", ", envelope.Cc.Mailboxes.Select(x => x.ToString())),
            Cut(envelope?.Subject, 1000) ?? "",
            envelope?.Date ?? s.InternalDate ?? DateTimeOffset.UtcNow,
            Has(s, MessageFlags.Seen), Has(s, MessageFlags.Flagged), Has(s, MessageFlags.Answered),
            s.Body is not null && s.Attachments.Any(),
            (int)Math.Min(s.Size ?? 0, int.MaxValue),
            Cut(s.PreviewText?.ReplaceLineEndings(" ").Trim(), 300) ?? "");
    }

    /// <summary>Attachments and inline images, in a stable order (the index the page asks for).</summary>
    private static List<MimePart> Parts(MimeMessage message)
        => message.BodyParts.OfType<MimePart>()
            .Where(p => p.IsAttachment || (p.ContentId is not null && !p.ContentType.IsMimeType("text", "*")))
            .ToList();

    private static string FileName(MimePart part, int index)
        => string.IsNullOrWhiteSpace(part.FileName) ? $"prilog-{index + 1}" : part.FileName;

    private static byte[] Decode(MimePart part)
    {
        using var stream = new MemoryStream();
        part.Content?.DecodeTo(stream);
        return stream.ToArray();
    }

    private static string? Cut(string? value, int max) => value is null ? null : value.Length <= max ? value : value[..max];
}
