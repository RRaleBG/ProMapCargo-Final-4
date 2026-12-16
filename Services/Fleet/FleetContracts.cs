using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Fleet;

// Inputs and answers of the vehicle and driver services.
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
    public IReadOnlyList<string>? PaymentCards { get; init; }
    public string? Notes { get; init; }
    public DateOnly? TechnicalInspectionExpiry { get; init;}
    public DateOnly? TirExpiry { get; init; }
    public DateOnly? EuroConfirmationExpiry { get; init; }
    public DateOnly? TachographCalibrationExpiry { get; init; }
    public int? OdometerKm { get; init; }
    public int? ServiceIntervalKm { get; init; }
    public int? ServiceIntervalMonths { get; init; }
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
    public Guid? DispatcherUserId { get; init; }
    public string? Notes { get; init; }
}

public sealed record VehicleAssignmentInput
{
    public Guid? DriverId { get; init; }
    public Guid? TrailerId { get; init; }
}

public sealed record DriverAccountOption(Guid Id, string DisplayName, string? Email, string? PhoneNumber);
public sealed record DispatcherAccountOption(Guid Id, string DisplayName);


public sealed record DriverDetails(Guid Id, string FullName, string? EmployeeNumber, string? Phone, string? Email, string Status, string? LicenseNumber, string? LicenseCategories, DateOnly? LicenseExpiry, DateOnly? Code95Expiry, DateOnly? AdrExpiry, string? TachographCardNumber, DateOnly? TachographCardExpiry, DateOnly? MedicalExpiry, DateOnly? HireDate, string? Address, string? Notes, string? CurrentCountryCode, DateTimeOffset? LastGpsAt, DriverVehicleSummary? Vehicle, IReadOnlyList<DriverTripSummary> Trips);
public sealed record DriverVehicleSummary(Guid Id, string Registration, string? Name, string? Make, string? Model, string Status, string? FleetNumber, string? FuelCard, int? OdometerKm);
public sealed record DriverTripSummary(Guid Id, string? TripNumber, string Status, string ExecutionState, string? OrderNumber, string? CustomerName, string? Route, DateTimeOffset? PlannedStartAt, DateTimeOffset? PlannedArrivalAt, DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt, double RouteProgressPercent, decimal? BudgetAmount, string Currency, decimal SpentAmount, decimal PendingAmount, IReadOnlyList<TripCostDetails> Costs);
public sealed record VehicleDetails(Guid Id, string Registration, string? Name, string? Make, string? Model, string? Vin, string Type, string Status, string? FleetNumber, string? EmissionClass, DateOnly? RegistrationExpiry, DateOnly? TechnicalInspectionExpiry, DateOnly? TachographCalibrationExpiry, DateOnly? TirExpiry, string? FuelCard, Guid? TrailerId, string? TrailerRegistration, int? OdometerKm, decimal GrossWeightTons, decimal AxleLoadTons, decimal LengthMeters, decimal WidthMeters, decimal HeightMeters, int Axles, decimal MaxSpeedKmh, int? Year, DateTimeOffset? LastGpsAt, string? Notes, VehicleDriverSummary? Driver, VehicleTripSummary? Trip, IReadOnlyList<VehicleComplianceDocumentSummary> Documents, IReadOnlyList<VehicleLogSummary> LogEntries, IReadOnlyList<VehicleTrailerAssignmentSummary> TrailerAssignments, IReadOnlyList<TripHistoryItem> TripHistory);
public sealed record VehicleDriverSummary(Guid Id, string FullName, string? Phone, string? Email, string Status);
public sealed record VehicleTripSummary(Guid Id, string? TripNumber, string Status, string ExecutionState, double RouteProgressPercent, DateTimeOffset? PlannedStartAt, DateTimeOffset? PlannedArrivalAt);
public sealed record VehicleComplianceDocumentSummary(Guid Id, string DocumentType, string? Number, DateOnly? IssueDate, DateOnly ExpiryDate, string? Issuer, string? Note, Guid? FileId);
public sealed record VehicleLogSummary(Guid Id, string Kind, string Title, string? Description, DateTimeOffset OccurredAt, int? OdometerKm, decimal? Cost, string Currency, string Status, string Severity, string? Workshop, DateTimeOffset? ResolvedAt, string? CreatedByName);
public sealed record VehicleTrailerAssignmentSummary(Guid Id, Guid? TrailerId, DateTimeOffset AssignedAt);

/// <summary>Fuel of a vehicle from its iTrack samples (vehicle details, "Gorivo").</summary>
public sealed record VehicleFuelOverview(decimal? CurrentLiters, DateTimeOffset LastAt, FuelSummary Week, FuelSummary Month);
