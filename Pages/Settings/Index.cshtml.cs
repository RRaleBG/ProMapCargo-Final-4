using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Settings;

/// <summary>/settings: platform overview and links; shows the administration only to administrators.</summary>
public sealed class IndexModel : PageModel
{
    public bool IsAdministrator { get; private set; }

    public Task OnGetAsync()
    {
        IsAdministrator = User.IsInRole("Administrator") || User.IsInRole("Master");
        return Task.CompletedTask;
    }
}
