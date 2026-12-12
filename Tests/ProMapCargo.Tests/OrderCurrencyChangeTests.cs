using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Tests;

/// <summary>Changing the currency of an order that already holds money is refused (no exchange rates).</summary>
public sealed class OrderCurrencyChangeTests
{
    private static TransportOrder Empty() => new() { Currency = "EUR" };

    [Fact]
    public void An_order_without_any_amount_may_change_currency()
        => Assert.True(OrderCurrencyChange.CanChange(Empty(), null, hasCosts: false, hasInvoice: false));

    [Fact]
    public void A_transport_price_blocks_the_change()
    {
        var order = Empty();
        order.TransportPrice = 1000m;

        Assert.False(OrderCurrencyChange.CanChange(order, null, false, false));
    }

    [Fact]
    public void A_drivers_share_blocks_the_change()
    {
        var order = Empty();
        order.DriverEarningPercent = 15m;

        Assert.False(OrderCurrencyChange.CanChange(order, null, false, false));
    }

    [Theory]
    [InlineData(250d, null)]
    [InlineData(null, 15000d)]
    [InlineData(250d, 15000d)]
    public void An_advance_blocks_the_change(double? eur, double? rsd)
    {
        var order = Empty();
        order.AdvanceAmountEur = (decimal?)eur;
        order.AdvanceAmountRsd = (decimal?)rsd;

        Assert.False(OrderCurrencyChange.CanChange(order, null, false, false));
    }

    [Fact]
    public void A_trip_budget_blocks_the_change()
    {
        var trip = new Trip { BudgetAmount = 800m };

        Assert.False(OrderCurrencyChange.CanChange(Empty(), trip, false, false));
    }

    [Fact]
    public void Costs_block_the_change()
        => Assert.False(OrderCurrencyChange.CanChange(Empty(), null, hasCosts: true, hasInvoice: false));

    [Fact]
    public void An_invoice_blocks_the_change()
        => Assert.False(OrderCurrencyChange.CanChange(Empty(), null, hasCosts: false, hasInvoice: true));
}
