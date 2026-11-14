namespace ProMapCargo.Api.Services.Fleet;

/// <summary>
/// The vehicles page, built on the server: counters, one row per vehicle with everything shown,
/// and the choices of the assignment form (drivers and trailers with the vehicle they are on now).
/// </summary>
public sealed record VehicleBoard(
    VehicleBoardKpi Kpi,
    IReadOnlyList<VehicleRow> Rows,
    IReadOnlyList<VehicleAssignmentOption> Drivers,
    IReadOnlyList<VehicleAssignmentOption> Trailers);

/// <summary>Trailers are counted apart; the other counters are trucks and vans only.</summary>
public sealed record VehicleBoardKpi(int Total, int Active, int DocumentsDue, int Inactive, int Trailers, int Maintenance);

/// <summary>A driver or trailer that can be put on a vehicle, and the vehicle that has it now.</summary>
public sealed record VehicleAssignmentOption(Guid Id, string Label, Guid? OnVehicleId, string? OnVehicle);

/// <summary>
/// One vehicle. Trip and last GPS are read as they are now (open trip of the vehicle, newest
/// position from the phone or telematics); the stored current_trip_id is not kept in step.
/// </summary>
public sealed record VehicleRow(
    Guid Id,
    string Registration,
    string Description,
    string? Vin,
    string? Make,
    string? Model,
    int? Year,
    bool IsTrailer,
    string TypeLabel,
    string WeightLabel,
    string Status,
    string StatusLabel,
    string StatusCss,
    Guid? DriverId,
    string? DriverName,
    Guid? TripId,
    string? TripNumber,
    string? TripState,
    string? TripRoute,
    // "online" (fix within 2 min), "stale" (within 15 min), "offline".
    string GpsState,
    string GpsLabel,
    DateTimeOffset? LastGpsAt,
    string? FleetNumber,
    string? EmissionClass,
    string? FuelCard,
    Guid? TrailerId,
    string? Trailer,
    // For a trailer: the vehicle towing it now.
    string? TowedBy,
    int? OdometerKm,
    string Dimensions,
    string AxlesLabel,
    string? Notes,
    IReadOnlyList<DriverDocument> Documents)
{
    /// <summary>The worst document state: "expired", "soon" (within 30 days), "missing" or "ok".</summary>
    public string DocumentsState => Documents.Any(x => x.State == "expired") ? "expired"
        : Documents.Any(x => x.State == "soon") ? "soon"
        : Documents.Any(x => x.State == "missing" && x.Required) ? "missing"
        : "ok";
}
