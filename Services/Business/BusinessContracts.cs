using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services;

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
    public decimal? AdvanceAmount { get; init; }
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
    decimal CostsAmount);

public sealed record OrderDetails(TransportOrder Order, List<TransportStop> Stops);

public sealed record VehicleInput
{
    public string? Name { get; init; }
    public string? Registration { get; init; }
    public string? FleetNumber { get; init; }
    public string? Vin { get; init; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public VehicleType? Type { get; init; }
    public string? Make { get; init; }
    public string? Model { get; init; }
    public int? Year { get; init; }
    public DateOnly? RegistrationDate { get; init; }
    public DateOnly? RegistrationExpiry { get; init; }
    public string? RegistrationOffice { get; init; }
    public string? RegistrationDocument { get; init; }
    public string? Engine { get; init; }
    public int? EnginePowerKw { get; init; }
    public string? EmissionClass { get; init; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public FuelType? Fuel { get; init; }
    public decimal? GrossWeightTons { get; init; }
    public decimal? EmptyWeightTons { get; init; }
    public decimal? HeightMeters { get; init; }
    public decimal? WidthMeters { get; init; }
    public decimal? LengthMeters { get; init; }
    public decimal? AxleLoadTons { get; init; }
    public int? Axles { get; init; }
    public decimal? MaxSpeedKmh { get; init; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public VehicleStatus? Status { get; init; }
    public string? Department { get; init; }
    public string? FuelCard { get; init; }
    public string? Notes { get; init; }
    public DateOnly? TechnicalInspectionExpiry { get; init; }
    public DateOnly? TirExpiry { get; init; }
    public DateOnly? EuroConfirmationExpiry { get; init; }
    public DateOnly? TachographCalibrationExpiry { get; init; }
    public int? OdometerKm { get; init; }
    public bool Hazmat { get; init; }
}

public sealed record DriverInput
{
    public string? FullName { get; init; }
    public string? EmployeeNumber { get; init; }
    public string? Phone { get; init; }
    public string? Email { get; init; }
    public string? Address { get; init; }
    public string? LicenseNumber { get; init; }
    public string? LicenseCategories { get; init; }
    public DateOnly? LicenseExpiry { get; init; }
    public DateOnly? Code95Expiry { get; init; }
    public DateOnly? AdrExpiry { get; init; }
    public string? TachographCardNumber { get; init; }
    public DateOnly? TachographCardExpiry { get; init; }
    public DateOnly? MedicalExpiry { get; init; }
    public DateOnly? HireDate { get; init; }
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public DriverStatus? Status { get; init; }

    // Account the profile belongs to; its name and e-mail are used instead of FullName/Email.
    public Guid? UserId { get; init; }
    public string? Notes { get; init; }
}

public sealed record VehicleAssignmentInput
{
    public Guid? DriverId { get; init; }
    public Guid? TrailerId { get; init; }
}

public sealed record DriverAccountOption(Guid Id, string DisplayName, string? Email, string? PhoneNumber);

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
    string? Notes);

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
public sealed record DriverDetails(Guid Id, string FullName, string? EmployeeNumber, string? Phone, string? Email, string Status, string? LicenseNumber, string? LicenseCategories, DateOnly? LicenseExpiry, DateOnly? Code95Expiry, DateOnly? AdrExpiry, string? TachographCardNumber, DateOnly? TachographCardExpiry, DateOnly? MedicalExpiry, DateOnly? HireDate, string? Address, string? Notes, string? CurrentCountryCode, DateTimeOffset? LastGpsAt, DriverVehicleSummary? Vehicle, IReadOnlyList<DriverTripSummary> Trips);
public sealed record DriverVehicleSummary(Guid Id, string Registration, string? Name, string? Make, string? Model, string Status, string? FleetNumber, string? FuelCard, int? OdometerKm);
public sealed record DriverTripSummary(Guid Id, string? TripNumber, string Status, string ExecutionState, string? OrderNumber, string? CustomerName, string? Route, DateTimeOffset? PlannedStartAt, DateTimeOffset? PlannedArrivalAt, DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt, double RouteProgressPercent, decimal? BudgetAmount, string Currency, decimal SpentAmount, decimal PendingAmount, IReadOnlyList<TripCostDetails> Costs);
public sealed record VehicleDetails(Guid Id, string Registration, string? Name, string? Make, string? Model, string? Vin, string Type, string Status, string? FleetNumber, string? EmissionClass, DateOnly? RegistrationExpiry, DateOnly? TechnicalInspectionExpiry, DateOnly? TachographCalibrationExpiry, DateOnly? TirExpiry, string? FuelCard, Guid? TrailerId, string? TrailerRegistration, int? OdometerKm, decimal GrossWeightTons, decimal AxleLoadTons, decimal LengthMeters, decimal WidthMeters, decimal HeightMeters, int Axles, decimal MaxSpeedKmh, int? Year, DateTimeOffset? LastGpsAt, string? Notes, VehicleDriverSummary? Driver, VehicleTripSummary? Trip, IReadOnlyList<VehicleComplianceDocumentSummary> Documents, IReadOnlyList<VehicleLogSummary> LogEntries, IReadOnlyList<VehicleTrailerAssignmentSummary> TrailerAssignments, IReadOnlyList<TripHistoryItem> TripHistory);
public sealed record VehicleDriverSummary(Guid Id, string FullName, string? Phone, string? Email, string Status);
public sealed record VehicleTripSummary(Guid Id, string? TripNumber, string Status, string ExecutionState, double RouteProgressPercent, DateTimeOffset? PlannedStartAt, DateTimeOffset? PlannedArrivalAt);
public sealed record VehicleComplianceDocumentSummary(Guid Id, string DocumentType, string? Number, DateOnly? IssueDate, DateOnly ExpiryDate, string? Issuer, string? Note, Guid? FileId);
public sealed record VehicleLogSummary(Guid Id, string Kind, string Title, string? Description, DateTimeOffset OccurredAt, int? OdometerKm, decimal? Cost, string Currency, string Status, string Severity, string? Workshop, DateTimeOffset? ResolvedAt, string? CreatedByName);
public sealed record VehicleTrailerAssignmentSummary(Guid Id, Guid? TrailerId, DateTimeOffset AssignedAt);
