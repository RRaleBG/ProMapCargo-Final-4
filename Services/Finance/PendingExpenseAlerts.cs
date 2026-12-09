using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Finance;

/// <summary>Pending expenses are live notifications of the original cost, never duplicate records.</summary>
public static class PendingExpenseAlerts
{
    public const string AlertType = "ExpensePending";

    public static OperationalAlert FromCost(TransportCost cost) => new()
    {
        Id = cost.Id,
        CompanyId = cost.CompanyId,
        Type = AlertType,
        Source = "Finance",
        Severity = "Warning",
        Status = "Open",
        CreatedAt = cost.CreatedAt,
        DriverId = cost.DriverId,
        VehicleId = cost.VehicleId,
        TripId = cost.TripId,
        Message = $"{CostLabels.Category(cost.Category.ToString())} · {DisplayFormat.Number(cost.Amount, 2, cost.Currency)}"
            + (string.IsNullOrWhiteSpace(cost.Location) ? "" : $" · {cost.Location}")
            + (string.IsNullOrWhiteSpace(cost.Notes) ? "" : $" · {cost.Notes}"),
    };
}
