namespace ProMapCargo.Api.Models;

/// <summary>
/// A vehicle tracking share link of the company (iTrack: share.m.itrack.hu/tracking?t=TOKEN).
/// Added on /vehicles/itrack; every vehicle shared by the link is created or matched by
/// registration and read every 15 seconds. The token is a secret: it is kept only here.
/// </summary>
public sealed class TelematicsLink
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Provider { get; set; } = "iTrack";
    /// <summary>The share token, encrypted (TelematicsTokenProtector); plain in rows from before 2026-12-06.</summary>
    public string Token { get; set; } = "";

    /// <summary>SHA-256 of the token: the same link is found again without decrypting.</summary>
    public string TokenHash { get; set; } = "";

    /// <summary>The token's last 6 characters, shown on /vehicles/itrack.</summary>
    public string TokenTail { get; set; } = "";
    public string? Label { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset? LastSyncAt { get; set; }
    public string? LastError { get; set; }
    public int VehicleCount { get; set; }
}

/// <summary>
/// The latest state of a vehicle as its tracking link reports it (one row per vehicle).
/// History of the positions is in vehicle_position_events (source Telematics).
/// </summary>
public sealed class VehicleTelematics
{
    public Guid VehicleId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid LinkId { get; set; }
    public long ExternalId { get; set; }
    public string ExternalName { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Driver name read from the link's description ("/AB490PZ, Ime Prezime - Posao").</summary>
    public string? DriverName { get; set; }
    public DateTimeOffset? FixAt { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public double? SpeedKmh { get; set; }
    public double? Bearing { get; set; }
    public string? Address { get; set; }
    /// <summary>"FMS index km": the vehicle's odometer.</summary>
    public decimal? OdometerKm { get; set; }
    public decimal? BatteryVoltage { get; set; }
    public decimal? Fuel1Liters { get; set; }
    public decimal? Fuel2Liters { get; set; }
    public decimal? FuelTotalLiters { get; set; }
    public decimal? EngineTemperatureC { get; set; }
    /// <summary>Every sensor of the link as [{ name, value, at }], also the ones without a column.</summary>
    public string? MeasuresJson { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Fuel level and FMS odometer of a vehicle over time (iTrack, every 5 minutes or on a change of
/// 3 L): consumption, refuels and fuel lost while standing are read from these (FuelAnalysis).
/// </summary>
public sealed class VehicleFuelSample
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid VehicleId { get; set; }
    public DateTimeOffset At { get; set; }
    public decimal? FuelLiters { get; set; }
    public decimal? OdometerKm { get; set; }
    public double? SpeedKmh { get; set; }
}
