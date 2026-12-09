using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Transport;

// Inputs and answers of the order and trip services.
public sealed record CreateTransportOrderRequest
{
    public string OrderNumber { get; init; } = "";
    public string CustomerName { get; init; } = "";

    // The order form sends enum names ("Normal", "Loading"); numbers are accepted too.
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public TransportOrderPriority Priority { get; init; } = TransportOrderPriority.Normal;
    public string? CargoDescription { get; init; }
    public decimal? CargoWeightTons { get; init; }
    public decimal? CargoVolumeM3 { get; init; }
    public int? Pallets { get; init; }
    public bool Hazmat { get; init; }

    // The driver brings the vehicle (and trailer) currently assigned to him on /vehicles.
    public Guid? DriverId { get; init; }
    public decimal? TransportPrice { get; init; }
    public decimal? DriverEarningPercent { get; init; }
    /// <summary>Legacy amount in the order currency; retained for older phone clients.</summary>
    public decimal? AdvanceAmount { get; init; }
    public decimal? AdvanceAmountEur { get; init; }
    public decimal? AdvanceAmountRsd { get; init; }
    public string? Currency { get; init; }
    public List<CreateTransportStopRequest> Stops { get; init; } = [];
}

public sealed record CreateTransportStopRequest
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public TransportStopType Type { get; init; }
    public string Name { get; init; } = "";
    public string? Address { get; init; }
    public string? City { get; init; }
    public string? CountryCode { get; init; }
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public DateTimeOffset? PlannedAt { get; init; }
    public int ServiceMinutes { get; init; }
    public string? Notes { get; init; }
}
public sealed record OrderOverview(
    TransportOrder Order,
    List<TransportStop> Stops,
    string? DriverName,
    string? VehicleRegistration,
    Guid? TripId,
    string? TripNumber,
    double? TripProgressPercent,
    // In the order's currency only (until 2026-12-06 every currency was added together).
    decimal CostsAmount,
    // Every currency apart: "EUR 120, RSD 5000" (new field 2026-12-06).
    IReadOnlyList<CurrencyTotal>? CostsByCurrency = null);

public sealed record CurrencyTotal(string Currency, decimal Amount);

public sealed record OrderDetails(TransportOrder Order, List<TransportStop> Stops);

public sealed record TripDetails(
    bool DriverView,
    TripDetailsSummary Trip,
    TripOrderDetails? Order,
    TripDriverDetails? Driver,
    TripVehicleDetails? Vehicle,
    TripDispatcherDetails? Dispatcher,
    TripFinancialDetails Financial,
    TripComplianceDetails Compliance,
    TripRouteInfo? Route);

public sealed record TripDetailsSummary(
    Guid Id,
    string? TripNumber,
    string Status,
    string ExecutionState,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? PlannedStartAt,
    DateTimeOffset? PlannedArrivalAt,
    double PlannedDistanceMeters,
    double PlannedDurationSeconds,
    double RouteCoveredMeters,
    double RouteRemainingMeters,
    double RouteProgressPercent,
    double DistanceToRouteMeters,
    bool IsOffRoute,
    double? CurrentLatitude,
    double? CurrentLongitude,
    double? CurrentSpeedKmh,
    DateTimeOffset? LastGpsAt,
    decimal? BudgetAmount,
    string Currency,
    decimal? RemainingBudget);

public sealed record TripOrderDetails(
    Guid Id,
    string OrderNumber,
    string CustomerName,
    string Status,
    string Priority,
    string? CargoDescription,
    decimal? CargoWeightTons,
    decimal? CargoVolumeM3,
    int? Pallets,
    bool Hazmat,
    string? Notes,
    List<TripStopDetails> Stops);

public sealed record TripStopDetails(
    Guid Id,
    int Sequence,
    string Type,
    string Status,
    string Name,
    string? Address,
    string? City,
    string? CountryCode,
    double Latitude,
    double Longitude,
    DateTimeOffset? PlannedAt,
    DateTimeOffset? ArrivedAt,
    DateTimeOffset? CompletedAt,
    int WaitingMinutes,
    int ServiceMinutes,
    string? Notes,
    TripStopProof? Proof = null);

/// <summary>The proof of delivery of a stop (phone: photos, signature, recipient); new field 2026-12-06.</summary>
public sealed record TripStopProof(string? RecipientName, DateTimeOffset ConfirmedAt, Guid? SignatureFileId, List<Guid> PhotoFileIds, string? Notes);

