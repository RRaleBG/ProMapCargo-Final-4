namespace ProMapCargo.Api.Models;

// Vehicles, drivers, documents and the vehicle log.

public enum DriverStatus
{
    Active, Inactive, OnLeave, Suspended
}

public sealed class Driver
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? UserId { get; set; }
    public Guid? DispatcherUserId { get; set; }
    public string FullName { get; set; } = "";
    public string? Phone { get; set; }
    public string? LicenseNumber { get; set; }
    public DriverStatus Status { get; set; } =
        DriverStatus.Active;
    public Guid? CurrentVehicleId { get; set; }
    public Guid? CurrentTripId { get; set; }
    public string? CurrentCountryCode
    {
        get; set;
    }
    public DateTimeOffset? LastGpsAt { get; set; }

    // "Novi vozač" form.
    public string? EmployeeNumber { get; set; }
    public string? Email { get; set; }
    public string? LicenseCategories { get; set; }
    public DateOnly? LicenseExpiry { get; set; }
    public DateOnly? Code95Expiry { get; set; }
    public DateOnly? AdrExpiry { get; set; }
    public string? TachographCardNumber { get; set; }
    public DateOnly? TachographCardExpiry { get; set; }
    public DateOnly? MedicalExpiry { get; set; }
    public DateOnly? HireDate { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum VehicleType
{
    Truck, Tractor, Trailer, Van, Bus, Car, Special
}

public enum FuelType
{
    Diesel, Petrol, LNG, CNG, Electric, Hybrid, Other
}

public enum VehicleStatus
{
    Active, Inactive, Maintenance, OutOfService
}

public sealed class Vehicle
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Registration { get; set; } = "";
    public string? VIN { get; set; }
    public string? Make { get; set; }
    public string? Model { get; set; }
    public int? Year
    {
        get; set;
    }
    public VehicleType Type { get; set; } = VehicleType.Tractor;
    public FuelType Fuel { get; set; } = FuelType.Diesel;
    public VehicleStatus Status { get; set; } = VehicleStatus.Active;
    public Guid? CurrentDriverId { get; set; }
    public Guid? CurrentTripId { get; set; }
    public decimal GrossWeightTons { get; set; } = 40;
    public decimal AxleLoadTons { get; set; } = 10;
    public decimal LengthMeters { get; set; } = 16.5m;
    public decimal WidthMeters { get; set; } = 2.55m;
    public decimal HeightMeters { get; set; } = 4m;
    public int Axles { get; set; } = 5;
    public decimal MaxSpeedKmh { get; set; } = 90;
    public bool Commercial { get; set; } = true;
    public bool Hazmat { get; set; }

    // "Novo vozilo" form.
    public string? Name { get; set; }
    public string? FleetNumber { get; set; }
    public DateOnly? RegistrationDate { get; set; }
    public DateOnly? RegistrationExpiry { get; set; }
    public string? RegistrationOffice { get; set; }
    public string? RegistrationDocument { get; set; }
    public string? Engine { get; set; }
    public int? EnginePowerKw { get; set; }
    public string? EmissionClass { get; set; }
    public decimal? EmptyWeightTons { get; set; }
    public string? Department { get; set; }
    public string? FuelCard { get; set; }
    public List<string> PaymentCards { get; set; } = [];
    public string? Notes { get; set; }
    public Guid? TrailerId { get; set;}
    // Polish SENT: number of the GPS locator registered in SENT-GEO (e.g. Z01-AB12CD-3) and a spare one.
    public string? SentGeoLocatorNumber { get; set; }
    public string? SentFailoverLocatorNumber { get; set; }
    public DateOnly? TechnicalInspectionExpiry { get; set; }
    public DateOnly? TirExpiry { get; set; }
    public DateOnly? EuroConfirmationExpiry { get; set; }
    public DateOnly? TachographCalibrationExpiry { get; set; }
    public int? OdometerKm { get; set; }
    // Regular service: every so many km and/or months after the last service entry (MaintenancePlan).
    public int? ServiceIntervalKm { get; set; }
    public int? ServiceIntervalMonths { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ComplianceDocument
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid VehicleId { get; set; }
    public string DocumentType { get; set; } = "";
    public string? Number { get; set; }
    public DateOnly? IssueDate { get; set; }
    public DateOnly ExpiryDate { get; set; }
    public string? Issuer { get; set; }
    public string? Note { get; set; }
    public Guid? FileId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
}

public enum VehicleLogKind
{
    ServiceMinor, ServiceMajor, Repair, Fault, Note
}

public enum VehicleLogStatus
{
    Open, Completed
}

public sealed class VehicleLogEntry
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid VehicleId { get; set; }
    public VehicleLogKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
    public int? OdometerKm { get; set; }
    public decimal? Cost { get; set; }
    public string Currency { get; set; } = "EUR";
    public VehicleLogStatus Status { get; set; } = VehicleLogStatus.Completed;
    public string Severity { get; set; } = "Info";
    public string? Workshop { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? CreatedByName { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class TrailerAssignment
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid VehicleId { get; set; }
    public Guid? TrailerId { get; set; }
    public DateTimeOffset AssignedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? AssignedByUserId { get; set; }
}

// ---- Moderation (change requests that need a recorded decision) ----
