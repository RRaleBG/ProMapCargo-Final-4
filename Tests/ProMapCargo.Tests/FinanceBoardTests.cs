using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Finance;

namespace ProMapCargo.Tests;

/// <summary>The Finansije board: totals stay apart per currency and every row carries its labels.</summary>
public class FinanceBoardTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 11, 15, 12, 0, 0, TimeSpan.Zero);

    private readonly Driver driver = new() { Id = Guid.NewGuid(), CompanyId = Company, FullName = "Petar Petrović", EmployeeNumber = "DRV-0001" };
    private readonly Vehicle truck = new() { Id = Guid.NewGuid(), CompanyId = Company, Registration = "BG 123-AA", FuelCard = "DKV 7001 2345 6789" };
    private readonly Trip trip;

    public FinanceBoardTests()
    {
        trip = new Trip
        {
            Id = Guid.NewGuid(), CompanyId = Company, TransportOrderId = Guid.NewGuid(), DriverId = driver.Id, VehicleId = truck.Id,
            Status = TripStatus.Active, TripNumber = "7", BudgetAmount = 1000m, Currency = "EUR",
        };
    }

    private TransportCost Cost(TransportCostCategory category, decimal amount, string currency, TransportCostStatus status,
        string? payment = "company-card", decimal quantity = 1, bool onTrip = true) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, Category = category, Amount = amount, Currency = currency, Status = status,
        PaymentMethod = payment, Quantity = quantity, UnitPrice = amount / quantity, TripId = onTrip ? trip.Id : null,
        DriverId = driver.Id, VehicleId = truck.Id, IncurredAt = Now.AddDays(-1),
    };

    private FinanceBoard Build(params TransportCost[] costs) => FinanceBoardBuilder.Build(
        new FinanceData([driver], [truck], [trip], [], [.. costs], [], null, driver, false, true), Now);

    [Fact]
    public void Trip_totals_do_not_include_other_trips_or_unassigned_expenses()
    {
        var own = Cost(TransportCostCategory.Fuel, 50m, "EUR", TransportCostStatus.Approved, quantity: 25);
        var other = Cost(TransportCostCategory.Fuel, 900m, "EUR", TransportCostStatus.Approved, quantity: 450);
        other.TripId = Guid.NewGuid();
        // Even a stale order reference must not override the explicit trip.
        other.TransportOrderId = trip.TransportOrderId;
        var unassigned = Cost(TransportCostCategory.Fuel, 100m, "EUR", TransportCostStatus.Approved, onTrip: false);

        var board = Build(own, other, unassigned);

        Assert.Equal(3, board.Rows.Count);
        Assert.Equal(50m, board.ActiveTrip!.Spent.In("EUR"));
        Assert.Equal(950m, board.ActiveTrip.Remaining!.Amount);
        Assert.Equal(1, board.Kpi.TripCostCount);
        Assert.Equal(25m, board.FuelCard!.Liters);
        Assert.Single(board.FuelCard.Transactions);
    }

    [Fact]
    public void Order_expenses_and_expenses_from_another_driver_stay_with_their_trip()
    {
        var orderCost = Cost(TransportCostCategory.Toll, 30m, "EUR", TransportCostStatus.Approved, onTrip: false);
        orderCost.TransportOrderId = trip.TransportOrderId;
        var fuel = Cost(TransportCostCategory.Fuel, 70m, "EUR", TransportCostStatus.Approved, quantity: 35);
        fuel.DriverId = Guid.NewGuid();
        var otherOrder = Cost(TransportCostCategory.Toll, 400m, "EUR", TransportCostStatus.Approved, onTrip: false);
        otherOrder.TransportOrderId = Guid.NewGuid();

        var board = Build(orderCost, fuel, otherOrder);

        Assert.Equal(100m, board.Kpi.TripCosts.In("EUR"));
        Assert.Equal(2, board.Kpi.TripCostCount);
        Assert.Equal(70m, board.ActiveTrip!.Fuel.In("EUR"));
        Assert.Equal(35m, board.FuelCard!.Liters);
    }

    [Fact]
    public void Dispatch_summary_does_not_present_one_drivers_trip_as_the_company_trip()
    {
        var cost = Cost(TransportCostCategory.Fuel, 70m, "EUR", TransportCostStatus.Pending);
        var board = FinanceBoardBuilder.Build(
            new FinanceData([driver], [truck], [trip], [], [cost], [], null, driver, true, true), Now);

        Assert.Null(board.Driver);
        Assert.Null(board.ActiveTrip);
        Assert.Null(board.PreviousTrip);
        Assert.Null(board.FuelCard);
        Assert.Single(board.Rows);
        Assert.Equal(70m, board.Kpi.PendingAmount.In("EUR"));
        Assert.DoesNotContain(board.TripOptions, option => option.Selected);
    }

    [Fact]
    public void Selected_driver_ledger_contains_costs_linked_through_the_trip_and_all_details()
    {
        var cost = Cost(TransportCostCategory.Fuel, 42m, "EUR", TransportCostStatus.Pending, quantity: 20);
        cost.DriverId = null;
        cost.Notes = "Račun sa pumpe";
        cost.OdometerKm = 123456;
        cost.CountryCode = "RS";
        var board = Build(cost);
        var row = Assert.Single(board.Rows);
        Assert.Equal(driver.Id, row.DriverId);
        Assert.Equal(trip.Id, row.TripId);
        Assert.Equal(cost.Notes, row.Notes);
        Assert.Equal(123456, row.OdometerKm);
        Assert.Equal("RS", row.CountryCode);
        Assert.Equal(42m, board.DriverSummaries.Single().Pending.In("EUR"));
        Assert.Single(board.DriverOptions);
    }

    [Fact]
    public void Totals_are_kept_apart_per_currency()
    {
        var board = Build(
            Cost(TransportCostCategory.Fuel, 250m, "EUR", TransportCostStatus.Approved, "fuel-card", 200),
            Cost(TransportCostCategory.Toll, 34000m, "RSD", TransportCostStatus.Approved),
            Cost(TransportCostCategory.Parking, 1000m, "EUR", TransportCostStatus.Pending),
            Cost(TransportCostCategory.Toll, 6000m, "RSD", TransportCostStatus.Pending),
            Cost(TransportCostCategory.Food, 99m, "EUR", TransportCostStatus.Rejected));

        Assert.Equal(5, board.Rows.Count);
        // A rejected cost is in the ledger, in no total.
        Assert.Equal("1.250,00 EUR · 40.000,00 RSD", board.Kpi.TripCosts.Text);
        Assert.Equal("1.000,00 EUR · 6.000,00 RSD", board.Kpi.PendingAmount.Text);
        Assert.Equal(2, board.Kpi.PendingCount);
        Assert.Equal(4, board.Kpi.TripCostCount);
        Assert.Equal("250,00 EUR", board.ActiveTrip!.Fuel.Text);
        Assert.Equal("40.000,00 RSD", board.ActiveTrip.Toll.Text);
    }

    [Fact]
    public void Budget_counts_only_costs_in_its_own_currency()
    {
        var board = Build(
            Cost(TransportCostCategory.Fuel, 250m, "EUR", TransportCostStatus.Approved, "fuel-card", 200),
            Cost(TransportCostCategory.Toll, 34000m, "RSD", TransportCostStatus.Approved));

        var card = board.ActiveTrip!;
        Assert.Equal("1.000,00 EUR", card.Budget!.Text);
        Assert.Equal("750,00 EUR", card.Remaining!.Text);
        Assert.Equal(25m, card.UsedPercent);
        Assert.Equal("34.000,00 RSD", card.OutsideBudget!.Text);
        Assert.Equal("750,00 EUR", board.Kpi.ActiveRemaining!.Text);
    }

    [Fact]
    public void Trip_advance_amounts_are_kept_separate_in_euros_and_dinars()
    {
        var order = new TransportOrder
        {
            Id = trip.TransportOrderId, CompanyId = Company, Currency = "EUR",
            AdvanceAmountEur = 300m, AdvanceAmountRsd = 12000m,
        };
        var board = FinanceBoardBuilder.Build(
            new FinanceData([driver], [truck], [trip], [order], [], [], null, driver, false, true), Now);

        Assert.Equal("300,00 EUR", board.ActiveTrip!.AdvanceEur!.Text);
        Assert.Equal("12.000,00 RSD", board.ActiveTrip.AdvanceRsd!.Text);
    }

    [Fact]
    public void Trip_without_budget_has_no_remaining_amount()
    {
        trip.BudgetAmount = null;
        var board = Build(Cost(TransportCostCategory.Toll, 40m, "EUR", TransportCostStatus.Approved));

        Assert.Null(board.ActiveTrip!.Budget);
        Assert.Null(board.ActiveTrip.Remaining);
        Assert.Null(board.Kpi.ActiveRemaining);
        Assert.Equal(0m, board.ActiveTrip.UsedPercent);
    }

    [Fact]
    public void Balance_is_what_the_driver_paid_plus_allowances_minus_payouts_per_currency()
    {
        var board = Build(
            Cost(TransportCostCategory.Parking, 30m, "EUR", TransportCostStatus.Approved, "cash"),
            Cost(TransportCostCategory.Allowance, 100m, "EUR", TransportCostStatus.Paid, null),
            Cost(TransportCostCategory.Payment, 150m, "EUR", TransportCostStatus.Paid, null),
            Cost(TransportCostCategory.Toll, 5000m, "RSD", TransportCostStatus.Approved, "driver-card"),
            // Paid with the company's card: not owed to the driver.
            Cost(TransportCostCategory.Fuel, 400m, "EUR", TransportCostStatus.Approved, "fuel-card", 300),
            // Not approved yet: not in the balance.
            Cost(TransportCostCategory.Parking, 70m, "EUR", TransportCostStatus.Pending, "cash"));

        Assert.Equal("-20,00 EUR · +5.000,00 RSD", board.Kpi.Balance.Signed);
        Assert.Equal("+130,00 EUR · +5.000,00 RSD", board.Balance.Receivables.Signed);
        Assert.Equal("-150,00 EUR", board.Balance.Payments.Negated.Signed);
        Assert.True(board.Balance.Total.AnyNegative);
    }

    [Fact]
    public void Row_carries_its_labels()
    {
        var fuel = Cost(TransportCostCategory.Fuel, 250m, "EUR", TransportCostStatus.Pending, "fuel-card", 200);
        fuel.Location = "OMV Budapest";
        fuel.CardLabel = "DKV 7001 2345 6789";
        var allowance = Cost(TransportCostCategory.Allowance, 50m, "", TransportCostStatus.Rejected, null, onTrip: false);

        var board = Build(fuel, allowance);
        var row = board.Rows[0];

        Assert.Equal("OMV Budapest", row.Title);
        Assert.Equal("Gorivo · 200,00 L", row.Detail);
        Assert.Equal("fuel", row.CategoryGroup);
        Assert.Equal("Na čekanju", row.StatusLabel);
        Assert.Equal("DKV 7001 2345 6789", row.PaymentLabel);
        Assert.Equal("-250,00 EUR", row.AmountText);
        Assert.Equal("7", row.TripNumber);
        Assert.Equal("BG 123-AA", row.Vehicle);
        Assert.Equal("Petar Petrović", row.Driver);

        // No currency stored: EUR. An allowance is owed to the driver.
        Assert.Equal("+50,00 EUR", board.Rows[1].AmountText);
        Assert.Equal("Odbijeno", board.Rows[1].StatusLabel);
        Assert.Equal("finance-status-danger", board.Rows[1].StatusCss);
        Assert.Null(board.Rows[1].TripNumber);

        Assert.Equal("DKV", board.FuelCard!.Provider);
        Assert.Equal("6789", board.FuelCard.LastDigits);
        Assert.Equal("1,250 EUR/L", board.FuelCard.AveragePrice);
        Assert.Equal("PP", board.Driver!.Initials);
        Assert.Single(board.Pending);
    }
}
