using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace ProMapCargo.Api.Services.Sent;

/// <summary>
/// The PUESC password and the carrier keys (KD-…: whoever has one can change the notification)
/// are stored only encrypted with ASP.NET Data Protection, like iTrack tokens and mail passwords.
/// </summary>
public sealed class SentSecretProtector(IDataProtectionProvider provider)
{
    private const string Prefix = "dp1:";
    private readonly IDataProtector protector = provider.CreateProtector("ProMapCargo.Sent.Secret.v1");

    public string Protect(string value) => Prefix + protector.Protect(value);

    /// <summary>The value, or null when it was encrypted by an API with other keys.</summary>
    public string? Reveal(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return null;
        }

        if (!stored.StartsWith(Prefix, StringComparison.Ordinal))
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
}
