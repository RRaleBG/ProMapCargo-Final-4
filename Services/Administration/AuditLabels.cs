using System.Globalization;
using System.Text.Json;
using ProMapCargo.Api.Services.Fleet;

namespace ProMapCargo.Api.Services.Administration;

/// <summary>
/// The audit log in Serbian: what happened, on what, and the stored details as "Polje: vrednost".
/// Used by /audit and the account admin history, so both read the same.
/// </summary>
public static class AuditLabels
{
    private static readonly Dictionary<string, string> Actions = new(StringComparer.Ordinal)
    {
        ["User.Create"] = "Nalog napravljen",
        ["User.Update"] = "Nalog izmenjen",
        ["User.UpdateOwnProfile"] = "Korisnik izmenio svoj profil",
        ["User.Approve"] = "Nalog odobren",
        ["User.SetRole"] = "Uloga promenjena",
        ["User.TogglePermission"] = "Lična dozvola promenjena",
        ["User.ToggleActive"] = "Nalog aktiviran / deaktiviran",
        ["User.ToggleLock"] = "Nalog zaključan / otključan",
        ["Role.TogglePermission"] = "Dozvola uloge promenjena",
        ["Presence.Connected"] = "Prijavljen na sistem",
        ["Presence.Disconnected"] = "Odjavljen sa sistema",
        ["Vehicle.Create"] = "Vozilo uneto",
        ["Vehicle.Update"] = "Podaci vozila izmenjeni",
        ["Vehicle.Assign"] = "Dodela vozača i prikolice",
        ["Driver.Create"] = "Vozač unet",
        ["Driver.Update"] = "Podaci vozača izmenjeni",
        ["Driver.TripStart"] = "Vozač pokrenuo turu",
        ["Driver.StopArrive"] = "Vozač stigao na stanicu",
        ["Driver.StopComplete"] = "Vozač završio stanicu",
        ["Order.Create"] = "Nalog za prevoz napravljen",
        ["Order.Delivered"] = "Nalog za prevoz isporučen",
        ["Customer.Create"] = "Klijent dodat",
        ["Geofence.Arrive"] = "Dolazak na stanicu (po poziciji)",
        ["Geofence.Leave"] = "Odlazak sa stanice (po poziciji)",
        ["Driver.VehicleCheck"] = "Provera vozila pre polaska",
        ["Invoice.Create"] = "Faktura izdata",
        ["Order.TrackingLink"] = "Link za praćenje poslat klijentu",
        ["Order.TrackingLinkRevoked"] = "Link za praćenje povučen",
        ["Invoice.Paid"] = "Faktura plaćena",
        ["Invoice.Unpaid"] = "Plaćanje fakture poništeno",
        ["Invoice.Cancel"] = "Faktura stornirana",
        ["Company.Update"] = "Podaci firme izmenjeni",
        ["Customer.Update"] = "Klijent izmenjen",
        ["Customer.Delete"] = "Klijent obrisan",
        ["Order.Update"] = "Nalog za prevoz izmenjen",
        ["Cost.Status"] = "Trošak odobren / odbijen",
        ["Mobile.Error"] = "Greška prijavljena sa telefona",
        ["Moderation.Approve"] = "Zahtev odobren",
        ["Moderation.Reject"] = "Zahtev odbijen",
        ["Alert.Acknowledged"] = "Upozorenje preuzeto",
        ["Alert.Snoozed"] = "Upozorenje odloženo",
        ["Alert.Resolved"] = "Upozorenje rešeno",
        ["Compliance.Document"] = "Dokument unet",
        ["Compliance.Document.Update"] = "Dokument izmenjen",
        ["Compliance.ServiceMinor"] = "Mali servis",
        ["Compliance.ServiceMajor"] = "Veliki servis",
        ["Compliance.Repair"] = "Popravka",
        ["Compliance.Fault"] = "Prijavljena greška",
        ["Compliance.Note"] = "Napomena",
        ["Compliance.Log.Update"] = "Izmenjen unos",
        ["Compliance.Resolve"] = "Označeno kao završeno",
        ["Compliance.Trailer"] = "Promena prikolice",
    };

    private static readonly Dictionary<string, string> Entities = new(StringComparer.Ordinal)
    {
        ["ApplicationUser"] = "Korisnik",
        ["ApplicationRole"] = "Uloga",
        ["Vehicle"] = "Vozilo",
        ["Driver"] = "Vozač",
        ["Trip"] = "Tura",
        ["TransportOrder"] = "Nalog",
        ["Customer"] = "Klijent",
        ["Invoice"] = "Faktura",
        ["Company"] = "Firma",
        ["TransportStop"] = "Stanica",
        ["TransportCost"] = "Trošak",
        ["MobileDevice"] = "Telefon",
        ["ModerationRequest"] = "Zahtev",
        ["OperationalAlert"] = "Upozorenje",
        ["ComplianceDocument"] = "Dokument",
    };

