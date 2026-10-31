using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

/// <summary>
/// User administration for the Administrator on the phone: accounts, activate / lock, roles.
/// Same rules as the web page Administracija (AccountAdminService).
/// </summary>
[ApiController]
[Authorize(Policy = "AppOrMobile", Roles = "Administrator")]
[Route("api/admin/users")]
public sealed class AccountAdminController(IAccountAdminService accounts) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<object>> Users([FromQuery] string? search, CancellationToken ct)
    {
        var dashboard = await accounts.GetDashboardAsync(new AccountAdminQuery(search, "all", "all", 1, 100), ct);
        return Ok(new
        {
            Roles = dashboard.AvailableRoles.Select(x => x.Name),
            Users = dashboard.Users.Select(x => new
            {
                x.Id,
                x.DisplayName,
                x.Email,
                x.PhoneNumber,
                x.Roles,
                x.IsActive,
                x.IsLocked,
                x.IsOnline,
                x.LastSeenAt,
                x.DriverName,
            }),
        });
    }

    [HttpPost("{userId:guid}/active")]
    public async Task<IActionResult> ToggleActive(Guid userId, CancellationToken ct)
        => Result(await accounts.ToggleActiveAsync(userId, ct));

    [HttpPost("{userId:guid}/lock")]
    public async Task<IActionResult> ToggleLock(Guid userId, CancellationToken ct)
        => Result(await accounts.ToggleLockAsync(userId, ct));

    [HttpPost("{userId:guid}/roles")]
    public async Task<IActionResult> SetRole(Guid userId, [FromBody] RoleChangeRequest request, CancellationToken ct)
        => string.IsNullOrWhiteSpace(request.Role)
            ? BadRequest(new { code = "ValidationError", message = "Rola nije izabrana." })
            : Result(await accounts.SetRoleAsync(userId, request.Role.Trim(), request.Assign, ct));

    private IActionResult Result(AccountAdminOperationResult result)
        => result.Success ? Ok(new { message = result.Message }) : BadRequest(new { code = "Rejected", message = result.Message });
}

public sealed record RoleChangeRequest(string? Role, bool Assign);
