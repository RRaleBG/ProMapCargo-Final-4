using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Transport;

/// <summary>
/// The rule for changing the currency of an existing order. There are no exchange rates in the
/// system, so changing the currency only relabels the numbers: a budget of 1.000 EUR would become
/// 1.000 RSD, and every cost and advance on the order would be misread. The change is therefore
/// allowed only while the order carries no money at all.
/// </summary>
public static class OrderCurrencyChange
{
    public const string Message =
        "Valuta naloga se ne može menjati kada na njemu postoje cena, akontacija, budžet ture, troškovi ili faktura. " +
        "Obrišite te iznose pa promenite valutu, ili napravite novi nalog u drugoj valuti.";

    /// <summary>
    /// True when the order holds no amount that would keep its number but change its meaning:
    /// no price, no driver's share, no advance, no trip budget, no costs and no invoice line.
    /// </summary>
    public static bool CanChange(TransportOrder order, Trip? trip, bool hasCosts, bool hasInvoice)
        => order.TransportPrice is null
           && order.DriverEarningPercent is null
           && order.AdvanceAmountEur is null
           && order.AdvanceAmountRsd is null
           && trip?.BudgetAmount is null
           && !hasCosts
           && !hasInvoice;
}
