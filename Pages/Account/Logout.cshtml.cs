using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Pages.Account;

[Authorize(Policy = AppRoles.SignedInPolicy)]
public sealed class LogoutModel(SignInManager<ApplicationUser> signInManager) : PageModel
{
    // Nothing to load: the page is static (every handler is async, as on every other page).
    public Task OnGetAsync() => Task.CompletedTask;

    public async Task<IActionResult> OnPostAsync()
    {
        await signInManager.SignOutAsync().ConfigureAwait(false);
        TempData["Toast.Success"] = "Uspešno ste odjavljeni.";
        return RedirectToPage("/Index");
    }
}
