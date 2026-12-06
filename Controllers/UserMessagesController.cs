using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ProMapCargo.Api.Controllers;

/// <summary>
/// Private messages between any two accounts of the company (phone "Poruke").
/// GET contacts, GET/POST {userId}, POST {userId}/file (photo, video, PDF), GET attachments/{messageId},
/// POST {userId}/read, GET unread.
/// </summary>
[ApiController]
[Authorize(Policy = "AppOrMobile")]
[Route("api/messages")]
public sealed class UserMessagesController(IUserMessageService messages) : ControllerBase
{
    [HttpGet("contacts")]
    public async Task<ActionResult<IReadOnlyList<MessageContact>>> Contacts(CancellationToken ct) => Ok(await messages.ContactsAsync(ct));

    [HttpGet("unread")]
    public async Task<ActionResult<object>> Unread(CancellationToken ct) => Ok(new { count = await messages.UnreadAsync(ct) });

    [HttpGet("{userId:guid}")]
    public async Task<ActionResult<IReadOnlyList<DirectMessageDto>>> Conversation(Guid userId, CancellationToken ct) => Ok(await messages.ConversationAsync(userId, ct));

    [HttpPost("{userId:guid}")]
    public async Task<ActionResult<DirectMessageDto>> Send(Guid userId, [FromBody] ChatSendRequest request, CancellationToken ct) =>
        Ok(await messages.SendAsync(userId, request.Text, ct));

    /// <summary>A photo or PDF (up to 10 MB) or a video (up to 50 MB) with an optional text: multipart "file" and "text".</summary>
    [HttpPost("{userId:guid}/file")]
    [RequestSizeLimit(FileStorageService.MaxVideoBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = FileStorageService.MaxVideoBytes + 1024 * 1024)]
    public async Task<ActionResult<DirectMessageDto>> SendFile(Guid userId, IFormFile? file, [FromForm] string? text, CancellationToken ct) =>
        Ok(await messages.SendFileAsync(userId, file, text, ct));

    /// <summary>
    /// The file of a message, for its two people only: shown in place (pictures, PDF in the
    /// browser's viewer, video with seeking: range requests), or saved with its name (?download=1).
    /// </summary>
    [HttpGet("attachments/{messageId:guid}")]
    public async Task<IActionResult> Attachment(Guid messageId, [FromQuery] bool download, CancellationToken ct)
    {
        var (path, contentType, fileName) = await messages.AttachmentAsync(messageId, ct);
        Response.Headers.CacheControl = "private, max-age=86400";
        return download
            ? PhysicalFile(path, contentType, fileName, enableRangeProcessing: true)
            : PhysicalFile(path, contentType, enableRangeProcessing: true);
    }

    [HttpPost("{userId:guid}/read")]
    public async Task<IActionResult> Read(Guid userId, CancellationToken ct)
    {
        await messages.ReadAsync(userId, ct);
        return Ok();
    }
}
