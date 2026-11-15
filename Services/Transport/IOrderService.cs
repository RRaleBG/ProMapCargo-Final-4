using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Transport;

/// <summary>Transport orders with their stops; every order keeps its trip in step.</summary>
public interface IOrderService
{
    Task<List<TransportOrder>> OrdersAsync(CancellationToken ct);

    Task<TransportOrder> CreateOrderAsync(CreateTransportOrderRequest request, CancellationToken ct);

    Task<TransportOrder?> OrderAsync(Guid orderId, CancellationToken ct);

    Task<List<OrderOverview>> OrdersOverviewAsync(CancellationToken ct);

    /// <summary>The Transportni nalozi page: counters and one row per order, labels and money resolved.</summary>
    Task<OrderBoard> OrderBoardAsync(CancellationToken ct);

    Task<OrderDetails?> OrderDetailsAsync(Guid orderId, CancellationToken ct);

    Task<TransportOrder> UpdateOrderAsync(Guid orderId, CreateTransportOrderRequest request, CancellationToken ct);
}
