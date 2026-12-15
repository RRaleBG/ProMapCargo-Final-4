using System.Text.Json;
using System.Text.RegularExpressions;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Rmpd;

/// <summary>
/// Sees whether a transport order goes into, out of or through Poland and fills a new RMPD
/// notification from it: countries and parties from the loading and unloading stops, the place in
/// Poland (address, suggested voivodeship, coordinates) or the border crossing (from the route,
/// when the trip has one), the type of carriage and a valid permit from the company's register.
/// The dispatcher completes the rest (CMR number, identifiers). Pure, so the rules are tested.
/// </summary>
public static partial class RmpdDetector
{
    /// <summary>True when a stop is in Poland or the route passes through it.</summary>
    public static bool InvolvesPoland(IReadOnlyList<TransportStop> stops, IReadOnlyList<(double Lon, double Lat)>? route)
        => stops.Any(s => IsPoland(s.CountryCode) || s.CountryCode is null && PolandGeo.Contains(s.Latitude, s.Longitude))
           || route is { Count: > 1 } && PolandGeo.Passage(route) is not null;

    public static RmpdTransportType TransportType(string? load, string? unload, string? carrierCountry)
    {
        var inLoad = IsPoland(load);
        var inUnload = IsPoland(unload);
        if (inLoad && inUnload)
        {
            return RmpdTransportType.Cabotage;
        }

        if (!inLoad && !inUnload)
        {
            return RmpdTransportType.Transit;
        }

        var other = inLoad ? unload : load;
        return string.Equals(other?.Trim(), carrierCountry?.Trim(), StringComparison.OrdinalIgnoreCase)
            ? RmpdTransportType.Bilateral
            : RmpdTransportType.ThirdCountry;
    }

    /// <summary>A new notification for the order, filled with everything the order and the route tell.</summary>
    public static RmpdDeclaration Prefill(
        Guid companyId,
        TransportOrder order,
        IReadOnlyList<TransportStop> stops,
        IReadOnlyList<(double Lon, double Lat)>? route,
        string? carrierCountry,
        IReadOnlyList<TransportPermit> permits,
        DateOnly today)
    {
        var ordered = stops.OrderBy(s => s.Sequence).ToList();
        var loading = ordered.FirstOrDefault(s => s.Type is TransportStopType.Loading or TransportStopType.LoadingAndUnloading) ?? ordered.FirstOrDefault();
        var unloading = ordered.LastOrDefault(s => s.Type is TransportStopType.Unloading or TransportStopType.LoadingAndUnloading) ?? ordered.LastOrDefault();

        var load = Country(loading);
        var unload = Country(unloading);
        var type = TransportType(load, unload, carrierCountry);

        var d = new RmpdDeclaration
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            TransportOrderId = order.Id,
            CountryLoad = load,
            CountryUnload = unload,
            TransportType = type,
            PermitType = type == RmpdTransportType.Cabotage ? RmpdPermitType.Cabotage : RmpdPermitType.RoadPermission,
            Loaded = true,
            DocumentType = "CMR",
            Sender = Party(loading),
            Recipient = Party(unloading),
            Status = RmpdDeclarationStatus.NeedsData,
        };

        if (IsPoland(load) && loading is not null)
        {
            d.StartInPoland = Place(loading);
        }

        if (IsPoland(unload) && unloading is not null)
        {
            d.EndInPoland = Place(unloading);
        }

        var passage = route is { Count: > 1 } ? PolandGeo.Passage(route) : null;
        if (!IsPoland(load) && passage is { } p1 && PolandGeo.NearestCrossing(p1.Entry.Lat, p1.Entry.Lon) is { } inC)
        {
            d.Entry = Border(inC);
        }

        if (!IsPoland(unload) && passage is { } p2 && PolandGeo.NearestCrossing(p2.Exit.Lat, p2.Exit.Lon) is { } outC)
        {
            d.Exit = Border(outC);
        }

