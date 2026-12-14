using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Sent;

/// <summary>Everything one carrier supplement (SENT_202 / SENT_102) carries.</summary>
public sealed record SentSupplement(
    SentKind Kind,
    string SentNumber,
    string CarrierKey,
    SentCarrier Carrier,
    string TruckNumber,
    string? TrailerNumber,
    string? GeoLocatorNumber,
    string? FailoverLocatorNumber,
    string? FailoverEmail,
    string? DriverKey,
    string DocumentType,
    string DocumentNumber,
    DateOnly StartDate,
    DateOnly EndDate,
    string? BorderPlace,
    string? BorderRoad,
    string DocumentId,
    string SignerFirstName,
    string SignerLastName);

public sealed record SentCarrier(
    string Name,
    string IdentityType,
    string IdentityNumber,
    string Street,
    string HouseNumber,
    string City,
    string PostalCode,
    string Country);

/// <summary>
/// Builds the carrier's SENT supplements exactly as the PUESC schemas (messages version 20210118,
/// docs/sent/xsd) want them: SENT_202 for goods coming into Poland, SENT_102 for goods leaving it.
/// The message's own elements are in its namespace, the nested ones in STypes (elementFormDefault
/// qualified in both). Pure: tests validate the output against the XSDs.
/// </summary>
public static partial class SentXmlBuilder
{
    public const string TypesNs = "http://www.mf.gov.pl/SENT/2017/12/08/STypes.xsd";

    public static string MessageName(SentKind kind) => kind == SentKind.Import ? "SENT_202" : "SENT_102";

    public static string MessageNs(SentKind kind) => $"http://www.mf.gov.pl/SENT/2017/12/08/{MessageName(kind)}.xsd";

