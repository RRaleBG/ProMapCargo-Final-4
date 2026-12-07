namespace ProMapCargo.Api.Models;

/// <summary>
/// The driver's check of the vehicle before departure (M2): tyres, lights, brakes, documents...
/// each item OK or a problem with a note, damage photos. A problem opens a fault in the
/// vehicle log and a "VehicleDefect" alert.
/// </summary>
public sealed class VehicleCheck
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid VehicleId { get; set; }
    public Guid DriverId { get; set; }
    public Guid? TripId { get; set; }
    public DateTimeOffset At { get; set; }
    /// <summary>[{ key, label, ok, note }] as checked on the phone.</summary>
    public string ItemsJson { get; set; } = "[]";
    public int DefectCount { get; set; }
    public string? Notes { get; set; }
    public int? OdometerKm { get; set; }
    /// <summary>Stored file ids of the photos ("id;id").</summary>
    public string? PhotoReference { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
