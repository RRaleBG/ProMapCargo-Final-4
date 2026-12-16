namespace ProMapCargo.Mobile.Maps;

/// <summary>
/// A place on the navigation map that can be tapped: from the route's own list (fuel, truck
/// parking, border…), a restriction sign, or one of the map's own icons.
/// </summary>
/// <param name="Kind">fuel, truckstop, parking, border, warehouse, company, service, charging, police, hospital, limit, ban, target.</param>
/// <param name="AlongMeters">Where it is on the route from its start; null away from the route.</param>
/// <param name="Sign">What a restriction sign says ("3,8").</param>
public sealed record MapPlace(string Kind, string Name, double Latitude, double Longitude, double? AlongMeters = null, string? Sign = null)
{
    public bool IsRestriction => Kind is "limit" or "ban";

    public string KindLabel => Kind switch
    {
        "fuel" => "Pumpa",
        "truckstop" => "Odmorište za kamione",
        "parking" => "Parking",
        "border" => "Granični prelaz",
        "warehouse" => "Skladište",
        "company" => "Firma",
        "service" => "Servis i pranje",
        "charging" => "Punjač",
        "police" => "Policija",
        "hospital" => "Bolnica",
        "limit" => "Ograničenje na ruti",
        "ban" => "Zabrana vožnje kamiona",
        _ => "Mesto na mapi",
    };
}

/// <summary>
/// A part of the route to warn about, as shares of its length (0 to 1).
/// </summary>
/// <param name="Hard">True: the truck may not pass (ban in force, limit exceeded); false: it may concern only some of the roads.</param>
/// <param name="Kind">"ban" or "limit".</param>
public sealed record RouteAlert(double From, double To, bool Hard, string Kind, string Text, string? Sign = null);
