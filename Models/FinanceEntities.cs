namespace ProMapCargo.Api.Models;

// Trip costs and payments.

public enum TransportCostCategory
{
    Fuel, Toll, Border, Parking, Waiting, Ferry, Driver, Maintenance, Other, AdBlue, Food, Accommodation, Allowance, Payment
}

public enum TransportCostStatus
{
    Pending, Approved, Rejected, Paid
}

public enum TransportCostSource
{
    Manual, Automatic, Imported, Estimated
}

public sealed class TransportCost
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? TransportOrderId { get; set; }
    public Guid? TripId { get; set; }
    public TransportCostCategory Category { get; set; }
    public TransportCostSource Source { get; set; } = TransportCostSource.Manual;
    public string? ReferenceType { get; set; }
    public Guid? ReferenceId { get; set; }
    public decimal Quantity { get; set; }
    public string Unit { get; set; } = "unit";
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "EUR";
    public bool IsEstimated { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? Notes { get; set; }

    // "Novi trošak" form (Finansije).
    public TransportCostStatus Status { get; set; } = TransportCostStatus.Pending;
    public DateTimeOffset? IncurredAt { get; set; }
    public string? Location { get; set; }
    public string? CountryCode { get; set; }
    public string? PaymentMethod { get; set; }
    public string? CardLabel { get; set; }
    public int? OdometerKm { get; set; }
    public Guid? VehicleId { get; set; }
    public Guid? DriverId { get; set; }
    public Guid? ReceiptFileId { get; set; }
    public Guid? CreatedByUserId { get; set; }
    /// <summary>
    /// Id the phone gave the expense when it was entered: a second send of the same expense
    /// (the answer was lost on a weak signal) finds this row instead of adding a copy.
    /// </summary>
    public Guid? ClientId { get; set; }
}


// ---- Compliance (vehicle documents, maintenance log, trailer changes) ----
