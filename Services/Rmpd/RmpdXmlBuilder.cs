using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Sent;

namespace ProMapCargo.Api.Services.Rmpd;

/// <summary>The permit named in the notification (PermissionHeader).</summary>
public sealed record RmpdPermit(string Country, DateOnly ValidFrom, DateOnly? ValidTo, string Number);

/// <summary>Everything one RMPD notification (RMPD_100, or RMPD_101 for an update) carries.</summary>
public sealed record RmpdNotification(
    SentCarrier Carrier,
    RmpdParty? Sender,
    RmpdParty? Recipient,
    DateOnly StartDate,
    DateOnly EndDate,
    string CountryLoad,
    string CountryUnload,
    bool Loaded,
    string? DocumentType,
    string? DocumentNumber,
    RmpdTransportType TransportType,
    RmpdPermitType PermitType,
    RmpdPermit? Permit,
    string? NotObligedLegalBase,
    string? PreviousRmpdNumber,
    int JourneyDirection,
    RmpdBorder? Entry,
    RmpdBorder? Exit,
    RmpdPlace? StartInPoland,
    RmpdPlace? EndInPoland,
    string TruckCountry,
    string TruckNumber,
    string? TrailerCountry,
    string? TrailerNumber,
    string GeoLocatorNumber,
    string? FailoverLocatorNumber,
    string? FailoverEmail,
    string? Comments,
    string DocumentId,
    string SignerFirstName,
    string SignerLastName);

/// <summary>
/// Builds the carrier's RMPD messages exactly as the PUESC schemas (RMPD v20.11.2024,
/// docs/sent/rmpd-xsd) want them: RMPD_100 registers a carriage, RMPD_101 updates it (with the RMPD
/// number and carrier key), RMPD_104 cancels it. Message elements are in the message namespace,
/// nested ones in PTypes. Pure: tests validate the output against the XSDs.
/// </summary>
public static partial class RmpdXmlBuilder
{
    public const string TypesNs = "http://www.mf.gov.pl/RMPD/2024/03/18/PTypes.xsd";

    public static string MessageNs(string message) => $"http://www.mf.gov.pl/RMPD/2024/03/18/{message}.xsd";

