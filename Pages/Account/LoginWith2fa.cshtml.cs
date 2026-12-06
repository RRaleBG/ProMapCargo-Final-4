using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using ProMapCargo.Api.Identity;
using ProMapCargo.Api.Infrastructure;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Pages.Account;

/// <summary>
/// The second step after the password (accounts with two-step sign-in): the 6-digit code of the
/// authenticator app, or one of the recovery codes. "Zapamti ovaj računar" skips the code on
/// this browser for 14 days (Identity's two-factor remember cookie).
/// </summary>
[AllowAnonymous]
[EnableRateLimiting(RateLimits.SignIn)]
public sealed class LoginWith2faModel(SignInManager<ApplicationUser> signInManager, UserManager<ApplicationUser> userManager) : PageModel
{
    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public bool RememberMachine { get; set; }

    [BindProperty]
    public bool UseRecoveryCode { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool RememberMe { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public async Task<IActionResult> OnGetAsync()
        => await signInManager.GetTwoFactorAuthenticationUserAsync() is null ? Redirect("/login") : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (await signInManager.GetTwoFactorAuthenticationUserAsync() is not { } user)
        {
            // The password step expired (a few minutes): start again.
            return Redirect("/login");
        }

        var code = TwoFactor.Clean(Code);
        var result = UseRecoveryCode
            ? await signInManager.TwoFactorRecoveryCodeSignInAsync(code)
            : await signInManager.TwoFactorAuthenticatorSignInAsync(code, RememberMe, RememberMachine);

        if (result.Succeeded)
        {
            if ((await userManager.GetRolesAsync(user)).Count == 0)
            {
                return Redirect(AppRoles.PendingPath);
            }

            TempData["Toast.Success"] = "Uspešna prijava.";
            return Url.IsLocalUrl(ReturnUrl) ? LocalRedirect(ReturnUrl!) : Redirect("/dispatch");
        }

        if (result.IsLockedOut)
        {
            return RedirectToPage("/Account/Lockout");
        }

        ModelState.AddModelError(nameof(Code), UseRecoveryCode ? "Rezervni kod nije ispravan ili je već iskorišćen." : "Kod nije ispravan. Unesite kod koji aplikacija trenutno prikazuje.");
        return Page();
    }
}
