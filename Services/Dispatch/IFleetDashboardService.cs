using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Dispatch;

/// <summary>Counters of the fleet home page.</summary>
public interface IFleetDashboardService
{
    Task<object> DashboardAsync(CancellationToken ct);
}
