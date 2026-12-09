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
