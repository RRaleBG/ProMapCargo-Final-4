using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Finance;

/// <summary>One scope for the ledger, pending reviews and expense notifications.</summary>
public static class FinanceAccess
{
    public static bool IsStaff(ICurrentUserContext user) => user.IsAdministrator || user.IsInRole("Accountant")
        || user.IsInRole("Dispatcher") || user.Can("finance.manage") || user.Can("dispatch.manage");

    public static bool CanReview(ICurrentUserContext user) => user.IsAdministrator
        || user.IsInRole("Accountant") || user.IsInRole("Dispatcher");

    public static bool AssignedOnly(ICurrentUserContext user) => !user.IsAdministrator
        && !user.IsInRole("Accountant") && user.IsInRole("Dispatcher");

    public static IQueryable<TransportCost> Costs(ProMapCargoDbContext db, ICurrentUserContext user)
        => ScopeCosts(db.TransportCosts, db.Drivers, db.Trips, user);

    public static IQueryable<TransportCost> ScopeCosts(IQueryable<TransportCost> costs,
        IQueryable<Driver> allDrivers, IQueryable<Trip> trips, ICurrentUserContext user)
    {
        var query = costs.Where(x => x.CompanyId == user.CompanyId);
        var drivers = allDrivers.Where(x => x.CompanyId == user.CompanyId);
        if (AssignedOnly(user)) drivers = drivers.Where(x => x.DispatcherUserId == user.UserId);
        else if (IsStaff(user)) return query;
        else drivers = drivers.Where(x => x.UserId == user.UserId);
        var ids = drivers.Select(x => x.Id);
        return query.Where(x => (x.DriverId != null && ids.Contains(x.DriverId.Value))
            || (x.DriverId == null && trips.Any(t => t.CompanyId == user.CompanyId
                && t.DriverId != null && ids.Contains(t.DriverId.Value)
                && (x.TripId != null ? t.Id == x.TripId : t.TransportOrderId == x.TransportOrderId))));
    }
}
