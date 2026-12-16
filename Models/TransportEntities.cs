using System.ComponentModel.DataAnnotations.Schema;

namespace ProMapCargo.Api.Models;

// Orders, stops, trips, their routes and what happens on the road.

public enum TransportOrderStatus
{
    Draft, Planned, Assigned, Dispatched, Loading, Loaded, InTransit, AtBorder, Unloading, Delivered, Closed, Cancelled
}

public enum TransportOrderPriority
{
    Low, Normal, High, Critical
}

public sealed class TransportOrder
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string OrderNumber { get; set; } = "";
    public string CustomerName { get; set; } = "";
    /// <summary>The customer in the register (W3); CustomerName keeps the name as it was on the order.</summary>
    public Guid? CustomerId { get; set; }
    public TransportOrderStatus Status { get; set; } = TransportOrderStatus.Draft;
    public TransportOrderPriority Priority { get; set; } = TransportOrderPriority.Normal;
    public string? CargoDescription { get; set; }
    public decimal? CargoWeightTons { get; set; }
    public decimal? CargoVolumeM3
    {
        get;
        set;
    }
    public int? Pallets { get; set; }
    public bool Hazmat { get; set; }
    public Guid? DriverId { get; set; }
    public Guid?
        VehicleId
    { get; set; }

    // Price agreed with the customer, the driver's share of it (percent) and the cash
    // advance handed to the driver for business expenses on the road. The advance is always
    // money in EUR or RSD, each in its own column; the order's currency decides only the price
    // and the share (see OrderAdvances).
    public decimal? TransportPrice { get; set; }
    public decimal? DriverEarningPercent { get; set; }
    public decimal? AdvanceAmountEur { get; set; }
    public decimal? AdvanceAmountRsd { get; set; }

    /// <summary>
    /// Legacy reading of the advance in the order's currency, for older phone clients. Only an
    /// EUR or RSD order has one: an order in BAM, MKD and the like can still carry an advance,
    /// but it is money in EUR or RSD and is read from the two fields above.
    /// </summary>
    [NotMapped]
    public decimal? AdvanceAmount => Currency?.Trim().ToUpperInvariant() switch
    {
        "EUR" => AdvanceAmountEur,
        "RSD" => AdvanceAmountRsd,
        _ => null,
    };
    public string Currency { get; set; } = "EUR";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum TransportStopType
{
    Loading, Unloading, LoadingAndUnloading, Border, Rest, Fuel, Other
}

public enum TransportStopStatus
{
    Planned, Arrived, InService, Completed, Skipped
}

public sealed class TransportStop
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid TransportOrderId { get; set; }
    public int Sequence
    {
        get; set;
    }
    public TransportStopType Type { get; set; }
    public TransportStopStatus Status { get; set; } =
        TransportStopStatus.Planned;
    public string Name { get; set; } = "";
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? CountryCode { get; set; }
    public double
        Latitude
    { get; set; }
    public double Longitude { get; set; }
    public DateTimeOffset? PlannedAt { get; set; }
    public DateTimeOffset?
        ArrivedAt
    { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public int WaitingMinutes { get; set; }
    public int
        ServiceMinutes
    { get; set; }
    public string? Notes { get; set; }
}

public enum TripStatus
{
    Planned, Active, Paused, Completed, Cancelled
}

public enum TripExecutionState
{
    Planned, Assigned, ReadyForDeparture, Loading, Loaded, InTransit, ApproachingStop, AtStop, Waiting, BorderCrossing, Unloading,
    Completed, Cancelled, Suspended
}

public sealed class Trip
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid TransportOrderId { get; set; }
    public Guid? DriverId
    { get; set; }
    public Guid? VehicleId { get; set; }
    public TripStatus Status { get; set; } = TripStatus.Planned;
    public TripExecutionState ExecutionState { get; set; } = TripExecutionState.Planned;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public double
        PlannedDistanceMeters
    { get; set; }
    public double PlannedDurationSeconds { get; set; }
    public double RouteCoveredMeters
    {
        get;
        set;
    }
    public double RouteRemainingMeters { get; set; }
    public double RouteProgressPercent { get; set; }
    public double
        DistanceToRouteMeters
    { get; set; }
    public bool IsOffRoute { get; set; }
    public double? CurrentLatitude { get; set; }
    public
        double? CurrentLongitude
    { get; set; }
    public double? CurrentSpeedKmh { get; set; }
    public double? CurrentBearing { get; set; }
    public DateTimeOffset? LastGpsAt { get; set; }
    public Guid? ActiveRouteId { get; set; }
    public string? TripNumber { get; set; }
    public decimal? BudgetAmount { get; set; }
    public string Currency { get; set; } = "EUR";
    public DateTimeOffset? PlannedStartAt { get; set; }
    public DateTimeOffset? PlannedArrivalAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum TripRouteStatus
{
    Active, Superseded, Cancelled
}

