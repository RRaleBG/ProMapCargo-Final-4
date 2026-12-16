using System.Globalization;
using System.Xml.Linq;
using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Sent;

namespace ProMapCargo.Api.Services.Rmpd;

/// <summary>
/// The RMPD confirmation as PUESC shows it (RMPD_110 "Confirmation of the notification of the
/// carriage and assigning the number"), same sections and wording, for printing to PDF.
/// <see cref="Official"/> only when every value comes from RMPD's own answer; a number entered by
/// hand gets the same layout from our data, and the page says that it is not the confirmation.
/// </summary>
public sealed record RmpdDocument(
    bool Official,
    string Message,
    string Number,
    string Status,
    string? CarrierKey,
    RmpdDocument.ReportInfo? Report,
    RmpdDocument.Party Carrier,
    RmpdDocument.Party? Sender,
    RmpdDocument.Party? Recipient,
    string StartDate,
    string EndDate,
    string? CountryLoad,
    string? CountryUnload,
    bool Loaded,
    string? DocumentType,
    string? DocumentNumber,
    string TransportType,
    string PermitType,
    string? NotObligedLegalBase,
    string? PreviousNumber,
    string JourneyDirection,
    RmpdDocument.Permit? PermitInfo,
    RmpdDocument.Border? Entry,
    RmpdDocument.Place? Start,
    RmpdDocument.Border? Exit,
    RmpdDocument.Place? End,
    string? TruckCountry,
    string? TruckNumber,
    string? TrailerCountry,
    string? TrailerNumber,
    string? Locator,
    string? FailoverLocator,
    string? Comments)
{
    public sealed record ReportInfo(string Registered, string Creator, string Modified, string Modifier, string Checksum);

    public sealed record Party(string? IdSisc, string? Name, string? IdentityType, string? IdentityNumber, string Address, string City);

    public sealed record Permit(string Number, string Country, string ValidFrom, string? ValidTo);

    public sealed record Border(string? Place, string? Province, string? Road, string? Position);

    public sealed record Place(string Address, string City, string? Province, string? Terc, string? Position);

    /// <summary>From RMPD_110 or RMPD_111. The key is passed for RMPD_111, which does not repeat it.</summary>
    public static RmpdDocument FromAnswer(XDocument xml, string? carrierKey)
    {
        var root = xml.Root!;
        var info = Child(root, "RegisteredRmpdInfo")!;
        var permission = Child(root, "PermissionInfo")!;
        var transport = Child(root, "MeansOfTransport")!;
        var documents = Child(permission, "TransportDocuments");
        var permit = Child(permission, "PermissionHeader");
        var places = Child(permission, "StartEndPlaceJourney");

        return new RmpdDocument(
            true,
            root.Name.LocalName,
            Value(root, "RmpdNumber") ?? "",
            StatusText(Value(info, "RmpdStatus")),
            Value(root, "CarrierKey") ?? carrierKey,
            new ReportInfo(Time(Value(info, "CreationDate")), Value(info, "Creator") ?? "", Time(Value(info, "ModificationDate")),
                Value(info, "Modifier") ?? "", Value(info, "ChecksumOfSourceDocument") ?? ""),
            Trader(Child(root, "Carrier")!)!,
            Trader(Child(root, "GoodsSender")),
            Trader(Child(root, "GoodsRecipient")),
            Value(permission, "StartTransportDate") ?? "",
            Value(permission, "EndTransportDate") ?? "",
            Value(permission, "CountryLoadCode"),
            Value(permission, "CountryUnloadCode"),
            Value(permission, "Loaded") is "true" or "1",
            Value(documents, "TypeOfTransportDocument"),
            Value(documents, "NumberOfTransportDocument"),
            TransportText(Value(permission, "TypeOfRoadTransport")),
            PermitText(Value(permission, "TypeOfPermission")),
            Value(permission, "NotObligedLegalBaseEn") ?? Value(permission, "NotObligedLegalBase"),
            Value(permission, "PreviousRmpdNumber"),
            DirectionText(Value(permission, "JourneyDirection")),
            permit is null ? null : new Permit(Value(permit, "PermissionNumber") ?? "", Value(permit, "PermissionCountry") ?? "",
                Value(permit, "ValidFrom") ?? "", Value(permit, "ValidTo")),
            Crossing(Child(places, "EntranceToPoland")),
            PolishPlace(Child(places, "StartInsidePL")),
            Crossing(Child(places, "ExitFromPoland")),
            PolishPlace(Child(places, "EndInsidePL")),
            Value(transport, "TruckCountry"),
            Value(transport, "TruckNumber"),
            Value(transport, "TrailerCountry"),
            Value(transport, "TrailerNumber"),
            Value(transport, "GeoLocatorNumber"),
            Value(transport, "FailoverGeoLocatorNumber"),
            Value(root, "Comments"));
    }

    /// <summary>From the notification and its trip, for a number the dispatcher typed in.</summary>
    public static RmpdDocument FromData(RmpdDeclaration d, string? carrierKey, SentSettings? s, Trip? trip, Vehicle? truck, Vehicle? trailer, TransportPermit? permit)
    {
        var polishLoad = d.CountryLoad == "PL";
        var polishUnload = d.CountryUnload == "PL";
        return new RmpdDocument(
            false,
            "RMPD",
            d.RmpdNumber ?? "",
            d.Status == RmpdDeclarationStatus.Cancelled ? "CANCELED" : "",
            carrierKey,
            null,
            new Party(null, s?.CarrierName, s?.IdentityType, s?.IdentityNumber, Join(" ", s?.Street, s?.HouseNumber), CityLine(s?.PostalCode, s?.City, s?.Country)),
            d.Loaded ? Own(d.Sender) : null,
            d.Loaded ? Own(d.Recipient) : null,
            Date(d.StartDate ?? Day(trip?.StartedAt ?? trip?.PlannedStartAt)),
            Date(d.EndDate ?? Day(trip?.PlannedArrivalAt)),
            d.CountryLoad,
            d.CountryUnload,
            d.Loaded,
            d.Loaded ? d.DocumentType : null,
            d.Loaded ? d.DocumentNumber : null,
            TransportText(RmpdXmlBuilder.TransportTypeCode(d.TransportType)),
            PermitText(RmpdXmlBuilder.PermitTypeCode(d.PermitType)),
            d.PermitType == RmpdPermitType.NotObliged ? d.NotObligedLegalBase : null,
            d.JourneyDirection == 2 ? d.PreviousRmpdNumber : null,
            DirectionText(d.JourneyDirection.ToString(CultureInfo.InvariantCulture)),
            permit is null || d.PermitType == RmpdPermitType.NotObliged ? null
                : new Permit(permit.Number, permit.Country, Date(permit.ValidFrom), permit.ValidTo is { } to ? Date(to) : null),
            polishLoad ? null : OwnBorder(d.Entry),
            polishLoad ? OwnPlace(d.StartInPoland) : null,
            polishUnload ? null : OwnBorder(d.Exit),
            polishUnload ? OwnPlace(d.EndInPoland) : null,
            d.TruckCountry ?? s?.Country,
            truck is null ? null : SentXmlBuilder.Plate(truck.Registration),
            trailer is null ? null : d.TrailerCountry ?? s?.Country,
            trailer is null ? null : SentXmlBuilder.Plate(trailer.Registration),
            truck?.SentGeoLocatorNumber,
            truck?.SentFailoverLocatorNumber,
            d.Comments);
    }

    private static Party? Trader(XElement? e)
    {
        if (e is null)
        {
            return null;
        }

        var info = Child(e, "TraderInfo");
        var address = Child(e, "TraderAddress");
        return new Party(Value(info, "IdSisc"), Value(info, "TraderName"), Value(info, "TraderIdentityType"), Value(info, "TraderIdentityNumber"),
            Street(address), CityLine(Value(address, "PostalCode"), Value(address, "City"), Value(address, "Country")));
    }

    private static Border? Crossing(XElement? e) => e is null ? null : new Border(
        Value(e, "RoutePlace") ?? Value(e, "OtherPlace"), Province(Value(e, "Province")), Value(e, "RouteNumber"), Position(Value(e, "Latitude"), Value(e, "Longitude")));

    private static Place? PolishPlace(XElement? e) => e is null ? null : new Place(
        Street(e), CityLine(Value(e, "PostalCode"), Value(e, "City"), "PL"), Province(Value(e, "CodeTERC")), Value(e, "CodeTERC"),
        Position(Value(e, "Latitude"), Value(e, "Longitude")));

    private static Party Own(RmpdParty p) => new(null, p.Name, p.IdentityType, p.IdentityNumber, Join(" ", p.Street, p.HouseNumber), CityLine(p.PostalCode, p.City, p.Country));

    private static Border OwnBorder(RmpdBorder b) => new(b.Place, Province(b.Province), b.Road, Position(Degrees(b.Latitude), Degrees(b.Longitude)));

    private static Place OwnPlace(RmpdPlace p) => new(Join(" ", p.Street, p.HouseNumber), CityLine(p.PostalCode, p.City, "PL"), Province(p.Province), p.Province,
        Position(Degrees(p.Latitude), Degrees(p.Longitude)));

    private static string Street(XElement? e)
        => Join(" ", Value(e, "Street"), Join("/", Value(e, "HouseNumber"), Value(e, "FlatNumber")));

    private static string CityLine(string? postal, string? city, string? country) => Join(", ", Join(" ", postal, city), country);

    private static string? Position(string? lat, string? lon) => lat is null || lon is null ? null : $"{lat}, {lon}";

    /// <summary>TERC starts with the voivodeship; a name (or an unknown code) stays as it is.</summary>
    private static string? Province(string? code)
        => code is { Length: >= 2 } && PolandGeo.Provinces.FirstOrDefault(p => p.Code == code[..2]).Name is { } name ? name : code;

    private static string TransportText(string? code) => code switch
    {
        "BILATERAL_TRANSPORT" => "Bilateral transport",
        "TRANSIT_TRANSPORT" => "Transit transport",
        "THIRD_COUNTRY_TRANSPORT" => "Third country transport",
        "CABOTAGE" => "Cabotage",
        _ => code ?? "",
    };

    // Texts of the schema (PTypes.xsd, TypeOfPermission and JourneyDirection).
    private static string PermitText(string? code) => code switch
    {
        "ROAD_PERMISSION" => "Disposable permit",
        "EKMT_PERMISSION" => "EKMT permit",
        "CABOTAGE" => "Cabotage permit",
        "NOT_OBLIGED" => "Exemption from the obligation to have a permit",
        _ => code ?? "",
    };

    private static string DirectionText(string? code) => code switch
    {
        "1" => "First journey in accordance with the permit template",
        "2" => "Return journey in accordance with the permit template",
        _ => code ?? "",
    };

    private static string StatusText(string? status) => status switch
    {
        "0" => "REGISTERED",
        "2" => "COMPLETE",
        "3" => "CLOSED",
        "4" => "CANCELED",
        "5" => "CLOSED AUTOMATICALLY",
        _ => status?.ToUpperInvariant() ?? "",
    };

    /// <summary>"2026-09-30 godz.12:11:47", as on the PUESC page; a time with an offset is shown in Polish time.</summary>
    private static string Time(string? value)
    {
        if (value is null)
        {
            return "";
        }

        var zoned = value.EndsWith('Z') || value.Length > 19 && value[19..].IndexOfAny(['+', '-']) >= 0;
        // Poland and Serbia share the clock.
        var text = zoned && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, out var at)
            ? DisplayFormat.Local(at).ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)
            : value;
        return text.Length >= 19 && text[10] == 'T' ? $"{text[..10]} godz.{text[11..19]}" : text;
    }

    private static DateOnly? Day(DateTimeOffset? at) => at is { } a ? DateOnly.FromDateTime(DisplayFormat.Local(a).DateTime) : null;

    private static string Date(DateOnly? day) => day?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";

    private static string? Degrees(double? value) => value?.ToString("0.########", CultureInfo.InvariantCulture);

    private static string Join(string separator, params string?[] parts) => string.Join(separator, parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    private static XElement? Child(XElement? scope, string name) => scope?.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    private static string? Value(XElement? scope, string name) => Child(scope, name)?.Value.Trim() is { Length: > 0 } v ? v : null;
}
