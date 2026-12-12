using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Tests;

/// <summary>The rule of the driver's cash advance: money in EUR or RSD, never in the order's currency.</summary>
public sealed class OrderAdvancesTests
{
    [Theory]
    [InlineData("EUR", 300, 300d, null)]
    [InlineData("RSD", 300, null, 300d)]
    [InlineData("eur", 300, 300d, null)]
    [InlineData(null, 300, 300d, null)]
    // xUnit turns an int literal into double? but not into decimal?: amounts come in as double?.
    public void Legacy_amount_is_read_in_the_order_currency_of_eur_or_rsd(string? currency, decimal legacy, double? expectedEur, double? expectedRsd)
    {
        var (eur, rsd) = OrderAdvances.Resolve(currency, legacy, null, null);

        Assert.Equal((decimal?)expectedEur, eur);
        Assert.Equal((decimal?)expectedRsd, rsd);
    }

    [Fact]
    public void Legacy_amount_on_another_currency_is_refused_instead_of_relabelled()
    {
        var error = Assert.Throws<ArgumentException>(() => OrderAdvances.Resolve("BAM", 500m, null, null));

        Assert.Equal(OrderAdvances.CurrencyRule, error.Message);
    }

    [Fact]
    public void Explicit_eur_and_rsd_amounts_win_and_may_both_be_entered()
    {
        var (eur, rsd) = OrderAdvances.Resolve("BAM", 999m, 250m, 15000m);

        Assert.Equal(250m, eur);
        Assert.Equal(15000m, rsd);
    }

    [Fact]
    public void No_amount_means_no_advance()
    {
        var (eur, rsd) = OrderAdvances.Resolve("EUR", null, null, null);

        Assert.Null(eur);
        Assert.Null(rsd);
    }

    [Theory]
    [InlineData("EUR", true)]
    [InlineData("rsd", true)]
    [InlineData("BAM", false)]
    [InlineData("CHF", false)]
    [InlineData(null, true)]
    public void Only_eur_and_rsd_orders_have_an_advance_in_their_own_currency(string? currency, bool expected)
        => Assert.Equal(expected, OrderAdvances.InOrderCurrency(currency));

    [Theory]
    [InlineData("BAM", 100, 200, null)]
    [InlineData("CHF", 100, 200, null)]
    [InlineData("EUR", 100, 200, 100d)]
    [InlineData("RSD", 100, 200, 200d)]
    public void Order_legacy_property_exists_only_in_eur_or_rsd(string currency, decimal eur, decimal rsd, double? expected)
    {
        var order = new TransportOrder { Currency = currency, AdvanceAmountEur = eur, AdvanceAmountRsd = rsd };

        Assert.Equal((decimal?)expected, order.AdvanceAmount);
    }
}
