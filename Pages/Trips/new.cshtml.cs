using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Trips;

/// <summary>/trips/new: a trip is created with its transport order, so this opens "Novi nalog".</summary>
public sealed class NewModel : PageModel
{
    public Task<IActionResult> OnGetAsync() => Task.FromResult<IActionResult>(RedirectToPage("/Orders/New"));
}
