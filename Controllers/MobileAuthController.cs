using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;
using Microsoft.AspNetCore.RateLimiting;
using ProMapCargo.Api.Infrastructure;

namespace ProMapCargo.Api.Controllers;

[ApiController]
[EnableRateLimiting(RateLimits.SignIn)]
[Route("api/mobile-auth")]
public sealed class MobileAuthController( UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager, MobileTokenService tokenService) : ControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<MobileLoginResponse>> Login([FromBody] MobileLoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            return BadRequest(new { message = "Email and password are required." });
        }

        var normalizedEmail = request.Email.Trim();
        var user = await userManager.FindByEmailAsync(normalizedEmail).ConfigureAwait(false)
                   ?? await userManager.FindByNameAsync(normalizedEmail).ConfigureAwait(false);

        if (user is null || !user.IsActive)
        {
            return Unauthorized(new { message = "Invalid credentials." });
        }

        var signInResult = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true).ConfigureAwait(false);
        if (signInResult.IsLockedOut)
        {
            // Too many wrong passwords (Identity lockout): the same rule as the web sign-in.
            return Unauthorized(new { message = "Nalog je privremeno zaključan zbog više pogrešnih lozinki. Pokušajte ponovo za nekoliko minuta." });
        }

        if (!signInResult.Succeeded)
        {
            return Unauthorized(new { message = "Pogrešna e-pošta ili lozinka." });
        }

        // Two-step sign-in is on: the phone needs the code too, or it would be a way around it.
        if (user.TwoFactorEnabled)
        {
            var code = ProMapCargo.Api.Identity.TwoFactor.Clean(request.Code);
            if (code.Length == 0)
            {
                return Unauthorized(new { code = "TwoFactorRequired", message = "Unesite kod iz aplikacije za autentifikaciju." });
            }

            var valid = await userManager.VerifyTwoFactorTokenAsync(user, userManager.Options.Tokens.AuthenticatorTokenProvider, code).ConfigureAwait(false)
                        || (await userManager.RedeemTwoFactorRecoveryCodeAsync(user, code).ConfigureAwait(false)).Succeeded;
            if (!valid)
            {
                await userManager.AccessFailedAsync(user).ConfigureAwait(false);
                return Unauthorized(new { code = "TwoFactorInvalid", message = "Kod nije ispravan." });
            }
        }

        // Registered, but no role yet: the phone gets nothing of the system either.
        if ((await userManager.GetRolesAsync(user).ConfigureAwait(false)).Count == 0)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new
            {
                code = "PendingApproval",
                message = "Nalog čeka odobrenje administratora. Prijava će biti moguća kad vam se dodeli uloga.",
            });
        }

        return Ok(await tokenService.CreateAsync(user, ct).ConfigureAwait(false));
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    public async Task<ActionResult<MobileLoginResponse>> Refresh([FromBody] MobileRefreshTokenRequest request, CancellationToken ct)
    {
        var response = await tokenService.RefreshAsync(request.RefreshToken, ct).ConfigureAwait(false);
        if (response is null)
        {
            return Unauthorized(new { message = "Refresh token is invalid or expired." });
        }

        return Ok(response);
    }
}