    /// <summary>RMPD_100 without a number, RMPD_101 (update) with one.</summary>
    public static XDocument Build(RmpdNotification n, string? rmpdNumber = null, string? carrierKey = null)
    {
        var message = rmpdNumber is null ? "RMPD_100" : "RMPD_101";
        XNamespace m = MessageNs(message);
        XNamespace t = TypesNs;

        var root = new XElement(m + message, new XAttribute(XNamespace.Xmlns + "tp", TypesNs));
        if (rmpdNumber is not null)
        {
            root.Add(new XElement(m + "RmpdNumber", rmpdNumber));
            if (!string.IsNullOrWhiteSpace(carrierKey))
            {
                root.Add(new XElement(m + "CarrierKey", carrierKey.Trim()));
            }
        }

        root.Add(new XElement(m + "Carrier",
            new XElement(t + "TraderInfo",
                new XElement(t + "TraderName", Cut(n.Carrier.Name, 300)),
                new XElement(t + "TraderIdentityType", n.Carrier.IdentityType),
                new XElement(t + "TraderIdentityNumber", n.Carrier.IdentityNumber)),
            Address(t, "TraderAddress", n.Carrier.Street, n.Carrier.HouseNumber, n.Carrier.City, n.Carrier.Country, n.Carrier.PostalCode)));

        // R07: goods on board need sender, recipient and documents; an empty run has none of them.
        if (n.Loaded)
        {
            root.Add(Party(m + "GoodsSender", t, n.Sender!), Party(m + "GoodsRecipient", t, n.Recipient!));
        }

        var places = new XElement(t + "StartEndPlaceJourney",
            Border(t + "EntranceToPoland", t, n.Entry),
            Border(t + "ExitFromPoland", t, n.Exit),
            Place(t + "StartInsidePL", t, n.StartInPoland),
            Place(t + "EndInsidePL", t, n.EndInPoland));

        root.Add(new XElement(m + "PermissionInfo",
            new XElement(t + "StartTransportDate", Date(n.StartDate)),
            new XElement(t + "EndTransportDate", Date(n.EndDate)),
            new XElement(t + "CountryLoadCode", n.CountryLoad),
            new XElement(t + "CountryUnloadCode", n.CountryUnload),
            new XElement(t + "Loaded", n.Loaded ? "true" : "false"),
            n.Loaded
                ? new XElement(t + "TransportDocuments",
                    new XElement(t + "TypeOfTransportDocument", Cut(n.DocumentType!, 32)),
                    new XElement(t + "NumberOfTransportDocument", Cut(n.DocumentNumber!, 32)))
                : null,
            new XElement(t + "TypeOfRoadTransport", TransportTypeCode(n.TransportType)),
            new XElement(t + "TypeOfPermission", PermitTypeCode(n.PermitType)),
            // R08: a permit header only with a permit, the legal basis only without one.
            n.PermitType != RmpdPermitType.NotObliged && n.Permit is { } p
                ? new XElement(t + "PermissionHeader",
                    new XElement(t + "PermissionCountry", p.Country),
                    new XElement(t + "ValidFrom", Date(p.ValidFrom)),
                    p.ValidTo is { } to ? new XElement(t + "ValidTo", Date(to)) : null,
                    new XElement(t + "PermissionNumber", Cut(p.Number, 32)))
                : null,
            n.PermitType == RmpdPermitType.NotObliged ? new XElement(t + "NotObligedLegalBase", Cut(n.NotObligedLegalBase!, 200)) : null,
            n.JourneyDirection == 2 ? new XElement(t + "PreviousRmpdNumber", n.PreviousRmpdNumber) : null,
            new XElement(t + "JourneyDirection", n.JourneyDirection.ToString(CultureInfo.InvariantCulture)),
            places));

        root.Add(new XElement(m + "MeansOfTransport",
            new XElement(t + "TruckCountry", n.TruckCountry),
            new XElement(t + "TruckNumber", Plate(n.TruckNumber)),
            n.TrailerNumber is null ? null : new XElement(t + "TrailerCountry", n.TrailerCountry),
            n.TrailerNumber is null ? null : new XElement(t + "TrailerNumber", Plate(n.TrailerNumber)),
            new XElement(t + "GeoLocatorNumber", n.GeoLocatorNumber.Trim().ToUpperInvariant()),
            Optional(t + "FailoverGeoLocatorNumber", n.FailoverLocatorNumber?.Trim().ToUpperInvariant()),
            Optional(t + "FailoverCarrierEmail", n.FailoverEmail)));

        root.Add(
            Optional(m + "Comments", n.Comments is null ? null : Cut(n.Comments, 5000)),
            new XElement(m + "DocumentId", n.DocumentId),
            Statements(m, t, n.SignerFirstName, n.SignerLastName));

        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    /// <summary>RMPD_104: cancels a notification (only before the carriage starts, R26).</summary>
    public static XDocument Cancel(string rmpdNumber, string carrierKey, string reason, string documentId, string firstName, string lastName)
    {
        XNamespace m = MessageNs("RMPD_104");
        XNamespace t = TypesNs;
        return new XDocument(new XDeclaration("1.0", "UTF-8", null),
            new XElement(m + "RMPD_104",
                new XAttribute(XNamespace.Xmlns + "tp", TypesNs),
                new XElement(m + "RmpdNumber", rmpdNumber),
                new XElement(m + "CarrierKey", carrierKey),
                new XElement(m + "CancelOfTransport", new XElement(t + "CancelComments", Cut(reason, 5000))),
                new XElement(m + "DocumentId", documentId),
                Statements(m, t, firstName, lastName)));
    }

    public static string ToXml(XDocument doc) => SentXmlBuilder.ToXml(doc);

    /// <summary>What the registered notification depends on: a change of any of these is sent as an update.</summary>
    public static string DataHash(RmpdNotification n)
    {
        static string P(RmpdParty? p) => p is null ? "" : string.Join('/', p.Name, p.IdentityType, p.IdentityNumber, p.Street, p.HouseNumber, p.City, p.PostalCode, p.Country);
        static string B(RmpdBorder? b) => b is null ? "" : string.Join('/', b.Place, b.Road, b.Province, b.Latitude?.ToString("F6", CultureInfo.InvariantCulture), b.Longitude?.ToString("F6", CultureInfo.InvariantCulture));
        static string L(RmpdPlace? p) => p is null ? "" : string.Join('/', p.Street, p.HouseNumber, p.City, p.PostalCode, p.Province, p.Latitude?.ToString("F6", CultureInfo.InvariantCulture), p.Longitude?.ToString("F6", CultureInfo.InvariantCulture));

        var key = string.Join('|', n.Carrier, P(n.Sender), P(n.Recipient), Date(n.StartDate), Date(n.EndDate), n.CountryLoad, n.CountryUnload,
            n.Loaded, n.DocumentType, n.DocumentNumber, n.TransportType, n.PermitType, n.Permit, n.NotObligedLegalBase, n.PreviousRmpdNumber,
            n.JourneyDirection, B(n.Entry), B(n.Exit), L(n.StartInPoland), L(n.EndInPoland), n.TruckCountry, Plate(n.TruckNumber),
            n.TrailerCountry, n.TrailerNumber is null ? "" : Plate(n.TrailerNumber), n.GeoLocatorNumber, n.FailoverLocatorNumber, n.FailoverEmail,
            n.Comments, n.SignerFirstName, n.SignerLastName);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
    }

    public static bool IsRmpdNumber(string? value) => value is not null && RmpdNumberRegex().IsMatch(value.Trim().ToUpperInvariant());

    public static string Plate(string registration) => SentXmlBuilder.Plate(registration);

    public static string TransportTypeCode(RmpdTransportType type) => type switch
    {
        RmpdTransportType.Transit => "TRANSIT_TRANSPORT",
        RmpdTransportType.ThirdCountry => "THIRD_COUNTRY_TRANSPORT",
        RmpdTransportType.Cabotage => "CABOTAGE",
        _ => "BILATERAL_TRANSPORT",
    };

    public static string PermitTypeCode(RmpdPermitType type) => type switch
    {
        RmpdPermitType.EkmtPermission => "EKMT_PERMISSION",
        RmpdPermitType.Cabotage => "CABOTAGE",
        RmpdPermitType.NotObliged => "NOT_OBLIGED",
        _ => "ROAD_PERMISSION",
    };

    /// <summary>Coordinates as the schema wants them: two integer digits, 4 to 10 decimals.</summary>
    public static string Coordinate(double value) => value.ToString("00.000000", CultureInfo.InvariantCulture);

    private static XElement Party(XName name, XNamespace t, RmpdParty p)
        => new(name,
            new XElement(t + "TraderInfo",
                new XElement(t + "TraderName", Cut(p.Name!, 300)),
                new XElement(t + "TraderIdentityType", p.IdentityType),
                new XElement(t + "TraderIdentityNumber", p.IdentityNumber)),
            Address(t, "TraderAddress", p.Street!, p.HouseNumber!, p.City!, p.Country!, p.PostalCode!));

    private static XElement Address(XNamespace t, string name, string street, string house, string city, string country, string postal)
        => new(t + name,
            new XElement(t + "Street", Cut(street, 80)),
            new XElement(t + "HouseNumber", Cut(house, 10)),
            new XElement(t + "City", Cut(city, 60)),
            new XElement(t + "Country", country.Trim().ToUpperInvariant()),
            new XElement(t + "PostalCode", Cut(postal, 9)));

    /// <summary>R13/R14: with coordinates OtherPlace + province + position, otherwise the PDR 1306 crossing and road.</summary>
    private static XElement? Border(XName name, XNamespace t, RmpdBorder? b)
    {
        if (b is null)
        {
            return null;
        }

        if (b.Latitude is { } lat && b.Longitude is { } lon && !string.IsNullOrWhiteSpace(b.Province))
        {
            return new XElement(name,
                new XElement(t + "OtherPlace", Cut(b.Road is null ? b.Place! : $"{b.Place} ({b.Road})", 300)),
                new XElement(t + "Province", b.Province),
                new XElement(t + "Latitude", Coordinate(lat)),
                new XElement(t + "Longitude", Coordinate(lon)));
        }

        return new XElement(name,
            new XElement(t + "RoutePlace", Cut(b.Place!, 255)),
            new XElement(t + "RouteNumber", Cut(b.Road!, 32)));
    }

    private static XElement? Place(XName name, XNamespace t, RmpdPlace? p)
        => p is null
            ? null
            : new XElement(name,
                new XElement(t + "Street", Cut(p.Street!, 80)),
                new XElement(t + "HouseNumber", Cut(p.HouseNumber!, 10)),
                new XElement(t + "City", Cut(p.City!, 60)),
                new XElement(t + "Country", "PL"),
                new XElement(t + "PostalCode", Cut(p.PostalCode!, 9)),
                new XElement(t + "CodeTERC", p.Province),
                new XElement(t + "Latitude", Coordinate(p.Latitude!.Value)),
                new XElement(t + "Longitude", Coordinate(p.Longitude!.Value)));

    private static XElement Statements(XNamespace m, XNamespace t, string first, string last)
        => new(m + "Statements",
            new XElement(t + "Statement1", "true"),
            new XElement(t + "FirstName", Cut(first, 80)),
            new XElement(t + "LastName", Cut(last, 80)));

    private static XElement? Optional(XName name, string? value)
        => string.IsNullOrWhiteSpace(value) ? null : new XElement(name, value.Trim());

    private static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// R01: RMPD takes latin1 and Polish letters only. Serbian, Czech and Slovak letters outside them
    /// lose the mark (Požega -> Pozega), đ becomes dj, Serbian Cyrillic goes to Latin.
    /// </summary>
    public static string Text(string value)
    {
        const string polish = "ąćęłńóśźżĄĆĘŁŃÓŚŹŻ";
        const string cyrillic = "абвгдежзијклмнопрстћуфхцчш";
        const string latin = "abvgdezzijklmnoprstcufhccs";
        var sb = new StringBuilder(value.Length);
        foreach (var c in value.Normalize(NormalizationForm.FormC))
        {
            if (c < 0x100 || polish.Contains(c))
            {
                sb.Append(c);
                continue;
            }

            var lower = char.ToLowerInvariant(c);
            var at = cyrillic.IndexOf(lower);
            var mapped = at >= 0 ? latin[at].ToString() : lower switch
            {
                'đ' or 'ђ' => "dj",
                'љ' => "lj",
                'њ' => "nj",
                'џ' => "dz",
                '\u2013' or '\u2014' => "-",
                '\u2018' or '\u2019' => "'",
                '\u201C' or '\u201D' or '\u201E' => "\"",
                _ => new string(lower.ToString().Normalize(NormalizationForm.FormD).Where(ch => ch < 0x100).ToArray()),
            };
            sb.Append(char.IsUpper(c) && mapped.Length > 0 ? char.ToUpperInvariant(mapped[0]) + mapped[1..] : mapped);
        }

        return sb.ToString();
    }

    private static string Cut(string value, int max)
    {
        value = Text(value).Trim();
        return value.Length > max ? value[..max] : value;
    }

    [GeneratedRegex("^RMPD[0-9]{14}$")]
    private static partial Regex RmpdNumberRegex();
}