    private static readonly Dictionary<string, string> Fields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Number"] = "Broj",
        ["Status"] = "Status",
        ["DecisionNote"] = "Napomena odluke",
        ["DocumentType"] = "Vrsta",
        ["ExpiryDate"] = "Važi do",
        ["OrderNumber"] = "Nalog",
        ["CustomerName"] = "Klijent",
        ["Priority"] = "Prioritet",
        ["CargoWeightTons"] = "Teret (t)",
        ["Email"] = "E-pošta",
        ["DisplayName"] = "Ime",
        ["FullName"] = "Ime",
        ["PhoneNumber"] = "Telefon",
        ["Phone"] = "Telefon",
        ["Device"] = "Telefon",
        ["OsVersion"] = "Android",
        ["AppVersion"] = "Verzija aplikacije",
        ["Kind"] = "Vrsta",
        ["Screen"] = "Ekran",
        ["Message"] = "Poruka",
        ["Error"] = "Greška",
        ["Registration"] = "Registracija",
        ["RoleName"] = "Uloga",
        ["Role"] = "Uloga",
        ["Permission"] = "Dozvola",
        ["Assign"] = "Dodeljeno",
        ["IsActive"] = "Aktivan",
        ["Amount"] = "Iznos",
        ["Currency"] = "Valuta",
        ["Title"] = "Naslov",
        ["Note"] = "Napomena",
        ["EmployeeNumber"] = "Broj",
        ["TransportPrice"] = "Cena prevoza",
        ["DriverEarningPercent"] = "Procenat vozača",
        ["AdvanceAmount"] = "Akontacija",
        ["City"] = "Mesto",
        ["Stops"] = "Stanice",
        ["TripNumber"] = "Tura",
        ["Grant"] = "Dodeljeno",
        ["LinkedAccount"] = "Povezan nalog",
        ["Type"] = "Tip",
        ["Name"] = "Naziv",
    };

    private static readonly Dictionary<string, string> Values = new(StringComparer.OrdinalIgnoreCase)
    {
        ["approved"] = "odobreno",
        ["rejected"] = "odbijeno",
        ["pending"] = "čeka",
        ["report"] = "prijava korisnika",
        ["crash"] = "pad aplikacije",
    };

    public static string Action(string action) => Actions.TryGetValue(action, out var label) ? label : action;

    /// <summary>Stored action names whose Serbian label contains the typed text (the page shows labels, the log stores names).</summary>
    public static IReadOnlyList<string> ActionsMatching(string text) => Actions
        .Where(pair => pair.Value.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))
        .Select(pair => pair.Key)
        .ToList();

    /// <summary>Stored entity types whose Serbian label contains the typed text.</summary>
    public static IReadOnlyList<string> EntitiesMatching(string text) => Entities
        .Where(pair => pair.Value.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))
        .Select(pair => pair.Key)
        .ToList();

    public static string Entity(string entityType) => Entities.TryGetValue(entityType, out var label) ? label : entityType;

    // Too long or technical for a list row: the stack trace and the time are on /mobile-errors.
    private static readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase) { "Details", "StackTrace", "OccurredAt" };

    private const int MaxValueLength = 140;

    /// <summary>
    /// "Broj: MOD-1003 · Status: odobreno" from the stored JSON. Empty values, internal ids and stack traces
    /// are left out; enum numbers of vehicles and drivers become words. The raw text is returned when it is
    /// not a JSON object.
    /// </summary>
    public static string Details(string? json, string? entityType = null)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return string.Empty;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return json;
            }

            return string.Join(" · ", document.RootElement.EnumerateObject()
                .Where(p => !p.Name.EndsWith("Id", StringComparison.Ordinal) && !Hidden.Contains(p.Name))
                .Select(p => (Name: p.Name, Value: Short(Enumerated(entityType, p.Name, p.Value) ?? Value(p.Name, p.Value))))
                .Where(x => x.Value is not null)
                .Select(x => $"{(Fields.TryGetValue(x.Name, out var label) ? label : x.Name)}: {x.Value}"));
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static string? Short(string? text)
        => text is { Length: > MaxValueLength } ? text[..MaxValueLength].TrimEnd() + "…" : text;

    // Vehicle and driver changes store the enums as numbers ("Type: 1 · Status: 0").
    private static string? Enumerated(string? entityType, string name, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number))
        {
            return null;
        }

        return (entityType, name) switch
        {
            ("Vehicle", "Type") when Enum.IsDefined(typeof(Models.VehicleType), number) => VehicleLabels.Type((Models.VehicleType)number),
            ("Vehicle", "Status") when Enum.IsDefined(typeof(Models.VehicleStatus), number) => VehicleLabels.Status((Models.VehicleStatus)number).Label,
            ("Driver", "Status") => (Models.DriverStatus)number switch
            {
                Models.DriverStatus.Active => "Aktivan",
                Models.DriverStatus.OnLeave => "Na odmoru",
                Models.DriverStatus.Suspended => "Suspendovan",
                _ => "Neaktivan",
            },
            _ => null,
        };
    }

    private static string? Value(string name, JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.True => "da",
        JsonValueKind.False => "ne",
        JsonValueKind.Number => value.TryGetDecimal(out var number) ? number.ToString("0.##", CultureInfo.GetCultureInfo("sr-Latn-RS")) : value.ToString(),
        JsonValueKind.String => Text(name, value.GetString()),
        _ => null,
    };

    private static string? Text(string name, string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || Guid.TryParse(text, out _))
        {
            return null;
        }

        if (name.Equals("DocumentType", StringComparison.OrdinalIgnoreCase))
        {
            return VehicleLabels.Document(text);
        }

        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            return day.ToString("dd.MM.yyyy.", CultureInfo.InvariantCulture);
        }

        return Values.TryGetValue(text, out var label) ? label : text;
    }
}
