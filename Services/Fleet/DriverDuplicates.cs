using ProMapCargo.Api.Models;
using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Api.Services.Fleet;

/// <summary>
/// Is this driver already in the company? On 2026-12-05 one driver got two profiles: the first
/// was made without an account, and because an account could not be linked to an existing
/// profile, a second one was made with it ("Nemanja Tomic", DRV-002 and DRV-0002). The same
/// person is: the same driving licence number, the same phone (last 9 digits), the same e-mail,
/// or the same name when the existing profile has no account yet (it waits for one).
/// </summary>
public static class DriverDuplicates
{
    public static Driver? Find(IEnumerable<Driver> existing, string? fullName, string? phone, string? licenseNumber, string? email, Guid? exceptId = null)
    {
        var license = Alnum(licenseNumber);
        var digits = PhoneKey(phone);
        var mail = email?.Trim().ToLowerInvariant();
        var name = string.IsNullOrWhiteSpace(fullName) ? null : TextNormalizer.Key(fullName);

        foreach (var driver in existing.Where(x => x.Id != exceptId))
        {
            if (license.Length > 0 && Alnum(driver.LicenseNumber) == license) return driver;
            if (digits.Length > 0 && PhoneKey(driver.Phone) == digits) return driver;
            if (!string.IsNullOrEmpty(mail) && string.Equals(driver.Email?.Trim(), mail, StringComparison.OrdinalIgnoreCase)) return driver;
            if (name is not null && driver.UserId is null && TextNormalizer.Key(driver.FullName) == name) return driver;
        }

        return null;
    }

    private static string Alnum(string? value)
        => new string((value ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    // "+381 60 600 6337", "060/600-6337" and "381606006337" are one number: its last 9 digits.
    private static string PhoneKey(string? phone)
    {
        var digits = new string((phone ?? string.Empty).Where(char.IsDigit).ToArray());
        return digits.Length >= 8 ? digits[^Math.Min(9, digits.Length)..] : string.Empty;
    }
}
