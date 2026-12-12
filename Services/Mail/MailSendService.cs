using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Models.Mail;
using ProMapCargo.Api.Services.Accounts;

namespace ProMapCargo.Api.Services.Mail;

public sealed record MailAttachmentInput(string FileName, string ContentType, byte[] Content);

/// <summary>A mail written on the Mail page. Html comes from the page's editor.</summary>
public sealed record MailSendInput(
    Guid AccountId, string To, string? Cc, string? Bcc, string Subject, string Html,
    bool UseTemplate, Guid? InReplyToId, IReadOnlyList<MailAttachmentInput> Attachments);

public sealed record MailSendResult(bool Success, string Message, int StatusCode)
{
    public static MailSendResult Ok() => new(true, "Mail je poslat.", 200);
    public static MailSendResult Fail(int status, string message) => new(false, message, status);
}

/// <summary>At most 60 mails per user per hour (a stolen session cannot be used to spam).</summary>
public sealed class MailSendLimiter(TimeProvider time)
{
    public const int PerHour = 60;
    private readonly ConcurrentDictionary<Guid, Queue<DateTimeOffset>> sent = new();

    /// <summary>Counts the mail and returns true when the user may still send one.</summary>
    public bool TryTake(Guid userId)
    {
        var queue = sent.GetOrAdd(userId, _ => new Queue<DateTimeOffset>());
        var now = time.GetUtcNow();
        lock (queue)
        {
            while (queue.Count > 0 && now - queue.Peek() >= TimeSpan.FromHours(1))
            {
                queue.Dequeue();
            }

            if (queue.Count >= PerHour)
            {
                return false;
            }

            queue.Enqueue(now);
            return true;
        }
    }
}

/// <summary>
/// Sends a mail from one of the user's own accounts over its SMTP server: signature once,
/// ProMap template on request, reply headers, attachments (25 MB together), a copy in Sent.
/// </summary>
public sealed class MailSendService(
    ProMapCargoDbContext db,
    ICurrentUserContext currentUser,
    IMailConnector connector,
    MailPasswordProtector protector,
    MailSendLimiter limiter,
    IMailSyncTrigger sync)
{
    public const long MaxAttachmentBytes = 25L * 1024 * 1024;
    private const string SignatureMarker = "data-pm-signature";

    public async Task<MailSendResult> SendAsync(MailSendInput input, CancellationToken ct)
    {
        if (currentUser.UserId is not Guid userId)
        {
            return MailSendResult.Fail(401, "Prijavite se.");
        }

        var account = await db.MailAccounts.SingleOrDefaultAsync(x => x.Id == input.AccountId && x.UserId == userId, ct).ConfigureAwait(false);
        if (account is null || !account.IsActive)
        {
            return MailSendResult.Fail(404, "Mail nalog nije pronađen.");
        }

        if (input.Attachments.Sum(x => (long)x.Content.Length) > MaxAttachmentBytes)
        {
            return MailSendResult.Fail(400, "Prilozi zajedno mogu imati najviše 25 MB.");
        }

        if (!Addresses(input.To, out var to) || to.Count == 0
            || !Addresses(input.Cc, out _) || !Addresses(input.Bcc, out _))
        {
            return MailSendResult.Fail(400, "Proverite adrese primalaca.");
        }

        if (!limiter.TryTake(userId))
        {
            return MailSendResult.Fail(429, "Previše poslatih mailova, pokušajte za nekoliko minuta.");
        }

        var message = await BuildAsync(input, account, ct).ConfigureAwait(false);
        var sentFolder = await db.MailFolders.Where(x => x.AccountId == account.Id && x.SpecialUse == "sent")
            .Select(x => x.FullName).FirstOrDefaultAsync(ct).ConfigureAwait(false);
        bool copied;
        try
        {
            copied = await connector.SendAsync(MailAccountService.Settings(account, protector), message, sentFolder, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MailSendResult.Fail(502, "Slanje nije uspelo: " + ex.Message);
        }

        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            CompanyId = account.CompanyId,
            UserId = userId,
            Action = "Mail.Sent",
            EntityType = nameof(MailAccount),
            EntityId = account.Id.ToString(),
            NewValueJson = System.Text.Json.JsonSerializer.Serialize(new { recipients = message.To.Count + message.Cc.Count + message.Bcc.Count, attachments = input.Attachments.Count }),
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        sync.RequestSync(account.Id);
        return copied ? MailSendResult.Ok() : new MailSendResult(true, "Mail je poslat, ali kopija nije sačuvana u Poslato.", 200);
    }

    public async Task<MimeMessage> BuildAsync(MailSendInput input, MailAccount account, CancellationToken ct)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(account.DisplayName, account.Address));
        Addresses(input.To, out var to);
        Addresses(input.Cc, out var cc);
        Addresses(input.Bcc, out var bcc);
        message.To.AddRange(to);
        message.Cc.AddRange(cc);
        message.Bcc.AddRange(bcc);
        message.Subject = input.Subject.Trim();

        // The editor may already hold the signature (marked div); the marker is checked before
        // sanitizing, which drops data- attributes.
        var hasSignature = input.Html.Contains(SignatureMarker, StringComparison.Ordinal);
        var html = MailHtml.Sanitize(input.Html, allowRemoteImages: true);
        if (!string.IsNullOrEmpty(account.SignatureHtml) && !hasSignature)
        {
            html += "<div " + SignatureMarker + " style=\"margin-top:16px;color:#4b5d61\">" + account.SignatureHtml + "</div>";
        }

        if (input.UseTemplate)
        {
            var company = await db.Companies.AsNoTracking().FirstOrDefaultAsync(x => x.Id == account.CompanyId, ct).ConfigureAwait(false);
            html = MailTemplate.WrapUserBody(html, CompanyMailInfo.From(company));
        }

        if (input.InReplyToId is Guid originalId
            && await db.MailMessages.AsNoTracking().FirstOrDefaultAsync(x => x.Id == originalId && x.AccountId == account.Id, ct).ConfigureAwait(false) is { } original
            && !string.IsNullOrWhiteSpace(original.MessageId))
        {
            var id = original.MessageId.Trim('<', '>', ' ');
            message.InReplyTo = id;
            foreach (var reference in (original.References ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                message.References.Add(reference.Trim('<', '>'));
            }

            message.References.Add(id);
        }

        var body = new BodyBuilder { HtmlBody = html, TextBody = MailTemplate.HtmlToText(html) };
        foreach (var attachment in input.Attachments)
        {
            body.Attachments.Add(attachment.FileName, attachment.Content, ContentType.Parse(string.IsNullOrWhiteSpace(attachment.ContentType) ? "application/octet-stream" : attachment.ContentType));
        }

        message.Body = body.ToMessageBody();
        return message;
    }

    /// <summary>Addresses separated by commas or semicolons; false when one cannot be read.</summary>
    private static bool Addresses(string? text, out List<MailboxAddress> addresses)
    {
        addresses = [];
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (!InternetAddressList.TryParse(text.Replace(';', ','), out var list))
        {
            return false;
        }

        addresses = list.Mailboxes.ToList();
        return addresses.Count > 0 && addresses.All(x => x.Address.Contains('@', StringComparison.Ordinal));
    }
}
