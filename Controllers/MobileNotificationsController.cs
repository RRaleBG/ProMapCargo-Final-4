using Microsoft.AspNetCore.Mvc;

namespace ProMapCargo.Api.Controllers;

/// <summary>
/// What is new for the signed-in user since the phone last asked: the app asks in the
/// background (also while it is closed) and shows each item as a phone notification.
/// </summary>
[ApiController]
[Route("api/mobile/notifications")]
public sealed class MobileNotificationsController(INotificationFeed feed) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<UserNotificationFeed>> Since([FromQuery] DateTimeOffset? after, CancellationToken ct)
        => Ok(await feed.SinceAsync(after, ct));
}