public sealed record TripDriverDetails(
    Guid Id,
    string FullName,
    string? EmployeeNumber,
    string? Phone,
    string? Email,
    string Status,
    string? LicenseNumber,
    string? LicenseCategories,
    Guid? CurrentVehicleId,
    DateTimeOffset? LastGpsAt,
    string? Notes,
    List<TripHistoryItem> TripHistory);

public sealed record TripVehicleDetails(
    Guid Id,
    string Registration,
    string? Name,
    string? Make,
    string? Model,
    string Type,
    string Status,
    string? FleetNumber,
    string? FuelCard,
    Guid? TrailerId,
    int? OdometerKm,
    decimal GrossWeightTons,
    decimal AxleLoadTons,
    decimal LengthMeters,
    decimal WidthMeters,
    decimal HeightMeters,
    int Axles,
    decimal MaxSpeedKmh,
    bool Hazmat,
    string? Notes,
    List<TripHistoryItem> TripHistory);

public sealed record TripHistoryItem(
    Guid Id,
    string? TripNumber,
    string Status,
    string ExecutionState,
    string? OrderNumber,
    string Route,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    double RouteProgressPercent);

public sealed record TripDispatcherDetails(Guid Id, string DisplayName, string? Email, string? PhoneNumber);

public sealed record TripFinancialDetails(
    string Currency,
    decimal? BudgetAmount,
    decimal SpentAmount,
    decimal AllowanceAmount,
    decimal PaidOutAmount,
    decimal DriverPaidAmount,
    decimal PendingAmount,
    List<TripCostDetails> Costs,
    decimal? TransportPrice,
    decimal? DriverEarningPercent,
    decimal? DriverEarningAmount,
    decimal? AdvanceAmount,
    decimal AdvanceSpentAmount,
    decimal? AdvanceBalance,
    decimal? AdvanceAmountEur,
    decimal AdvanceSpentAmountEur,
    decimal? AdvanceBalanceEur,
    decimal? AdvanceAmountRsd,
    decimal AdvanceSpentAmountRsd,
    decimal? AdvanceBalanceRsd,
    // Costs in another currency than the trip's: listed, not added to the totals.
    IReadOnlyList<CurrencyAmount> OtherCurrencies);

public sealed record TripCostDetails(
    Guid Id,
    string Category,
    string Status,
    string Source,
    decimal Amount,
    string Currency,
    decimal Quantity,
    string Unit,
    decimal UnitPrice,
    DateTimeOffset At,
    string? Location,
    string? CountryCode,
    string? PaymentMethod,
    string? CardLabel,
    int? OdometerKm,
    string? Notes,
    Guid? ReceiptFileId,
    Guid? CreatedByUserId);

public sealed record TripComplianceDetails(
    List<TripCountrySegmentDetails> CountrySegments,
    List<TripBorderCrossingDetails> BorderCrossings,
    List<TripWaitingEventDetails> WaitingEvents);

public sealed record TripCountrySegmentDetails(int Sequence, string CountryCode, double DistanceMeters, double DurationSeconds, DateTimeOffset? EstimatedEntry, DateTimeOffset? EstimatedExit);
public sealed record TripBorderCrossingDetails(Guid Id, string CountryFrom, string CountryTo, string BorderPoint, string Status, DateTimeOffset? EnteredAt, DateTimeOffset? ClearedAt, int WaitingMinutes, bool Inspection, decimal CostAmount, string Currency, string? Notes);
public sealed record TripWaitingEventDetails(Guid Id, string Reason, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, int DurationMinutes, decimal CostAmount, string Currency, string? Notes);
public sealed record TripRouteInfo(Guid Id, string Status, string Engine, bool UsedFallback, double DistanceMeters, double DurationSeconds, DateTimeOffset? EstimatedArrival, DateTimeOffset? ActivatedAt, DateTimeOffset CreatedAt);

/// <summary>The trips page, built on the server: counters per status and one row per trip with names joined.</summary>
public sealed record TripBoard(IReadOnlyDictionary<string, int> Counts, IReadOnlyList<TripRow> Rows);

public sealed record TripRow(
    Guid Id,
    string Number,
    string Status,
    string StatusLabel,
    string StatusCss,
    string StateLabel,
    bool OffRoute,
    string? OrderNumber,
    string? CustomerName,
    string? Driver,
    string? Vehicle,
    string Route,
    double ProgressPercent,
    double CoveredMeters,
    double RemainingMeters,
    double PlannedMeters,
    DateTimeOffset? From,
    DateTimeOffset? To,
    DateTimeOffset? LastGpsAt);