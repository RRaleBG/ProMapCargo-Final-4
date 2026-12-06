using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Identity;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Pages.Account;

/// <summary>
/// /Account/TwoFactor: turn on two-step sign-in (scan the QR code with an authenticator app,
/// confirm with its first code, keep the 10 recovery codes), make new recovery codes, or turn
/// it off (with a current code; not where it is required for administrators).
/// </summary>
public sealed class TwoFactorModel(UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager, IConfiguration configuration) : PageModel
{
    public bool IsEnabled { get; private set; }

    public bool IsRequired { get; private set; }

    public int RecoveryCodesLeft { get; private set; }

    public string Key { get; private set; } = string.Empty;

    public string QrSvg { get; private set; } = string.Empty;

    /// <summary>Shown once, right after they are made.</summary>
    public IReadOnlyList<string> RecoveryCodes { get; private set; } = [];

    [BindProperty]
    public string? Code { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (await userManager.GetUserAsync(User) is not { } user) return Challenge();
        await LoadAsync(user);
        return Page();
    }

    /// <summary>The first code from the app: proves the key was scanned, then two-step sign-in is on.</summary>
    public async Task<IActionResult> OnPostEnableAsync()
    {
        if (await userManager.GetUserAsync(User) is not { } user) return Challenge();
        var valid = await userManager.VerifyTwoFactorTokenAsync(user, userManager.Options.Tokens.AuthenticatorTokenProvider, TwoFactor.Clean(Code));
        if (!valid)
        {
            ModelState.AddModelError(nameof(Code), "Kod nije ispravan. Unesite šestocifreni kod koji aplikacija trenutno prikazuje.");
            await LoadAsync(user);
            return Page();
        }

        await userManager.SetTwoFactorEnabledAsync(user, true);
        RecoveryCodes = (await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 10))?.ToList() ?? [];
        await signInManager.RefreshSignInAsync(user);
        await LoadAsync(user);
        TempData["Toast.Success"] = "Prijava u dva koraka je uključena.";
        return Page();
    }

    public async Task<IActionResult> OnPostRecoveryCodesAsync()
    {
        if (await userManager.GetUserAsync(User) is not { } user) return Challenge();
        if (!user.TwoFactorEnabled) return RedirectToPage();
        RecoveryCodes = (await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 10))?.ToList() ?? [];
        await LoadAsync(user);
        return Page();
    }

    public async Task<IActionResult> OnPostDisableAsync()
    {
        if (await userManager.GetUserAsync(User) is not { } user) return Challenge();
        if (TwoFactor.IsRequiredFor(User, configuration))
        {
            TempData["Toast.Error"] = "Za administratore je prijava u dva koraka obavezna.";
            return RedirectToPage();
        }

        if (!await userManager.VerifyTwoFactorTokenAsync(user, userManager.Options.Tokens.AuthenticatorTokenProvider, TwoFactor.Clean(Code)))
        {
            ModelState.AddModelError(nameof(Code), "Kod nije ispravan.");
            await LoadAsync(user);
            return Page();
        }

        await userManager.SetTwoFactorEnabledAsync(user, false);
        // A new key: the old entry in the app is useless from now on.
        await userManager.ResetAuthenticatorKeyAsync(user);
        await signInManager.RefreshSignInAsync(user);
        TempData["Toast.Success"] = "Prijava u dva koraka je isključena.";
        return RedirectToPage();
    }

    private async Task LoadAsync(ApplicationUser user)
    {
        IsEnabled = user.TwoFactorEnabled;
        IsRequired = TwoFactor.IsRequiredFor(User, configuration);
        RecoveryCodesLeft = IsEnabled ? await userManager.CountRecoveryCodesAsync(user) : 0;
        if (IsEnabled)
        {
            return;
        }

        var key = await userManager.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
        {
            await userManager.ResetAuthenticatorKeyAsync(user);
            key = await userManager.GetAuthenticatorKeyAsync(user);
        }

        Key = TwoFactor.FormatKey(key!);
        QrSvg = TwoFactor.QrSvg(TwoFactor.OtpAuthUri(user.Email ?? user.UserName ?? "nalog", key!));
    }
}
