using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Services.Accounts;
using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Api.Controllers;

/// <summary>
/// The Mail page: the user's own accounts and their cached mail (list, read, flags, Trash /
/// Archive, attachments), sending, and the unread count for the sidebar. Another user's account
/// or message id answers 404.
/// </summary>
[ApiController]
[Authorize(Policy = "AppOrMobile")]
[RequirePermission("mail.use")]
[Route("api/mail")]
public sealed class MailController(
    MailReadService reader,
    MailSendService sender,
    IMailSyncTrigger sync,
    MailAccountService accounts,
    ProMapCargoDbContext db,
    ICurrentUserContext currentUser) : ControllerBase
{
    [HttpGet("unread")]
    public async Task<ActionResult<object>> Unread(CancellationToken ct)
        => Ok(new { count = currentUser.UserId is Guid userId ? await MailUnread.CountAsync(db, userId, ct) : 0 });

    [HttpGet("accounts")]
    public async Task<ActionResult<IReadOnlyList<MailAccountSummary>>> Accounts(CancellationToken ct) => Ok(await reader.AccountsAsync(ct));

    [HttpGet("contacts")]
    public async Task<ActionResult<IReadOnlyList<MailContact>>> Contacts(CancellationToken ct) => Ok(await reader.ContactsAsync(ct));

    [HttpGet("messages")]
    public async Task<ActionResult<MailListResult>> Messages([FromQuery] Guid? account, [FromQuery] string? folder, [FromQuery] string? q, [FromQuery] bool unread, [FromQuery] int page, CancellationToken ct)
        => Ok(await reader.ListAsync(new MailListQuery(account, folder, q, unread, page), ct));

    [HttpGet("messages/{id:guid}")]
    public async Task<ActionResult<MailMessageView>> Message(Guid id, CancellationToken ct)
        => await reader.GetAsync(id, ct) is { } view ? Ok(view) : NotFound();

    /// <summary>The sanitized body for the reader's sandboxed iframe, with its own strict CSP.</summary>
    [HttpGet("messages/{id:guid}/body")]
    public async Task<IActionResult> Body(Guid id, [FromQuery] bool images, CancellationToken ct)
    {
        var origin = $"{Request.Scheme}://{Request.Host}";
        if (await reader.BodyHtmlAsync(id, images, origin, ct) is not { } html)
        {
            return NotFound();
        }

        // Nothing runs, nothing is submitted; images only from this server (cid: attachments)
        // unless the reader asked to show the sender's images.
        Response.Headers.ContentSecurityPolicy =
            $"default-src 'none'; style-src 'unsafe-inline'; font-src data:; img-src data: {origin}{(images ? " https: http:" : "")}; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";
        Response.Headers.CacheControl = "private, no-store";
        return Content(html, "text/html; charset=utf-8");
    }

    [HttpPost("messages/{id:guid}/flags")]
    public async Task<IActionResult> Flags(Guid id, [FromBody] MailFlagsRequest request, CancellationToken ct)
    {
        try
        {
            return await reader.SetFlagsAsync(id, request.Seen, request.Flagged, ct) ? NoContent() : NotFound();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Problem(statusCode: 502, detail: "Mail server nije prihvatio promenu: " + ex.Message);
        }
    }

    [HttpPost("messages/{id:guid}/move")]
    public async Task<IActionResult> Move(Guid id, [FromBody] MailMoveRequest request, CancellationToken ct)
    {
        try
        {
            return await reader.MoveAsync(id, request.Target ?? "", ct) ? NoContent() : NotFound();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Problem(statusCode: 502, detail: "Mail server nije premestio mail: " + ex.Message);
        }
    }

    [HttpGet("messages/{id:guid}/attachments/{index:int}")]
    public async Task<IActionResult> Attachment(Guid id, int index, [FromQuery] bool download, CancellationToken ct)
    {
        var file = await reader.GetAttachmentAsync(id, index, ct);
        if (file is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "private, max-age=3600";
        Response.Headers.XContentTypeOptions = "nosniff";
        // Only pictures and PDF are shown in place; anything else is downloaded (no HTML from a sender on this origin).
        var inline = !download && (file.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) && !file.ContentType.Contains("svg", StringComparison.OrdinalIgnoreCase)
            || file.ContentType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase));
        return inline ? File(file.Content, file.ContentType) : File(file.Content, "application/octet-stream", file.FileName);
    }

    /// <summary>multipart: accountId, to, cc, bcc, subject, html, useTemplate, inReplyToId, attachments[].</summary>
    [HttpPost("send")]
    [RequestSizeLimit(MailSendService.MaxAttachmentBytes + 5 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MailSendService.MaxAttachmentBytes + 5 * 1024 * 1024)]
    public async Task<IActionResult> Send([FromForm] MailSendForm form, CancellationToken ct)
    {
        var files = new List<MailAttachmentInput>();
        long total = 0;
        foreach (var file in form.Attachments ?? [])
        {
            total += file.Length;
            if (total > MailSendService.MaxAttachmentBytes)
            {
                return Problem(statusCode: 400, detail: "Prilozi zajedno mogu imati najviše 25 MB.");
            }

            using var stream = new MemoryStream();
            await file.CopyToAsync(stream, ct);
            files.Add(new MailAttachmentInput(Path.GetFileName(file.FileName), file.ContentType, stream.ToArray()));
        }

        var result = await sender.SendAsync(new MailSendInput(
            form.AccountId, form.To ?? "", form.Cc, form.Bcc, form.Subject ?? "", form.Html ?? "",
            form.UseTemplate, form.InReplyToId, files), ct);
        return result.Success ? Ok(new { message = result.Message }) : Problem(statusCode: result.StatusCode, detail: result.Message);
    }

    [HttpPost("accounts/{id:guid}/sync")]
    public async Task<IActionResult> SyncNow(Guid id, CancellationToken ct)
    {
        if (await accounts.GetOwnedAsync(id, ct) is null)
        {
            return NotFound();
        }

        sync.RequestSync(id);
        return Accepted();
    }
}

public sealed record MailFlagsRequest(bool? Seen, bool? Flagged);

public sealed record MailMoveRequest(string? Target);

public sealed class MailSendForm
{
    public Guid AccountId { get; set; }
    public string? To { get; set; }
    public string? Cc { get; set; }
    public string? Bcc { get; set; }
    public string? Subject { get; set; }
    public string? Html { get; set; }
    public bool UseTemplate { get; set; }
    public Guid? InReplyToId { get; set; }
    public List<IFormFile>? Attachments { get; set; }
}
