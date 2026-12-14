using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Api.Controllers;

/// <summary>Transport orders with their stops (every order keeps its trip in step).</summary>
[ApiController]
[Route("api/business")]
public sealed class OrdersController(IOrderService orders, StopOrderService stopOrder) : BusinessControllerBase
{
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

    /// <summary>Quickest order of the form's stops (loading, waypoints, unloading kept in that order); saves nothing.</summary>
    [HttpPost("orders/stop-order")]
    [RequirePermission("orders.manage", "dispatch.manage")]
    [EnableRateLimiting("routing")]
    public Task<ActionResult> StopOrder([FromBody] StopOrderRequest request, CancellationToken ct)
        => Run(async () => Ok(await stopOrder.SuggestAsync(request, ct)));
}
