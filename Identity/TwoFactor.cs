using System.Security.Claims;
using System.Text;
using QRCoder;

namespace ProMapCargo.Api.Identity;

/// <summary>
/// Two-step sign-in with an authenticator app (Google / Microsoft Authenticator, 6-digit codes)
/// (S13). Administrators and Masters must have it where Accounts:RequireTwoFactorForAdmins is
/// on (production compose): until then every page sends them to /Account/TwoFactor.
/// </summary>
public static class TwoFactor
{
    public const string Claim = "two_factor";
    public const string SetupPath = "/Account/TwoFactor";
    private const string Issuer = "ProMap Cargo";

    public static bool IsRequiredFor(ClaimsPrincipal user, IConfiguration configuration)
        => configuration.GetValue("Accounts:RequireTwoFactorForAdmins", false)
           && (user.IsInRole(AppRoles.Administrator) || user.IsInRole(AppRoles.Master));

    public static bool IsOn(ClaimsPrincipal user) => user.HasClaim(Claim, "true");

    /// <summary>"ABCD EFGH ...": the key typed by hand when the QR code cannot be scanned.</summary>
    public static string FormatKey(string key)
    {
        var text = new StringBuilder();
        for (var i = 0; i < key.Length; i += 4)
        {
            if (text.Length > 0) text.Append(' ');
            text.Append(key.AsSpan(i, Math.Min(4, key.Length - i)));
        }

        return text.ToString().ToUpperInvariant();
    }

    /// <summary>The address the authenticator app reads from the QR code.</summary>
    public static string OtpAuthUri(string account, string key)
        => $"otpauth://totp/{Uri.EscapeDataString(Issuer)}:{Uri.EscapeDataString(account)}?secret={key}&issuer={Uri.EscapeDataString(Issuer)}&digits=6";

    /// <summary>The QR code as SVG markup, drawn by the server (no outside service sees the key).</summary>
    public static string QrSvg(string uri)
    {
        using var data = QRCodeGenerator.GenerateQrCode(uri, QRCodeGenerator.ECCLevel.Q);
        using var svg = new SvgQRCode(data);
        return svg.GetGraphic(5);
    }

    /// <summary>A code as typed: spaces and dashes removed.</summary>
    public static string Clean(string? code) => (code ?? string.Empty).Replace(" ", string.Empty).Replace("-", string.Empty).Trim();
}
