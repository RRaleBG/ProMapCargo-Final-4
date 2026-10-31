using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using ProMapCargo.Api.Infrastructure;

namespace ProMapCargo.Api.Controllers;

[AllowAnonymous]
[ApiController]
[Route("api/geocode")]
[EnableRateLimiting(RateLimits.Search)]
public sealed class GeocodingController(
    IGeocodingService service
) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Search([FromQuery] string q, [FromQuery] int limit = 5, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2)
        {
            return BadRequest(
                new
                {
                    code = "InvalidQuery",
                    message = "Parametar q mora imati najmanje 2 karaktera."
                }
            );
        }

        var result = await service.SearchAsync(q.Trim(), Math.Clamp(limit, 1, 10), ct);

        return Ok(result);
    }
}