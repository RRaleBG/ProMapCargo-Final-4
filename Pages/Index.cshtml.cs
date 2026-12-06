using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages;

/// <summary>/: the public landing page (no data; signed-in users find their pages in the menu).</summary>
[AllowAnonymous]
public sealed class IndexModel : PageModel
{
    public Task OnGetAsync() => Task.CompletedTask;
}
