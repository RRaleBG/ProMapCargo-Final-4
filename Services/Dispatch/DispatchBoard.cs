namespace ProMapCargo.Api.Services.Dispatch;

/// <summary>
/// Everything the dispatch page shows, built on the server: counters, every vehicle with its
/// latest position (iTrack or the driver's phone, whichever is newer), all tracking values and
/// sensors, the driver and the running trip, plus running trips and open alerts.
/// </summary>
public sealed record DispatchBoard(
    DispatchKpi Kpi,
    IReadOnlyList<DispatchVehicle> Vehicles,
    IReadOnlyList<DispatchTrip> Trips,
    IReadOnlyList<DispatchAlert> Alerts,
    DateTimeOffset GeneratedAt);

public sealed record DispatchKpi(
    int Vehicles,
    int Moving,
    int Stopped,
    int Offline,
    int ActiveTrips,
    int PlannedTrips,
    int OpenAlerts,
    int Delays,
    int Incidents,
    int Borders,
    int Dispatchers,
    int DispatchersOnline);

/// <summary>
/// One vehicle on the board. The first names match the earlier api/dispatch/vehicles answer
/// (the phone's fleet map reads them); the rest is added.
/// </summary>
public sealed record DispatchVehicle(
    Guid Id,
    string Registration,
    string? Name,
    string? Driver,
    // "iTrack", "GPS" (driver's phone) or null without any position.
    string? Source,
    // "moving" above 3 km/h, "stopped", "offline" when the last fix is older than 30 minutes.
    string Motion,
    bool Maintenance,
    DateTimeOffset? FixAt,
    double? Latitude,
    double? Longitude,
    double? SpeedKmh,
    double? Bearing,
    string? Address,
    decimal? OdometerKm,
    decimal? BatteryVoltage,
    decimal? Fuel1Liters,
    decimal? Fuel2Liters,
    decimal? FuelTotalLiters,
    decimal? EngineTemperatureC,
    string? Description,
    Guid? DriverId,
    string? DriverPhone,
    string? TrackingName,
    DateTimeOffset? TrackingUpdatedAt,
    IReadOnlyList<DispatchSensor> Sensors,
    DispatchTrip? Trip,
    int OpenAlerts);

/// <summary>A tracking value as the link reports it ("Nivo Goriva 1 [liter]" = "88.00 l") and when it was read.</summary>
public sealed record DispatchSensor(string Name, string Value, DateTimeOffset? At);

public sealed record DispatchTrip(
    Guid Id,
    string? TripNumber,
    string Status,
    string State,
    string? Vehicle,
    string? Driver,
    string Route,
    double ProgressPercent,
    double RemainingMeters,
    DateTimeOffset? PlannedStartAt,
    DateTimeOffset? PlannedArrivalAt,
    string? NextStop,
    DateTimeOffset? NextStopPlannedAt,
    DateTimeOffset? LastGpsAt);

public sealed record DispatchAlert(Guid Id, string Type, string Severity, string Message, DateTimeOffset CreatedAt, string? Vehicle, Guid? VehicleId);