public sealed class TripRoute
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid TripId { get; set; }
    public long GraphVersion
    {
        get;
        set;
    }
    public TripRouteStatus Status { get; set; } = TripRouteStatus.Active;
    public double DistanceMeters { get; set; }
    public double DurationSeconds { get; set; }
    public DateTimeOffset? EstimatedArrival { get; set; }
    public string Engine { get; set; } = "PostGIS";
    public bool UsedFallback { get; set; }
    public int ExpandedStates { get; set; }
    public string GeometryJson { get; set; } = "{}";
    public string ManeuversJson { get; set; } = "[]";
    public string EdgeIdsJson { get; set; } = "[]";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ActivatedAt { get; set; }
}

public enum RouteDispatchStatus
{
    Pending, Sent, Accepted, Rejected, Started, Superseded, Cancelled, Expired
}

public sealed class RouteDispatch
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid TripId { get; set; }
    public Guid TripRouteId
    {
        get;
        set;
    }
    public Guid DriverId { get; set; }
    public Guid VehicleId { get; set; }
    public RouteDispatchStatus Status { get; set; } =
        RouteDispatchStatus.Pending;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public DateTimeOffset? RejectedAt
    {
        get; set;
    }
    public DateTimeOffset? StartedAt { get; set; }
    public string? RejectionReason { get; set; }
    public Guid? SentByUserId
    { get; set; }
}

public sealed class DeliveryConfirmation
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid TransportOrderId { get; set; }
    public Guid TripId
    {
        get; set;
    }
    public Guid StopId { get; set; }
    public Guid? DriverId { get; set; }
    public DateTimeOffset ConfirmedAt { get; set; } =
        DateTimeOffset.UtcNow;
    public string? RecipientName { get; set; }
    public string? SignatureReference { get; set; }
    public string? DocumentReference
    {
        get;
        set;
    }
    public string? Notes { get; set; }
}

public enum WaitingReason
{
    LoadingDelay, UnloadingDelay, BorderQueue, BorderInspection, Traffic, CustomerDelay, Documentation, VehicleIssue, Other
}

public sealed class WaitingEvent
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid TransportOrderId { get; set; }
    public Guid TripId { get; set; }
    public Guid? DriverId { get; set; }
    public Guid? VehicleId { get; set; }
    public Guid? StopId { get; set; }
    public WaitingReason Reason { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public int DurationMinutes { get; set; }
    public decimal CostAmount { get; set; }
    public string Currency { get; set; } = "EUR";
    public string? Notes { get; set; }
}

public enum BorderCrossingStatus
{
    Approaching, Queued, Inspection, Cleared, Rejected, Cancelled
}

public sealed class BorderCrossing
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? TransportOrderId { get; set; }
    public Guid? TripId { get; set; }
    public Guid? DriverId { get; set; }
    public Guid? VehicleId { get; set; }
    public string CountryFrom { get; set; } = "";
    public string CountryTo { get; set; } = "";
    public string BorderPoint { get; set; } = "";
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public DateTimeOffset? EnteredAt { get; set; }
    public
        DateTimeOffset? ClearedAt
    { get; set; }
    public int WaitingMinutes { get; set; }
    public bool Inspection { get; set; }
    public string?
        DocumentsJson
    { get; set; }
    public BorderCrossingStatus Status { get; set; } = BorderCrossingStatus.Approaching;
    public decimal CostAmount { get; set; }
    public string Currency { get; set; } = "EUR";
    public string? Notes { get; set; }
}

public sealed class RouteCountrySegment
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid TripRouteId { get; set; }
    public int Sequence { get; set; }
    public string CountryCode { get; set; } = "";
    public double DistanceMeters { get; set; }
    public double DurationSeconds { get; set; }
    public DateTimeOffset? EstimatedEntry { get; set; }
    public DateTimeOffset? EstimatedExit { get; set; }
    public Guid? BorderCrossingId { get; set; }
}
