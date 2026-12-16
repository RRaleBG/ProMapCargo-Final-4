using System.Text;
using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Api.Services.Mail;

/// <summary>
/// The ProMap mailbox of a user: ime.prezime.promapcargo@rajcicrados.rs, Serbian letters
/// transliterated (Đorđe Đukić → djordje.djukic), a number added when the address is taken.
/// </summary>
public static class MailboxAddressBuilder
{
    public static string Build(string displayName, Func<string, bool> taken, MailOptions options)
    {
        var words = TextNormalizer.Key(displayName)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(c => c is >= 'a' and <= 'z' or >= '0' and <= '9').ToArray()))
            .Where(w => w.Length > 0)
            .ToList();

        var name = words.Count switch
        {
            0 => "korisnik",
            1 => words[0],
            _ => words[0] + "." + words[^1],
        };

        for (var n = 1; ; n++)
        {
            var local = (n == 1 ? name : name + n.ToString(System.Globalization.CultureInfo.InvariantCulture)) + options.BoxSuffix;
            var address = local + "@" + options.BoxDomain;
            if (!taken(address))
            {
                return address;
            }
        }
    }
}
