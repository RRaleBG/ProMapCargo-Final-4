using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

[ApiController]
[Authorize(Roles = "Administrator")]
[Route("api/admin/restrictions")]
public sealed class RestrictionAdminController(IRestrictionAdminService restrictions) : ControllerBase
{
    [HttpGet("count")]
    public async Task<IActionResult> Count(CancellationToken ct) => Ok(new { count = await restrictions.CountAsync(ct) });

    [HttpPost]
    public async Task<IActionResult> Add([FromBody] RoadRestriction restriction, CancellationToken ct)
    {
        var saved = await restrictions.AddAsync(restriction, ct);
        return Created($"/api/admin/restrictions/{saved.Id}", saved);
    }
}
