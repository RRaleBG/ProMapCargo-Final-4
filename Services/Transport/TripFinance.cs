using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Transport;

/// <summary>An amount in one currency (costs entered in another currency than the trip's).</summary>
public sealed record CurrencyAmount(string Currency, decimal Amount);

/// <summary>The money of one trip, computed in one place for the web trip details and the phone.</summary>
public sealed record TripFinanceTotals(
    string Currency,
    decimal? BudgetAmount,
    decimal? BudgetRemaining,
    decimal SpentAmount,
    decimal PendingAmount,
    decimal AllowanceAmount,
    decimal PaidOutAmount,
    decimal DriverPaidAmount,
    decimal? TransportPrice,
    decimal? DriverEarningPercent,
    decimal? DriverEarningAmount,
    decimal? AdvanceAmount,
    decimal AdvanceSpentAmount,
    decimal? AdvanceBalance,
    decimal? AdvanceAmountEur,
    decimal AdvanceSpentAmountEur,
    decimal? AdvanceBalanceEur,
    decimal? AdvanceAmountRsd,
    decimal AdvanceSpentAmountRsd,
    decimal? AdvanceBalanceRsd,
    IReadOnlyList<CurrencyAmount> OtherCurrencies);

/// <summary>
/// Rules of the trip money:
/// - the trip's currency is the order's (the price and driver's share are written there); advances
///   are recorded separately in EUR and RSD;
/// - costs in different currencies are listed separately, without exchange-rate conversion;
/// - rejected costs count nowhere; allowances (dnevnice) and payouts are not expenses;
/// - "vozač platio" = the expenses the driver paid himself (cash or his own card), the same
///   amount the advance is settled against: balance above zero, the driver returns it; below
///   zero, the company owes him.
/// </summary>
public static class TripFinance
{
    public static TripFinanceTotals Calculate(Trip? trip, TransportOrder? order, IEnumerable<TransportCost> tripCosts)
    {
        var currency = Normalize(order?.Currency ?? trip?.Currency);
        var valid = tripCosts.Where(x => x.Status != TransportCostStatus.Rejected).ToList();
        var counted = valid.Where(x => Normalize(x.Currency) == currency).ToList();
        var expenses = counted.Where(x => x.Category is not (TransportCostCategory.Allowance or TransportCostCategory.Payment)).ToList();

        var spent = expenses.Sum(x => x.Amount);
        var driverPaidExpenses = valid.Where(x => x.Category is not (TransportCostCategory.Allowance or TransportCostCategory.Payment)
            && (x.PaymentMethod is "cash" or "driver-card")).ToList();
        var driverPaid = driverPaidExpenses.Where(x => Normalize(x.Currency) == currency).Sum(x => x.Amount);
        var driverPaidEur = driverPaidExpenses.Where(x => Normalize(x.Currency) == "EUR").Sum(x => x.Amount);
        var driverPaidRsd = driverPaidExpenses.Where(x => Normalize(x.Currency) == "RSD").Sum(x => x.Amount);

        // The legacy "advance in the trip's currency" trio exists only for EUR and RSD trips:
        // an advance is money in EUR or RSD, so a BAM trip has no advance of its own and is
        // settled through the EUR/RSD columns below, never by subtracting a foreign amount.
        var advanceInTripCurrency = currency is OrderAdvances.Euro or OrderAdvances.Dinar;
        var advance = advanceInTripCurrency ? order?.AdvanceAmount : null;
        var advanceSpent = advanceInTripCurrency ? driverPaid : 0m;
        var budget = trip?.BudgetAmount;

        return new TripFinanceTotals(
            currency,
            budget,
            budget is decimal b ? b - spent : null,
            spent,
            counted.Where(x => x.Status == TransportCostStatus.Pending).Sum(x => x.Amount),
            counted.Where(x => x.Category == TransportCostCategory.Allowance).Sum(x => x.Amount),
            counted.Where(x => x.Category == TransportCostCategory.Payment).Sum(x => x.Amount),
            driverPaid,
            order?.TransportPrice,
            order?.DriverEarningPercent,
            order is null ? null : DriverEarning(order),
            advance,
            advanceSpent,
            advance is decimal given ? given - advanceSpent : null,
            order?.AdvanceAmountEur,
            driverPaidEur,
            order?.AdvanceAmountEur is decimal advanceEur ? advanceEur - driverPaidEur : null,
            order?.AdvanceAmountRsd,
            driverPaidRsd,
            order?.AdvanceAmountRsd is decimal advanceRsd ? advanceRsd - driverPaidRsd : null,
            valid.Where(x => Normalize(x.Currency) != currency)
                .GroupBy(x => Normalize(x.Currency))
                .OrderBy(x => x.Key)
                .Select(x => new CurrencyAmount(x.Key, x.Sum(c => c.Amount)))
                .ToList());
    }

    /// <summary>The driver's share of the transport price, or null when price or percent is missing.</summary>
    public static decimal? DriverEarning(TransportOrder order)
        => order.TransportPrice is decimal price && order.DriverEarningPercent is decimal percent
            ? Math.Round(price * percent / 100m, 2, MidpointRounding.AwayFromZero)
            : null;

    private static string Normalize(string? currency)
        => string.IsNullOrWhiteSpace(currency) ? "EUR" : currency.Trim().ToUpperInvariant();
}
