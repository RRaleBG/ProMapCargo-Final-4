using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Orders;

/// <summary>
/// Transportni nalozi: the server renders the counters, the filters' choices, the table and the
/// chosen order's panel (OrderService.OrderBoardAsync). The page script only filters and pages
/// the rows and asks for the panel of another order (handler Panel); an order is written in
/// the form /orders/new, over the JSON API.
/// </summary>
public sealed class IndexModel(IOrderService orders) : PageModel
{
    public OrderBoard Board { get; private set; } = null!;

    public OrderRow? Selected { get; private set; }

    public async Task OnGetAsync(Guid? order, CancellationToken ct)
    {
        Board = await orders.OrderBoardAsync(ct);
        Selected = Board.Rows.FirstOrDefault(x => x.Id == order) ?? Board.Rows.FirstOrDefault();
    }

    public async Task<IActionResult> OnGetPanelAsync(Guid id, CancellationToken ct)
    {
        var board = await orders.OrderBoardAsync(ct);
        var row = board.Rows.FirstOrDefault(x => x.Id == id);
        return row is null ? NotFound() : Partial("_OrderPanel", row);
    }
}
