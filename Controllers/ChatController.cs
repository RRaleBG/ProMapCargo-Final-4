using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

/// <summary>
/// Chat between a driver and dispatch.
/// - Driver (mobile app): GET/POST api/chat/me, POST api/chat/me/read.
/// - Dispatch (web): GET api/chat/threads, GET/POST api/chat/drivers/{driverId}, POST .../read.
/// </summary>
[ApiController]
[Authorize(Policy = "AppOrMobile")]
[Route("api/chat")]
public sealed class ChatController(IChatService chat) : ControllerBase
{
    // ---- Driver ----

    [HttpGet("me")]
    public async Task<ActionResult<object>> MyConversation(CancellationToken ct) => Ok(await chat.MyConversationAsync(ct));

    [HttpPost("me")]
    public async Task<ActionResult<ChatMessageDto>> SendToDispatch([FromBody] ChatSendRequest request, CancellationToken ct) =>
        Ok(await chat.SendToDispatchAsync(request.Text, ct));

    [HttpPost("me/read")]
    public async Task<IActionResult> ReadMine(CancellationToken ct)
    {
        await chat.ReadMineAsync(ct);
        return Ok();
    }

    // ---- Unread count (badge on "Poruke": web menu, phone tab) ----

    [HttpGet("unread")]
    public async Task<ActionResult<object>> Unread(CancellationToken ct) => Ok(await chat.UnreadAsync(ct));

    // ---- Dispatch ----

    [HttpGet("threads")]
    public async Task<ActionResult<object>> Threads(CancellationToken ct) => Ok(await chat.ThreadsAsync(ct));

    [HttpGet("drivers/{driverId:guid}")]
    public async Task<ActionResult<object>> Conversation(Guid driverId, CancellationToken ct) => Ok(await chat.ConversationAsync(driverId, ct));

    [HttpPost("drivers/{driverId:guid}")]
    public async Task<ActionResult<ChatMessageDto>> SendToDriver(Guid driverId, [FromBody] ChatSendRequest request, CancellationToken ct) =>
        Ok(await chat.SendToDriverAsync(driverId, request.Text, ct));

    [HttpPost("drivers/{driverId:guid}/read")]
    public async Task<IActionResult> ReadDriver(Guid driverId, CancellationToken ct)
    {
        await chat.ReadDriverAsync(driverId, ct);
        return Ok();
    }
}

public sealed record ChatSendRequest(string? Text);
