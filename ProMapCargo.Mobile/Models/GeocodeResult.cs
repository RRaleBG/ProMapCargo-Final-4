namespace ProMapCargo.Mobile.Models;

public sealed class GeocodeResult
{
    public double Lat { get; set; }
    public double Lon { get; set; }
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Place kind from the place index (city, town, street, fuel, truckparking, ...), "recent", "coordinates".</summary>
    public string? Type { get; set; }

    /// <summary>"12 km" from the truck, set by the search; empty without a GPS fix.</summary>
    public string DistanceText { get; set; } = string.Empty;

    /// <summary>The part after the comma ("..., Beograd") matched nothing: the result is from elsewhere.</summary>
    public bool ContextIgnored { get; set; }

    public string Title => DisplayName.Split(',')[0].Trim();
    public string Subtitle
    {
        get
        {
            var idx = DisplayName.IndexOf(',');
            var context = idx < 0 ? string.Empty : DisplayName[(idx + 1)..].Trim();
            // "Pumpa · 12 km · Novi Sad": what it is and how far, then where.
            return string.Join(" · ", new[] { KindLabel, DistanceText, context }.Where(part => part.Length > 0));
        }
    }

    public string KindGlyph => Type?.ToLowerInvariant() switch
    {
        "recent" => "🕘",
        "coordinates" => "📍",
        "fuel" => "⛽",
        "truckstop" => "🚛",
        "truckparking" => "🅿️",
        "bordercrossing" => "🛂",
        "company" => "🏢",
        "factory" => "🏭",
        "warehouse" => "📦",
        "street" => "🛣️",
        "city" or "town" => "🏙️",
        "country" => "🌍",
        _ => "📌",
    };

    public string KindLabel => Type?.ToLowerInvariant() switch
    {
        "recent" => "Nedavno",
        "coordinates" => "Koordinate",
        "fuel" => "Pumpa",
        "truckstop" => "Stajalište za kamione",
        "truckparking" => "Parking za kamione",
        "bordercrossing" => "Granični prelaz",
        "company" => "Firma",
        "factory" => "Fabrika",
        "warehouse" => "Magacin",
        "street" => "Ulica",
        "city" => "Grad",
        "town" => "Mesto",
        "village" => "Selo",
        "suburb" => "Naselje",
        "hamlet" => "Zaselak",
        "country" => "Država",
        _ => string.Empty,
    };
}
