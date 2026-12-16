namespace ProMapCargo.Api.Models;

public sealed class RouteResponse
{
    public string Code { get; init; } = "Ok";

    public string? Message { get; init; }

    public IReadOnlyList<RouteCandidate> Routes { get; init; } = [];

    public int SelectedRouteIndex { get; init; }

    public bool IsTruckSafe { get; init; }

    public IReadOnlyList<RestrictionViolation> Violations { get; init; } = [];

    public RouteSummary? Summary { get; init; }

    public RouteDiagnostics Diagnostics { get; init; } = new();

    public IReadOnlyList<RouteManeuverDto> Maneuvers { get; init; } = [];

    /// <summary>Posted truck speed limit from a distance along the route on (km/h, 0 = unknown). Added 2026-11-30.</summary>
    public IReadOnlyList<SpeedLimitSpanDto> SpeedLimits { get; init; } = [];

    /// <summary>Truck bans the route runs into, leaving at the departure time (or now). Added 2026-12-07.</summary>
    public IReadOnlyList<RouteBanDto> Bans { get; set; } = [];
}

public sealed record RouteBanDto(string CountryCode, string CountryName, DateTimeOffset BanStartUtc, DateTimeOffset BanEndUtc, DateTimeOffset EnterAt, DateTimeOffset LeaveAt, string Text);

public sealed record SpeedLimitSpanDto(double FromMeters, int Kmh);

public sealed class RouteCandidate
{
    public double Distance { get; init; }

    public double Duration { get; init; }

    public object? Geometry { get; init; }

    public object? Legs { get; init; }

    public RouteAnalysis Analysis { get; init; } = new();
}

public sealed class RouteAnalysis
{
    public bool Restricted { get; init; }

    public int Score { get; init; }

    public IReadOnlyList<RestrictionViolation> Violations { get; init; } = [];

    public RouteDebug? Debug { get; init; }
}

public sealed class RouteDebug
{
    public string? Summary { get; init; }

    public string? StartSnap { get; init; }

    public string? EndSnap { get; init; }

    public int TraversalCount { get; init; }

    public IReadOnlyList<string> Highlights { get; init; } = [];
}

public sealed class RestrictionViolation
{
    public string Id { get; init; } = "";

    public string Name { get; init; } = "";

    public string Type { get; init; } = "";

    public string Reason { get; init; } = "";
}

public sealed record RouteSummary(
    double DistanceMeters,
    double DurationSeconds,
    DateTimeOffset? EstimatedArrival);

public sealed class RouteDiagnostics
{
    public string Engine { get; set; } = "";

    public bool UsedFallback { get; set; }

    public int ExpandedStates { get; set; }

    public long? GraphVersion { get; set; }

    public string? FailureReason { get; set; }

    public string? StartSnap { get; set; }

    public string? EndSnap { get; set; }

    public int TraversalCount { get; set; }

    public IReadOnlyList<string> Highlights { get; set; } = [];
}

public sealed record RouteManeuverDto(
    int Index,
    string Type,
    string Instruction,
    double DistanceFromPreviousMeters,
    double DistanceFromRouteStartMeters,
    double Latitude,
    double Longitude,
    string? RoadName,
    string? RoadRef,
    int? RoundaboutExit)
{
    // Added 2026-11-29 (new fields only): turn lanes before the maneuver and the signposted
    // destination, from the OSM tags of the ways (the app draws the lane bar from them).
    [System.Text.Json.Serialization.JsonPropertyName("lanes")]
    public string? Lanes { get; init; }

    [System.Text.Json.Serialization.JsonPropertyName("destination")]
    public string? Destination { get; init; }
}