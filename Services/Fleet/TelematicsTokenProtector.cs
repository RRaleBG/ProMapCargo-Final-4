using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace ProMapCargo.Api.Services.Fleet;

/// <summary>
/// iTrack share tokens give anyone the fleet's live positions, so the database keeps them only
/// encrypted (S15) with ASP.NET Data Protection; the keys live with the API (Docker volume
/// dataprotection_keys), not in the database, so a database dump alone does not reveal them.
/// A SHA-256 hash finds the same link again (duplicates), the last 6 characters are shown.
/// Tokens saved before 2026-12-06 are plain text and are encrypted on their next sync.
/// </summary>
public sealed class TelematicsTokenProtector(IDataProtectionProvider provider)
{
    private const string Prefix = "dp1:";
    private readonly IDataProtector protector = provider.CreateProtector("ProMapCargo.Telematics.Token.v1");

    public string Protect(string token) => Prefix + protector.Protect(token);

    public static bool IsProtected(string stored) => stored.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>
    /// The token, or null when it was encrypted by an API with other keys (a development run
    /// next to Docker uses its own key ring): that API leaves the link to the one that can read it.
    /// </summary>
    public string? Reveal(string stored)
    {
        if (!IsProtected(stored))
        {
            return stored;
        }

        try
        {
            return protector.Unprotect(stored[Prefix.Length..]);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public static string Hash(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    public static string Tail(string token) => token.Length > 6 ? token[^6..] : token;
}
