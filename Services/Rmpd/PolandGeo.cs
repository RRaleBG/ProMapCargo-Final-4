namespace ProMapCargo.Api.Services.Rmpd;

/// <summary>A road border crossing of Poland: name, road, voivodeship (TERC) and position on the Polish side.</summary>
public sealed record PolishBorderCrossing(string Name, string Road, string Province, string Neighbour, double Latitude, double Longitude);

/// <summary>
/// Just enough of Poland's geography for RMPD: a coarse outline of the country (to see that a route
/// or a truck is in or near Poland), the main road border crossings and the 16 voivodeships with
/// their TERC codes. The outline follows the border within a few kilometres: good for "route goes
/// through Poland" and the alarm before the border, not for legal positions. Crossing names are
/// sent as OtherPlace with province and coordinates, so they need not match the PDR 1306 glossary.
/// </summary>
public static class PolandGeo
{
    /// <summary>Voivodeships: TERC code and name (GeoAddressPL / BorderCross Province).</summary>
    public static readonly IReadOnlyList<(string Code, string Name)> Provinces =
    [
        ("02", "dolnośląskie"), ("04", "kujawsko-pomorskie"), ("06", "lubelskie"), ("08", "lubuskie"),
        ("10", "łódzkie"), ("12", "małopolskie"), ("14", "mazowieckie"), ("16", "opolskie"),
        ("18", "podkarpackie"), ("20", "podlaskie"), ("22", "pomorskie"), ("24", "śląskie"),
        ("26", "świętokrzyskie"), ("28", "warmińsko-mazurskie"), ("30", "wielkopolskie"), ("32", "zachodniopomorskie"),
    ];

    /// <summary>Seats of the voivodeships, to suggest the province of a place in Poland (the dispatcher checks it).</summary>
    private static readonly (string Code, double Lat, double Lon)[] ProvinceSeats =
    [
        ("02", 51.107, 17.038), ("04", 53.123, 18.008), ("06", 51.246, 22.568), ("08", 52.731, 15.240),
        ("10", 51.759, 19.456), ("12", 50.065, 19.945), ("14", 52.230, 21.012), ("16", 50.675, 17.921),
        ("18", 50.041, 21.999), ("20", 53.133, 23.169), ("22", 54.352, 18.646), ("24", 50.264, 19.024),
        ("26", 50.866, 20.628), ("28", 53.778, 20.480), ("30", 52.406, 16.925), ("32", 53.428, 14.553),
    ];

    public static readonly IReadOnlyList<PolishBorderCrossing> Crossings =
    [
        new("Kołbaskowo - Pomellen", "A6", "32", "DE", 53.3365, 14.4280),
        new("Świecko - Frankfurt (Oder)", "A2", "08", "DE", 52.3170, 14.6000),
        new("Olszyna - Forst", "A18", "08", "DE", 51.6420, 14.7390),
        new("Jędrzychowice - Ludwigsdorf", "A4", "02", "DE", 51.1430, 15.0120),
        new("Jakuszyce - Harrachov", "DK3", "02", "CZ", 50.8150, 15.4300),
        new("Kudowa-Słone - Náchod", "DK8", "02", "CZ", 50.4200, 16.2500),
        new("Boboszów - Dolní Lipka", "DK33", "02", "CZ", 50.1250, 16.7700),
        new("Głuchołazy - Mikulovice", "DK40", "16", "CZ", 50.3150, 17.3700),
        new("Pietrowice - Krnov", "DK38", "16", "CZ", 50.0900, 17.7000),
        new("Gorzyczki - Věřňovice", "A1", "24", "CZ", 49.9180, 18.4000),
        new("Chałupki - Bohumín", "DK78", "24", "CZ", 49.9200, 18.3250),
        new("Cieszyn - Chotěbuz", "S52", "24", "CZ", 49.7600, 18.6000),
        new("Zwardoń - Skalité", "S1", "24", "SK", 49.5000, 18.9700),
        new("Chyżne - Trstená", "DK7", "12", "SK", 49.4300, 19.6400),
        new("Łysa Polana - Javorina", "DK49", "12", "SK", 49.2650, 20.1150),
        new("Piwniczna - Mníšek nad Popradom", "DK87", "12", "SK", 49.3900, 20.7300),
        new("Barwinek - Vyšný Komárnik", "DK19", "18", "SK", 49.4300, 21.7000),
        new("Medyka - Szeginie", "DK28", "18", "UA", 49.8050, 22.9300),
        new("Korczowa - Krakowiec", "A4", "18", "UA", 49.9600, 23.0700),
        new("Hrebenne - Rawa Ruska", "DK17", "06", "UA", 50.2450, 23.5800),
        new("Zosin - Ustiług", "DK74", "06", "UA", 50.7200, 24.0700),
        new("Dorohusk - Jagodzin", "DK12", "06", "UA", 51.1600, 23.8000),
        new("Koroszczyn - Kozłowicze", "DK68", "06", "BY", 52.0650, 23.6000),
        new("Bobrowniki - Bierestowica", "DK65", "20", "BY", 53.1200, 23.8900),
        new("Kuźnica - Bruzgi", "DK19", "20", "BY", 53.5100, 23.6400),
        new("Budzisko - Kalvarija", "S61", "20", "LT", 54.3700, 23.0600),
        new("Grzechotki - Mamonowo", "S22", "28", "RU", 54.3900, 19.8000),
        new("Bezledy - Bagrationowsk", "DK51", "28", "RU", 54.3300, 20.5900),
    ];

