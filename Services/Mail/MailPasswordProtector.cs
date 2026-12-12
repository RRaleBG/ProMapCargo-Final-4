using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using ProMapCargo.Api.Models.Mail;

namespace ProMapCargo.Api.Services.Mail;

/// <summary>
/// Mail passwords are stored only encrypted with ASP.NET Data Protection (keys live with the API,
/// not in the database), the same way as iTrack tokens (TelematicsTokenProtector).
/// </summary>
public sealed class MailPasswordProtector(IDataProtectionProvider provider, IOptions<MailOptions>? options = null)
{
    private const string Prefix = "dp1:";
    // Same alphabet as the random mailbox passwords mailcow already accepts.
    internal const string BoxPasswordChars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789-_.";
    private readonly IDataProtector protector = provider.CreateProtector("ProMapCargo.Mail.Password.v1");
    private readonly string? boxSecret = string.IsNullOrWhiteSpace(options?.Value.BoxSecret) ? null : options!.Value.BoxSecret;

    public bool HasBoxSecret => boxSecret is not null;

    /// <summary>
    /// The password of a ProMap mailbox derived from Mail:BoxSecret (HMAC of the address), the same
    /// in every environment with that secret; null when no secret is configured.
    /// </summary>
    public string? BoxPassword(string address)
    {
        if (boxSecret is null)
        {
            return null;
        }

        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(boxSecret), Encoding.UTF8.GetBytes(address.Trim().ToLowerInvariant()));
        var chars = new char[24];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = BoxPasswordChars[hash[i] % BoxPasswordChars.Length];
        }

        return new string(chars);
    }

    /// <summary>The password to sign in with: derived for ProMap mailboxes when a secret is set, else the stored one.</summary>
    public string PasswordFor(MailAccount account)
        => account.IsProMapBox && BoxPassword(account.Address) is { } derived ? derived : Unprotect(account.ProtectedPassword);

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