        var permit = PickPermit(permits, d.PermitType, today);
        d.PermitId = permit?.Id;
        return d;
    }

    /// <summary>A valid, active permit of the type; the one that runs out first.</summary>
    public static TransportPermit? PickPermit(IReadOnlyList<TransportPermit> permits, RmpdPermitType type, DateOnly day)
        => permits
            .Where(p => p.IsActive && p.Type == type && p.ValidFrom <= day.AddDays(RmpdPlanner.DaysAhead) && (p.ValidTo is null || p.ValidTo >= day))
            .OrderBy(p => p.ValidTo ?? DateOnly.MaxValue)
            .FirstOrDefault();

    /// <summary>Points (longitude, latitude) of a stored route geometry (GeoJSON LineString or any nested coordinate arrays).</summary>
    public static IReadOnlyList<(double Lon, double Lat)> RoutePoints(string? geometryJson)
    {
        var points = new List<(double, double)>();
        if (string.IsNullOrWhiteSpace(geometryJson))
        {
            return points;
        }

        try
        {
            using var doc = JsonDocument.Parse(geometryJson);
            Collect(doc.RootElement, points);
        }
        catch (JsonException)
        {
            // An unreadable geometry only means the crossing is not suggested.
        }

        return points;
    }

    private static void Collect(JsonElement e, List<(double, double)> points)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Array when e.GetArrayLength() >= 2 && e[0].ValueKind == JsonValueKind.Number && e[1].ValueKind == JsonValueKind.Number:
                points.Add((e[0].GetDouble(), e[1].GetDouble()));
                break;
            case JsonValueKind.Array:
                foreach (var item in e.EnumerateArray())
                {
                    Collect(item, points);
                }

                break;
            case JsonValueKind.Object:
                foreach (var prop in e.EnumerateObject())
                {
                    if (prop.Name.Equals("coordinates", StringComparison.OrdinalIgnoreCase) || prop.Name.Equals("geometry", StringComparison.OrdinalIgnoreCase))
                    {
                        Collect(prop.Value, points);
                    }
                }

                break;
        }
    }

    private static RmpdParty Party(TransportStop? s)
    {
        if (s is null)
        {
            return new RmpdParty();
        }

        var (street, house, postal) = SplitAddress(s.Address, Country(s));
        return new RmpdParty
        {
            Name = s.Name.Trim().Length >= 2 ? s.Name.Trim() : null,
            // Unknown identifier: RMPD accepts BRAK with the number BRAK (R03); the dispatcher can enter NIP / VAT.
            IdentityType = "BRAK",
            IdentityNumber = "BRAK",
            Street = street ?? "BRAK",
            HouseNumber = house ?? "BRAK",
            City = string.IsNullOrWhiteSpace(s.City) ? null : s.City.Trim(),
            PostalCode = postal,
            Country = Country(s),
        };
    }

    private static RmpdPlace Place(TransportStop s)
    {
        var (street, house, postal) = SplitAddress(s.Address, "PL");
        var inPoland = PolandGeo.Contains(s.Latitude, s.Longitude);
        return new RmpdPlace
        {
            Street = street ?? "BRAK",
            HouseNumber = house ?? "BRAK",
            City = string.IsNullOrWhiteSpace(s.City) ? null : s.City.Trim(),
            PostalCode = postal,
            Province = inPoland ? PolandGeo.SuggestProvince(s.Latitude, s.Longitude) : null,
            Latitude = inPoland ? Math.Round(s.Latitude, 6) : null,
            Longitude = inPoland ? Math.Round(s.Longitude, 6) : null,
        };
    }

    private static RmpdBorder Border(PolishBorderCrossing c) => new()
    {
        Place = c.Name,
        Road = c.Road,
        Province = c.Province,
        Latitude = c.Latitude,
        Longitude = c.Longitude,
    };

    /// <summary>"Mokiny 22, 11-010 Mokiny" -> street "Mokiny", number "22", postal code "11-010".</summary>
    public static (string? Street, string? House, string? Postal) SplitAddress(string? address, string? country)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return (null, null, null);
        }

        var postal = (IsPoland(country) ? PolishPostal() : AnyPostal()).Match(address) is { Success: true } pm ? pm.Value : null;
        var first = address.Split(',')[0].Trim();
        if (postal is not null && first.Contains(postal, StringComparison.Ordinal))
        {
            first = first.Replace(postal, "", StringComparison.Ordinal).Trim();
        }

        var m = StreetNumber().Match(first);
        return m.Success
            ? (Nullable(m.Groups["street"].Value), Nullable(m.Groups["no"].Value), postal)
            : (Nullable(first), null, postal);
    }

    private static string? Nullable(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Country(TransportStop? s)
    {
        if (s is null)
        {
            return null;
        }

        if (s.CountryCode is { } c && c.Trim().Length == 2)
        {
            return CountryCode(c);
        }

        return PolandGeo.Contains(s.Latitude, s.Longitude) ? "PL" : null;
    }

    /// <summary>The two-letter code RMPD takes. Kosovo is XK in the customs list, some orders carry RK.</summary>
    public static string CountryCode(string code) => code.Trim().ToUpperInvariant() is var c && c == "RK" ? "XK" : c;

    private static bool IsPoland(string? country) => string.Equals(country?.Trim(), "PL", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^(?<street>.*?\D)\s*(?<no>\d+[A-Za-z]?(?:/\d+[A-Za-z]?)?)$")]
    private static partial Regex StreetNumber();

    [GeneratedRegex(@"\b\d{2}-\d{3}\b")]
    private static partial Regex PolishPostal();

    [GeneratedRegex(@"\b\d{4,6}\b")]
    private static partial Regex AnyPostal();
}