    /// <summary>Outline of Poland (longitude, latitude), clockwise from the Oder mouth.</summary>
    private static readonly (double Lon, double Lat)[] Outline =
    [
        (14.22, 53.93), (15.57, 54.18), (16.85, 54.59), (17.55, 54.76), (18.33, 54.83), (18.80, 54.60),
        (18.65, 54.40), (19.62, 54.45), (20.50, 54.40), (21.50, 54.33), (22.79, 54.36), (23.00, 54.20),
        (23.50, 53.95), (23.65, 53.51), (23.90, 53.15), (23.85, 52.70), (23.20, 52.25), (23.65, 52.08),
        (23.54, 51.55), (23.80, 51.16), (24.10, 50.85), (24.07, 50.72), (23.60, 50.25), (22.95, 49.80),
        (22.65, 49.20), (22.56, 49.08), (22.00, 49.20), (21.70, 49.43), (21.00, 49.40), (20.60, 49.37),
        (20.10, 49.25), (19.64, 49.43), (19.20, 49.40), (18.85, 49.52), (18.60, 49.75), (18.35, 49.93),
        (17.90, 50.00), (17.70, 50.10), (17.20, 50.30), (16.90, 50.45), (16.70, 50.10), (16.30, 50.40),
        (16.00, 50.60), (15.40, 50.80), (14.82, 50.87), (14.98, 51.10), (14.75, 51.60), (14.70, 52.00),
        (14.60, 52.30), (14.62, 52.60), (14.15, 52.85), (14.40, 53.30), (14.25, 53.70),
    ];

    public static bool Contains(double latitude, double longitude)
    {
        var inside = false;
        for (int i = 0, j = Outline.Length - 1; i < Outline.Length; j = i++)
        {
            var (xi, yi) = Outline[i];
            var (xj, yj) = Outline[j];
            if ((yi > latitude) != (yj > latitude) && longitude < (xj - xi) * (latitude - yi) / (yj - yi) + xi)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>Distance in km to the Polish border (0 inside Poland).</summary>
    public static double DistanceKm(double latitude, double longitude)
    {
        if (Contains(latitude, longitude))
        {
            return 0;
        }

        var best = double.MaxValue;
        for (int i = 0, j = Outline.Length - 1; i < Outline.Length; j = i++)
        {
            best = Math.Min(best, SegmentKm(latitude, longitude, Outline[j], Outline[i]));
        }

        return best;
    }

    /// <summary>The crossing closest to a point, when it is within <paramref name="maxKm"/>.</summary>
    public static PolishBorderCrossing? NearestCrossing(double latitude, double longitude, double maxKm = 60)
    {
        var best = Crossings.MinBy(c => Km(latitude, longitude, c.Latitude, c.Longitude));
        return best is not null && Km(latitude, longitude, best.Latitude, best.Longitude) <= maxKm ? best : null;
    }

    /// <summary>Suggested voivodeship of a place in Poland: the one with the closest seat.</summary>
    public static string? SuggestProvince(double latitude, double longitude)
        => Contains(latitude, longitude) ? ProvinceSeats.MinBy(p => Km(latitude, longitude, p.Lat, p.Lon)).Code : null;

    public static string? ProvinceName(string? code) => Provinces.FirstOrDefault(p => p.Code == code).Name;

    /// <summary>
    /// Where a line (route geometry, longitude/latitude pairs) enters and leaves Poland: the first
    /// and the last point inside. Null when it never enters.
    /// </summary>
    public static ((double Lat, double Lon) Entry, (double Lat, double Lon) Exit)? Passage(IReadOnlyList<(double Lon, double Lat)> line)
    {
        int first = -1, last = -1;
        for (var i = 0; i < line.Count; i++)
        {
            if (!Contains(line[i].Lat, line[i].Lon))
            {
                continue;
            }

            if (first < 0)
            {
                first = i;
            }

            last = i;
        }

        return first < 0 ? null : ((line[first].Lat, line[first].Lon), (line[last].Lat, line[last].Lon));
    }

    public static double Km(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6371.0;
        var dLat = Rad(lat2 - lat1);
        var dLon = Rad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * r * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    private static double SegmentKm(double lat, double lon, (double Lon, double Lat) a, (double Lon, double Lat) b)
    {
        // Equirectangular projection around the point: precise enough for tens of kilometres.
        var k = Math.Cos(Rad(lat));
        double ax = (a.Lon - lon) * k, ay = a.Lat - lat, bx = (b.Lon - lon) * k, by = b.Lat - lat;
        double dx = bx - ax, dy = by - ay;
        var len = dx * dx + dy * dy;
        var t = len == 0 ? 0 : Math.Clamp(-(ax * dx + ay * dy) / len, 0, 1);
        double px = ax + t * dx, py = ay + t * dy;
        return Math.Sqrt(px * px + py * py) * 111.195;
    }

    private static double Rad(double d) => d * Math.PI / 180;
}
