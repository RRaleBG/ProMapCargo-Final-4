using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ProMapCargo.Api.Controllers;

/// <summary>
/// Private messages between any two accounts of the company (phone "Poruke").
/// GET contacts, GET/POST {userId}, POST {userId}/read, GET unread.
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

    [HttpPost("{userId:guid}/read")]
    public async Task<IActionResult> Read(Guid userId, CancellationToken ct)
    {
        await messages.ReadAsync(userId, ct);
        return Ok();
    }
}