    public static XDocument Build(SentSupplement s)
    {
        XNamespace m = MessageNs(s.Kind);
        XNamespace t = TypesNs;

        var carrier = new XElement(m + "Carrier",
            new XElement(t + "TraderInfo",
                new XElement(t + "TraderName", Cut(s.Carrier.Name, 300)),
                new XElement(t + "TraderIdentityType", s.Carrier.IdentityType),
                new XElement(t + "TraderIdentityNumber", s.Carrier.IdentityNumber)),
            new XElement(t + "TraderAddress",
                new XElement(t + "Street", Cut(s.Carrier.Street, 80)),
                new XElement(t + "HouseNumber", Cut(s.Carrier.HouseNumber, 10)),
                new XElement(t + "City", Cut(s.Carrier.City, 60)),
                new XElement(t + "Country", s.Carrier.Country.ToUpperInvariant()),
                new XElement(t + "PostalCode", Cut(s.Carrier.PostalCode, 9))));

        var means = new XElement(m + "MeansOfTransport",
            new XElement(t + "TruckOrTrainNumber", Plate(s.TruckNumber)),
            Optional(t + "TrailerOrWagonNumber", s.TrailerNumber is null ? null : Plate(s.TrailerNumber)),
            Optional(t + "GeoLocatorNumber", s.GeoLocatorNumber?.Trim().ToUpperInvariant()),
            Optional(t + "FailoverGeoLocatorNumber", s.FailoverLocatorNumber?.Trim().ToUpperInvariant()),
            Optional(t + "FailoverCarrierEmail", s.FailoverEmail?.Trim()),
            Optional(t + "DriverKey", s.DriverKey?.Trim()));

        var documents = new XElement(m + "GoodsTransportDocuments",
            new XElement(t + "TypeOfTransportDocument", Cut(s.DocumentType, 32)),
            new XElement(t + "NumberOfTransportDocument", Cut(s.DocumentNumber, 32)));

        var border = new XElement(t + (s.Kind == SentKind.Import ? "EntranceToPoland" : "ExitFromPoland"),
            Optional(t + "RoutePlace", s.BorderPlace is null ? null : Cut(s.BorderPlace, 255)),
            Optional(t + "RouteNumber", s.BorderRoad));

        var transport = new XElement(m + "Transport",
            new XElement(t + "StartTransportDate", Date(s.StartDate)),
            new XElement(t + "EndTransportDate", Date(s.EndDate)),
            // Import: the crossing is required; export: only when the goods leave Poland by road.
            s.Kind == SentKind.Import || border.HasElements ? border : null);

        var statements = new XElement(m + "Statements",
            new XElement(t + "Statement1", "true"),
            new XElement(t + "FirstName", Cut(s.SignerFirstName, 80)),
            new XElement(t + "LastName", Cut(s.SignerLastName, 80)));

        var root = new XElement(m + MessageName(s.Kind),
            new XAttribute(XNamespace.Xmlns + "tp", TypesNs),
            new XElement(m + "SentNumber", s.SentNumber),
            new XElement(m + "CarrierKey", s.CarrierKey),
            carrier,
            means);

        // SENT_202: documents before Transport; SENT_102: after it.
        if (s.Kind == SentKind.Import)
        {
            root.Add(documents, transport);
        }
        else
        {
            root.Add(transport, documents);
        }

        root.Add(new XElement(m + "DocumentId", s.DocumentId), statements);
        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    public static string ToXml(XDocument doc)
    {
        using var writer = new Utf8StringWriter();
        doc.Save(writer, SaveOptions.DisableFormatting);
        return writer.ToString();
    }

    /// <summary>
    /// What the supplement depends on: a change of any of these (another truck, trailer, locator,
    /// dates, crossing) means SENT must get the supplement again.
    /// </summary>
    public static string DataHash(SentSupplement s)
    {
        var key = string.Join('|', s.Kind, s.SentNumber, s.Carrier, Plate(s.TruckNumber), s.TrailerNumber is null ? "" : Plate(s.TrailerNumber),
            s.GeoLocatorNumber, s.FailoverLocatorNumber, s.FailoverEmail, s.DriverKey, s.DocumentType, s.DocumentNumber,
            Date(s.StartDate), Date(s.EndDate), s.BorderPlace, s.BorderRoad, s.SignerFirstName, s.SignerLastName);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
    }

    public static bool IsSentNumber(string? value) => value is not null && SentNumberRegex().IsMatch(value);

    public static bool IsCarrierKey(string? value) => value is not null && CarrierKeyRegex().IsMatch(value);

    public static bool IsGeoLocator(string? value) => value is not null && GeoLocatorRegex().IsMatch(value.Trim().ToUpperInvariant());

    public static bool IsFailoverLocator(string? value) => value is not null && FailoverLocatorRegex().IsMatch(value.Trim().ToUpperInvariant());

    /// <summary>Registration as SENT wants it: letters and digits only, upper case ("BG 123-AB" -> "BG123AB").</summary>
    public static string Plate(string registration)
        => new(registration.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static XElement? Optional(XName name, string? value)
        => string.IsNullOrWhiteSpace(value) ? null : new XElement(name, value.Trim());

    private static string Date(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Cut(string value, int max)
    {
        value = value.Trim();
        return value.Length > max ? value[..max] : value;
    }

    [GeneratedRegex("^SENT[0-9]{14}$")]
    private static partial Regex SentNumberRegex();

    [GeneratedRegex("^KD-[1-9]{2}[XLANTCYDRUEFZPHMJSKW]{2}$")]
    private static partial Regex CarrierKeyRegex();

    [GeneratedRegex("^[ZAUM][0-9]{2}-[ABCEFGHKMNPRSTWXYZ]{2}[0-9]{2}[ABCEFGHKMNPRSTWXYZ]{2}-[0-9]$")]
    private static partial Regex GeoLocatorRegex();

    [GeneratedRegex("^[AMU][0-9]{2}-[ABCEFGHKMNPRSTWXYZ]{2}[0-9]{2}[ABCEFGHKMNPRSTWXYZ]{2}-[0-9]$")]
    private static partial Regex FailoverLocatorRegex();

    private sealed class Utf8StringWriter : StringWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
    }
}
