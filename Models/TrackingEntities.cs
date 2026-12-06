namespace ProMapCargo.Api.Models;

// Positions from the phones and the vehicle tracking, alerts for dispatch.

public enum PositionSource
{
    Gps, Network, Ip, LastKnown, Manual,
    /// <summary>From the company's vehicle tracking (e.g. iTrack), not from our phone app.</summary>
    Telematics
}

public enum PositionQuality
{
    Excellent, Good, Degraded, Lost, Approximate
}

public sealed class VehiclePositionEvent
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid VehicleId { get; set; }
    public Guid? TripId
    {
        get;
        set;
    }
    /// <summary>Driver whose phone sent the position (Sql/11-ees.sql); null on older rows.</summary>
    public Guid? DriverId { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public double? AccuracyMeters { get; set; }
    public double? SpeedKmh { get; set; }
    public double? Bearing { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public
    PositionSource Source
    { get; set; }
    public PositionQuality Quality { get; set; }
}

public sealed class OperationalAlert
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Type { get; set; } = "System";
    public string Severity { get; set; } = "Info";
    public string Status { get; set; } = "Open";
    public Guid? TripId { get; set; }
    public Guid? VehicleId { get; set; }
    public Guid? DriverId { get; set; }
    public string Message { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ResolvedAt { get; set; }
    // "Odloži": the alert opens again by itself at this time (null while not snoozed).
    public DateTimeOffset? SnoozedUntil { get; set; }
    public string Source { get; set; } = "System";
    public string? MetadataJson { get; set; }
}
