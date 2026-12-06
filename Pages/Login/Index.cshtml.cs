using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Models;
using Microsoft.AspNetCore.RateLimiting;
using ProMapCargo.Api.Infrastructure;

namespace ProMapCargo.Api.Pages.Login;

[AllowAnonymous]
[EnableRateLimiting(RateLimits.SignIn)]
public sealed class IndexModel(
    SignInManager<ApplicationUser> signInManager,
    UserManager<ApplicationUser> userManager,
    ILogger<IndexModel> logger) : PageModel
{
    [BindProperty]
    public LoginInput Input { get; set; } = new();

    public Task OnGetAsync(string? returnUrl = null)
    {
        Input.ReturnUrl = returnUrl;
        return Task.CompletedTask;
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        Input.ReturnUrl ??= returnUrl;

        if (!ModelState.IsValid)
        {
            return Page();
        }

        var user = await userManager.FindByEmailAsync(Input.Email.Trim()).ConfigureAwait(false);
        if (user is null || !user.IsActive)
        {
            ModelState.AddModelError(string.Empty, "Email ili lozinka nisu ispravni.");
            return Page();
        }

        Microsoft.AspNetCore.Identity.SignInResult result;

        try
        {
            result = await signInManager.PasswordSignInAsync(
                user.UserName ?? user.Email ?? Input.Email,
                Input.Password,
                Input.RememberMe,
                lockoutOnFailure: true).ConfigureAwait(false);
        }
        catch (FormatException ex)
        {
            logger.LogWarning(ex,
                "Login failed due to legacy/invalid password hash format for user {UserEmail}.",
                user.Email);
            ModelState.AddModelError(string.Empty, "Email ili lozinka nisu ispravni.");
            return Page();
        }

        if (result.Succeeded)
        {
            // No role yet: the account waits for an administrator and sees only that.
            if ((await userManager.GetRolesAsync(user).ConfigureAwait(false)).Count == 0)
            {
                return Redirect(AppRoles.PendingPath);
            }

            TempData["Toast.Success"] = "Uspešna prijava.";

            return Url.IsLocalUrl(Input.ReturnUrl)
                ? LocalRedirect(Input.ReturnUrl!)
                : Redirect("/dispatch");
        }

        if (result.IsLockedOut)
        {
            return RedirectToPage("/Account/Lockout");
        }

        if (result.RequiresTwoFactor)
        {
            // Password is right: the second step, the code of the authenticator app.
            return RedirectToPage("/Account/LoginWith2fa", new { rememberMe = Input.RememberMe, returnUrl = Input.ReturnUrl });
        }
        else
        {
            ModelState.AddModelError(string.Empty, "Email ili lozinka nisu ispravni.");
        }

        return Page();
    }

    public sealed class LoginInput
    {
        [Required(ErrorMessage = "Email adresa je obavezna.")]
        [EmailAddress(ErrorMessage = "Unesite ispravnu email adresu.")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Lozinka je obavezna.")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        public bool RememberMe { get; set; }
        public string? ReturnUrl { get; set; }
    }
}
