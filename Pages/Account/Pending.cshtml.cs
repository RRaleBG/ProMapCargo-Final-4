using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Account;

/// <summary>
/// The only page of an account that has no role yet: it says the account waits for an
/// administrator and offers sign-out. Once a role is given, it sends the user on.
/// </summary>
[Authorize(Policy = AppRoles.SignedInPolicy)]
public sealed class PendingModel(UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager) : PageModel
{
    public string DisplayName { get; private set; } = "";

    public string Email { get; private set; } = "";

    public DateTimeOffset RegisteredAt { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Redirect("/login");
        }

        // Approved meanwhile: take the new role into the cookie and go to the system.
        if ((await userManager.GetRolesAsync(user)).Count > 0)
        {
            await signInManager.RefreshSignInAsync(user);
            return Redirect("/dispatch");
        }

        DisplayName = string.IsNullOrWhiteSpace(user.DisplayName) ? user.Email ?? "" : user.DisplayName;
        Email = user.Email ?? "";
        RegisteredAt = user.CreatedAt;
        return Page();
    }
}
