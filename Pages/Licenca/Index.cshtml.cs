using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Licenca;

/// <summary>/licenca: the product license (MIT) and the map data credit, public.</summary>
[AllowAnonymous]
public sealed class IndexModel : PageModel
{
    public void OnGet() => Response.Headers.CacheControl = "public, max-age=86400";
}
