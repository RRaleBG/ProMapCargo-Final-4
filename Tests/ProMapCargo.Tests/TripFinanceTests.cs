using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Tests;

public sealed class TripFinanceTests
{
    [Fact]
    public void Advance_balances_are_calculated_separately_and_ignore_company_card_and_rejected_costs()
    {
        var order = new TransportOrder
        {
            Id = Guid.NewGuid(),
            Currency = "EUR",
            AdvanceAmountEur = 250m,
            AdvanceAmountRsd = 15000m,
        };
        var trip = new Trip { Id = Guid.NewGuid(), TransportOrderId = order.Id, Currency = "EUR" };
        var costs = new[]
        {
            Cost("EUR", 60m, "cash", TransportCostStatus.Approved),
            Cost("RSD", 4000m, "driver-card", TransportCostStatus.Approved),
            Cost("RSD", 5000m, "company-card", TransportCostStatus.Approved),
            Cost("RSD", 2000m, "cash", TransportCostStatus.Rejected),
        };

        var result = TripFinance.Calculate(trip, order, costs);

        Assert.Equal(250m, result.AdvanceAmount);
        Assert.Equal(60m, result.AdvanceSpentAmountEur);
        Assert.Equal(190m, result.AdvanceBalanceEur);
        Assert.Equal(15000m, result.AdvanceAmountRsd);
        Assert.Equal(4000m, result.AdvanceSpentAmountRsd);
        Assert.Equal(11000m, result.AdvanceBalanceRsd);
        Assert.Equal(190m, result.AdvanceBalance);
    }

    [Fact]
    public void Trip_in_another_currency_never_settles_its_advances_against_its_own_money()
    {
        // A BAM trip may carry EUR and RSD advances, but it has no advance in BAM itself: the
        // legacy trio stays empty and the EUR/RSD balances count only EUR and RSD expenses.
        var order = new TransportOrder
        {
            Id = Guid.NewGuid(),
            Currency = "BAM",
            AdvanceAmountEur = 250m,
            AdvanceAmountRsd = 15000m,
        };
        var trip = new Trip { Id = Guid.NewGuid(), TransportOrderId = order.Id, Currency = "BAM" };
        var costs = new[]
        {
            Cost("BAM", 400m, "cash", TransportCostStatus.Approved),
            Cost("EUR", 60m, "cash", TransportCostStatus.Approved),
            Cost("RSD", 4000m, "driver-card", TransportCostStatus.Approved),
        };

        var result = TripFinance.Calculate(trip, order, costs);

        Assert.Null(result.AdvanceAmount);
        Assert.Equal(0m, result.AdvanceSpentAmount);
        Assert.Null(result.AdvanceBalance);

        Assert.Equal(60m, result.AdvanceSpentAmountEur);
        Assert.Equal(190m, result.AdvanceBalanceEur);
        Assert.Equal(4000m, result.AdvanceSpentAmountRsd);
        Assert.Equal(11000m, result.AdvanceBalanceRsd);

        // The BAM money of the trip is still its own spending and what the driver paid.
        Assert.Equal(400m, result.SpentAmount);
        Assert.Equal(400m, result.DriverPaidAmount);
    }

    private static TransportCost Cost(string currency, decimal amount, string paymentMethod, TransportCostStatus status) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = Guid.NewGuid(),
        Currency = currency,
        Amount = amount,
        Category = TransportCostCategory.Fuel,
        PaymentMethod = paymentMethod,
        Status = status,
    };
}
