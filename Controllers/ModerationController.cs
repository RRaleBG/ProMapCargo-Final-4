using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

/// <summary>
/// /moderation: change requests waiting for a recorded decision. Approving or rejecting
/// only records the decision (who, when, why); nothing is applied to routes or roads.
/// </summary>
[ApiController]
[Authorize(Policy = "AppOrMobile")]
[RequirePermission("compliance.manage", "dispatch.manage", "alerts.manage")]
[Route("api/moderation")]
public sealed class ModerationController(IModerationService moderation, ModerationQueries queries) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<object>> List(CancellationToken ct)
    {
        var data = await queries.ListAsync(ct);
        return data is null ? Unauthorized() : Ok(data);
    }

    [HttpPost("{id:guid}/decision")]
    [Authorize(Roles = "Administrator,Moderator,Dispatcher")]
    public async Task<IActionResult> Decide(Guid id, [FromBody] ModerationDecision request, CancellationToken ct) =>
        Ok(await moderation.DecideAsync(id, request.Status, request.Note, User.FindFirst("display_name")?.Value ?? User.Identity?.Name, ct));
}

public sealed record ModerationDecision(string Status, string? Note);
