using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Fleet;

/// <summary>Vehicles of the company: list, details, new vehicle, driver and trailer assignment.</summary>
public interface IVehicleService
{
    Task<List<Vehicle>> VehiclesAsync(CancellationToken ct);

    /// <summary>Everything the vehicles page shows, as it is now.</summary>
    Task<VehicleBoard> VehicleBoardAsync(CancellationToken ct);

    Task<VehicleDetails?> VehicleDetailsAsync(Guid vehicleId, CancellationToken ct);

    /// <summary>Fuel from iTrack: level now, the last 7 and 30 days (consumption, refuels, drops).</summary>
    Task<VehicleFuelOverview?> VehicleFuelAsync(Guid vehicleId, CancellationToken ct);

    /// <summary>The next regular service (km / months after the last service entry), null without an interval.</summary>
    Task<ServiceDue?> VehicleServiceDueAsync(Guid vehicleId, CancellationToken ct);

    Task<Vehicle> CreateVehicleAsync(VehicleInput input, CancellationToken ct);

    Task<Vehicle> UpdateVehicleAsync(Guid vehicleId, VehicleInput input, CancellationToken ct);

    Task<Vehicle> AssignVehicleAsync(Guid vehicleId, VehicleAssignmentInput input, CancellationToken ct);
}
