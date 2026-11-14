using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Dispatch;

// IFleetDashboardService: Counters of the fleet home page.
public sealed class FleetDashboardService(ProMapCargoDbContext context, ICurrentUserContext currentUser, AuditWriter auditWriter)
    : CompanyScopedService(context, currentUser, auditWriter), IFleetDashboardService
{
    public async Task<object> DashboardAsync(CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("dispatch.manage", "trips.manage");

        var vehicles = await db.Vehicles.CountAsync(x => x.CompanyId == companyId, ct);

        var drivers = await db.Drivers.CountAsync(x => x.CompanyId == companyId, ct);           

        var orders = await db.TransportOrders.CountAsync(x => x.CompanyId == companyId, ct);

        var activeTrips = await db.Trips.CountAsync(x => x.CompanyId == companyId && x.Status == TripStatus.Active, ct);    


        return new
        {
            Vehicles = vehicles,
            Drivers = drivers,
            Orders = orders,
            ActiveTrips = activeTrips
        };
    }
}
