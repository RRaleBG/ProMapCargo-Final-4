using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using ProMapCargo.Api.Infrastructure;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Api.Pages.Track;

/// <summary>/t/{token}: the customer's tracking page of one order (W5), without signing in.</summary>
[AllowAnonymous]
[EnableRateLimiting(RateLimits.PublicTracking)]
public sealed class IndexModel(OrderTrackingService tracking) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string Token { get; set; } = "";

    public TrackingView? View { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        Response.Headers.CacheControl = "no-store";
        View = await tracking.ViewAsync(Token, ct);
        if (View is null)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        return Page();
    }

    /// <summary>A photo or signature of the proof of delivery of this order.</summary>
    public async Task<IActionResult> OnGetFileAsync(Guid id, CancellationToken ct)
    {
        Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        return await tracking.ProofFileAsync(Token, id, ct) is { } found
            ? PhysicalFile(found.Path, found.File.ContentType)
            : NotFound();
    }
}
