using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Fleet;

/// <summary>Driver profiles: list, details, accounts without a profile, new driver.</summary>
public interface IDriverService
{
    Task<List<Driver>> DriversAsync(CancellationToken ct);

    /// <summary>The drivers page: counters and every driver with vehicle, trip, phone state and documents.</summary>
    Task<DriverBoard> DriverBoardAsync(CancellationToken ct);

    Task<DriverDetails?> DriverDetailsAsync(Guid driverId, CancellationToken ct);

    Task<List<DriverAccountOption>> DriverAccountsWithoutProfileAsync(CancellationToken ct);

    Task<List<DispatcherAccountOption>> DispatchersAsync(CancellationToken ct);

    Task<Driver> CreateDriverAsync(DriverInput input, CancellationToken ct);

    Task<Driver> UpdateDriverAsync(Guid driverId, DriverInput input, CancellationToken ct);
}
