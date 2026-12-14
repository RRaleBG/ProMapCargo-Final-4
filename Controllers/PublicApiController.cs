using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ProMapCargo.Api.Infrastructure;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Integrations;

namespace ProMapCargo.Api.Controllers;

/// <summary>
/// Public API for customers' TMS/ERP, version 1. Authenticated by the X-Api-Key header (a key made
/// on /settings/integrations), not by a user: read only, no prices, no driver data.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/public/v1")]
[EnableRateLimiting(RateLimits.PublicApi)]
public sealed class PublicApiController(PublicApiService api) : ControllerBase
{
    public const string KeyHeader = "X-Api-Key";

    /// <summary>Orders whose status, stops or proof of delivery changed since the time (default: 30 days), newest first.</summary>
    [HttpGet("orders")]
    public async Task<ActionResult<IReadOnlyList<PublicOrderSummary>>> Orders([FromQuery] DateTimeOffset? updatedSince, CancellationToken ct)
        => await KeyAsync(ct) is { } key ? Ok(await api.OrdersAsync(key, updatedSince, ct)) : Denied();

    [HttpGet("orders/{orderNumber}")]
    public async Task<ActionResult<PublicOrder>> Order(string orderNumber, CancellationToken ct)
    {
        if (await KeyAsync(ct) is not { } key)
        {
            return Denied();
        }

        return await api.OrderAsync(key, orderNumber, ct) is { } order
            ? Ok(order)
            : NotFound(new { code = "NotFound", message = "Nalog nije pronađen." });
    }

    /// <summary>A photo or signature from the proof of delivery.</summary>
    [HttpGet("orders/{orderNumber}/proofs/{fileId:guid}")]
    public async Task<IActionResult> Proof(string orderNumber, Guid fileId, CancellationToken ct)
    {
        if (await KeyAsync(ct) is not { } key)
        {
            return Denied();
        }

        return await api.ProofFileAsync(key, orderNumber, fileId, ct) is { } proof
            ? PhysicalFile(proof.Path, proof.File.ContentType, proof.File.FileName)
            : NotFound(new { code = "NotFound", message = "Fajl nije pronađen." });
    }

    private Task<ApiKey?> KeyAsync(CancellationToken ct) => api.AuthenticateAsync(Request.Headers[KeyHeader].ToString(), ct);

    private ObjectResult Denied()
        => StatusCode(StatusCodes.Status401Unauthorized, new { code = "InvalidApiKey", message = "Nedostaje ili je neispravan X-Api-Key." });
}
