namespace ProMapCargo.OfflineRouting;

/// <summary>
/// The maneuver in English for foreign drivers (M8b), built from the maneuver's own data (type,
/// road, reference, signposted destination, roundabout exit) instead of the Serbian sentence, so
/// it works for offline and server routes alike.
/// </summary>
public static class ManeuverText
{
    public static string English(string type, string? roadName, string? roadRef, string? destination, int? roundaboutExit)
    {
        var road = string.Join(" ", new[] { roadRef, roadName }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var on = road.Length == 0 ? string.Empty : $" onto {road}";
        var toward = string.IsNullOrWhiteSpace(destination) ? (road.Length == 0 ? string.Empty : $" towards {road}") : $" towards {destination}";
        return type switch
        {
            "depart" => road.Length == 0 ? "Start" : $"Start on {road}",
            "arrive" => "You have arrived",
            "roundabout" => roundaboutExit is { } exit
                ? $"At the roundabout take the {Ordinal(exit)} exit{on}"
                : "Enter the roundabout",
            "exit-right" => $"Take the exit on the right{toward}",
            "exit-left" => $"Take the exit on the left{toward}",
            "merge" => road.Length == 0 ? "Merge onto the motorway" : $"Merge onto {road}",
            "keep-right" => $"Keep right{toward}",
            "keep-left" => $"Keep left{toward}",
            "left" or "turn-left" => $"Turn left{on}",
            "right" or "turn-right" => $"Turn right{on}",
            "slight-left" => $"Bear left{on}",
            "slight-right" => $"Bear right{on}",
            "sharp-left" => $"Turn sharp left{on}",
            "sharp-right" => $"Turn sharp right{on}",
            "uturn" => "Make a U-turn",
            _ => road.Length == 0 ? "Continue straight" : $"Continue on {road}",
        };
    }

    /// <summary>"In 2 kilometres, ..." / "In 300 metres, ..." for the voice.</summary>
    public static string In(double meters) => meters >= 1000
        ? $"In {meters / 1000:0} kilometre{(meters >= 1500 ? "s" : "")}, "
        : $"In {meters:0} metres, ";

    private static string Ordinal(int n) => (n % 100) switch
    {
        11 or 12 or 13 => $"{n}th",
        _ => (n % 10) switch { 1 => $"{n}st", 2 => $"{n}nd", 3 => $"{n}rd", _ => $"{n}th" },
    };
}
