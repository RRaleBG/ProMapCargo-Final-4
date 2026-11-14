using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services;

/// <summary>Vehicles of the company: list, details, new vehicle, driver and trailer assignment.</summary>
public interface IVehicleService
{
    Task<List<Vehicle>> VehiclesAsync(CancellationToken ct);

    Task<VehicleDetails?> VehicleDetailsAsync(Guid vehicleId, CancellationToken ct);

    Task<Vehicle> CreateVehicleAsync(VehicleInput input, CancellationToken ct);

    Task<Vehicle> UpdateVehicleAsync(Guid vehicleId, VehicleInput input, CancellationToken ct);

    Task<Vehicle> AssignVehicleAsync(Guid vehicleId, VehicleAssignmentInput input, CancellationToken ct);
}

/// <summary>Driver profiles: list, details, accounts without a profile, new driver.</summary>
public interface IDriverService
{
    Task<List<Driver>> DriversAsync(CancellationToken ct);

    Task<DriverDetails?> DriverDetailsAsync(Guid driverId, CancellationToken ct);

    Task<List<DriverAccountOption>> DriverAccountsWithoutProfileAsync(CancellationToken ct);

    Task<Driver> CreateDriverAsync(DriverInput input, CancellationToken ct);

    Task<Driver> UpdateDriverAsync(Guid driverId, DriverInput input, CancellationToken ct);
}

/// <summary>Transport orders with their stops; every order keeps its trip in step.</summary>
public interface IOrderService
{
    Task<List<TransportOrder>> OrdersAsync(CancellationToken ct);

    Task<TransportOrder> CreateOrderAsync(CreateTransportOrderRequest request, CancellationToken ct);

    Task<TransportOrder?> OrderAsync(Guid orderId, CancellationToken ct);

    Task<List<OrderOverview>> OrdersOverviewAsync(CancellationToken ct);

    Task<OrderDetails?> OrderDetailsAsync(Guid orderId, CancellationToken ct);

    Task<TransportOrder> UpdateOrderAsync(Guid orderId, CreateTransportOrderRequest request, CancellationToken ct);
}

/// <summary>Trips: list, details (a driver sees only his own), active route, dispatch to the driver.</summary>
public interface ITripService
{
    Task<List<Trip>> TripsAsync(CancellationToken ct);

    Task<TripDetails?> TripDetailsAsync(Guid tripId, CancellationToken ct);

    Task<TripRoute?> ActiveRouteAsync(Guid tripId, CancellationToken ct);

    Task<RouteDispatch?> DispatchAsync(Guid tripId, Guid routeId, CancellationToken ct);
}

/// <summary>Counters of the fleet home page.</summary>
public interface IFleetDashboardService
{
    Task<object> DashboardAsync(CancellationToken ct);
}
