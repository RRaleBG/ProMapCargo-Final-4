using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace ProMapCargo.Api.Services.Mail;

/// <summary>
/// Mail passwords are stored only encrypted with ASP.NET Data Protection (keys live with the API,
/// not in the database), the same way as iTrack tokens (TelematicsTokenProtector).
/// </summary>
public sealed class MailPasswordProtector(IDataProtectionProvider provider)
{
    private const string Prefix = "dp1:";
    private readonly IDataProtector protector = provider.CreateProtector("ProMapCargo.Mail.Password.v1");

    public string Protect(string password) => Prefix + protector.Protect(password);

    /// <summary>The password; throws CryptographicException when another key ring encrypted it.</summary>
    public string Unprotect(string stored)
    {
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal))
        {
            throw new CryptographicException("Lozinka nije šifrovana.");
        }

        return protector.Unprotect(stored[Prefix.Length..]);
    }
}
