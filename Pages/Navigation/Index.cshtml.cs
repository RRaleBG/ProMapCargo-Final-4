using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Navigation;

/// <summary>
/// Turn-by-turn navigation is the phone's screen: the app opens /navigation?embedded=1&amp;mobile=1
/// in its WebView (and keeps a copy for dead zones). In a browser the fleet is followed on
/// Dispečing, so the page sends the web there.
/// </summary>
public sealed class IndexModel : PageModel
{
    public Task<IActionResult> OnGetAsync()
        => Task.FromResult<IActionResult>(Request.Query["mobile"] == "1" || Request.Query["embedded"] == "1"
            ? Page()
            : RedirectToPage("/Dispatch/Index"));
}