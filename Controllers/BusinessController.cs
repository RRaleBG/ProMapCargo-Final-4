using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Controllers;

[ApiController]
[Route("api/business")]
public sealed class BusinessController(
    IVehicleService vehicles,
    IDriverService drivers,
    IOrderService orders,
    ITripService trips,
    IFleetDashboardService dashboard) : ControllerBase
{
    [HttpGet("dashboard")]
    public async Task<ActionResult<object>> Dashboard(CancellationToken ct)
    {
        try
        {
            return Ok(await dashboard.DashboardAsync(ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Ok(new { }); // Return empty object instead of no content
        }
    }

    [HttpGet("vehicles")]
    public async Task<ActionResult<List<Vehicle>>> Vehicles(CancellationToken ct)
    {
        try
        {
            return Ok(await vehicles.VehiclesAsync(ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Ok(new List<Vehicle>()); // Return empty list instead of no content
        }
    }

    [HttpGet("drivers")]
    public async Task<ActionResult<List<Driver>>> Drivers(CancellationToken ct)
    {
        try
        {
            return Ok(await drivers.DriversAsync(ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Ok(new List<Driver>()); // Return empty list instead of no content
        }
    }

    [HttpGet("drivers/{driverId:guid}/details")]
    public async Task<ActionResult<DriverDetails>> DriverDetails(Guid driverId, CancellationToken ct)
    {
        try
        {
            return await drivers.DriverDetailsAsync(driverId, ct) is { } details ? Ok(details) : NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpGet("orders")]
    public async Task<ActionResult<List<TransportOrder>>> Orders(CancellationToken ct)
    {
        try
        {
            return Ok(await orders.OrdersAsync(ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Ok(new List<TransportOrder>()); // Return empty list instead of no content
        }
    }



    [HttpGet("orders/{orderId:guid}")]
    public async Task<ActionResult<TransportOrder>> Order(Guid orderId, CancellationToken ct)
    {
        try
        {
            var order = await orders.OrderAsync(orderId, ct);

            return order is null ? NotFound() : Ok(order);
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }


    [HttpPost("orders")]
    public async Task<ActionResult<TransportOrder>> CreateOrder( [FromBody] CreateTransportOrderRequest request,  CancellationToken ct)
    {
        try
        {
            var order =  await orders.CreateOrderAsync(request, ct);

            return CreatedAtAction(
                nameof(Order),
                new
                {
                    orderId = order.Id
                },
                order);
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(
                new
                {
                    code = "ValidationError",
                    message = ex.Message
                });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(
                new
                {
                    code = "OrderConflict",
                    message = ex.Message
                });
        }
    }


    [HttpGet("orders/overview")]
    public async Task<ActionResult<List<OrderOverview>>> OrdersOverview(CancellationToken ct)
    {
        try
        {
            return Ok(await orders.OrdersOverviewAsync(ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpGet("orders/{orderId:guid}/details")]
    public async Task<ActionResult<OrderDetails>> OrderDetails(Guid orderId, CancellationToken ct)
    {
        try
        {
            return await orders.OrderDetailsAsync(orderId, ct) is { } details ? Ok(details) : NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpPut("orders/{orderId:guid}")]
    public Task<ActionResult> UpdateOrder(Guid orderId, [FromBody] CreateTransportOrderRequest request, CancellationToken ct)
        => Run(async () => Ok(await orders.UpdateOrderAsync(orderId, request, ct)));

    [HttpPost("vehicles")]
    public Task<ActionResult> CreateVehicle([FromBody] VehicleInput input, CancellationToken ct)
        => Run(async () => Ok(await vehicles.CreateVehicleAsync(input, ct)));

    [HttpPut("vehicles/{vehicleId:guid}")]
    public Task<ActionResult> UpdateVehicle(Guid vehicleId, [FromBody] VehicleInput input, CancellationToken ct)
        => Run(async () => Ok(await vehicles.UpdateVehicleAsync(vehicleId, input, ct)));

    [HttpPost("drivers")]
    public Task<ActionResult> CreateDriver([FromBody] DriverInput input, CancellationToken ct)
        => Run(async () => Ok(await drivers.CreateDriverAsync(input, ct)));

    [HttpPut("drivers/{driverId:guid}")]
    public Task<ActionResult> UpdateDriver(Guid driverId, [FromBody] DriverInput input, CancellationToken ct)
        => Run(async () => Ok(await drivers.UpdateDriverAsync(driverId, input, ct)));

    // Driver-role accounts without a driver profile ("Novi vozač" builds the profile from one).
    [HttpGet("drivers/accounts")]
    public Task<ActionResult> DriverAccounts(CancellationToken ct)
        => Run(async () => Ok(await drivers.DriverAccountsWithoutProfileAsync(ct)));

    // The only place where a driver and a trailer are put on a vehicle.
    [HttpPut("vehicles/{vehicleId:guid}/assignment")]
    public Task<ActionResult> AssignVehicle(Guid vehicleId, [FromBody] VehicleAssignmentInput input, CancellationToken ct)
        => Run(async () => Ok(await vehicles.AssignVehicleAsync(vehicleId, input, ct)));

    // Same error shape as CreateOrder: 401 without a company, 400 invalid input, 404, 409 duplicate.
    private async Task<ActionResult> Run(Func<Task<ActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { code = "ValidationError", message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { code = "NotFound", message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { code = "Conflict", message = ex.Message });
        }
    }

    [HttpGet("trips")]
    public async Task<ActionResult<List<Trip>>> Trips(CancellationToken ct)
    {
        try
        {
            return Ok(await trips.TripsAsync(ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Ok(new List<Trip>()); // Return empty list instead of no content
        }
    }

    [HttpGet("vehicles/{vehicleId:guid}/details")]
    public async Task<ActionResult<VehicleDetails>> VehicleDetails(Guid vehicleId, CancellationToken ct)
    {
        try
        {
            return await vehicles.VehicleDetailsAsync(vehicleId, ct) is { } details ? Ok(details) : NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpGet("trips/{tripId:guid}/details")]
    public async Task<ActionResult<TripDetails>> TripDetails(Guid tripId, CancellationToken ct)
    {
        try
        {
            return await trips.TripDetailsAsync(tripId, ct) is { } details ? Ok(details) : NotFound();
        }
        catch (UnauthorizedAccessException)
        {
            return Unauthorized();
        }
    }

    [HttpGet("trips/{tripId}/route")]
    public async Task<ActionResult<TripRoute>> ActiveRoute(Guid tripId, CancellationToken ct)
    {
        try
        {
            return Ok(await trips.ActiveRouteAsync(tripId, ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Ok((TripRoute?)null); // Return null object instead of no content
        }
    }

    [HttpPost("trips/{tripId}/route/dispatch")]
    public async Task<ActionResult<RouteDispatch>> Dispatch(Guid tripId, [FromBody] DispatchRequest request, CancellationToken ct)
    {
        try
        {
            return Ok(await trips.DispatchAsync(tripId, request.RouteId, ct));
        }
        catch (UnauthorizedAccessException)
        {
            return Ok((RouteDispatch?)null); // Return null object instead of no content
        }
    }
}

public sealed record DispatchRequest(Guid RouteId);
