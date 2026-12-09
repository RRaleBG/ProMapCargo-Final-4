namespace ProMapCargo.Api.Services.Transport;

/// <summary>
/// The rule of the driver's cash advance: it is money in EUR or RSD, never in the order's
/// currency. An order in BAM, MKD, HUF and the like still carries an advance, but it is entered
/// in euros or dinars; the order currency decides only the transport price and the driver's share.
///
/// The columns are independent: an order may have an EUR advance, an RSD advance, both, or none.
/// The old single request field <c>AdvanceAmount</c> (still sent by older phone clients) meant
/// "in the order's currency", so it is accepted only when that currency is EUR or RSD; for any
/// other currency it is refused instead of being written into a column of the wrong currency.
/// </summary>
public static class OrderAdvances
{
    public const string Euro = "EUR";
    public const string Dinar = "RSD";

    public const string CurrencyRule =
        "Akontacija je moguća samo u evrima ili dinarima. Nalog je u drugoj valuti: unesite akontaciju u polje za evre ili dinare.";

    /// <summary>True when the old single amount can be read in the order's own currency.</summary>
    public static bool InOrderCurrency(string? currency) => Normalize(currency) is Euro or Dinar;

    /// <summary>
    /// Maps a request onto the two columns: explicit EUR/RSD amounts win; the legacy single
    /// amount is used only for an EUR or RSD order; anything else would silently change currency.
    /// </summary>
    public static (decimal? Eur, decimal? Rsd) Resolve(
        string? orderCurrency,
        decimal? legacy,
        decimal? eur,
        decimal? rsd)
    {
        if (eur is not null || rsd is not null)
        {
            return (eur, rsd);
        }

        if (legacy is null)
        {
            return (null, null);
        }

        return Normalize(orderCurrency) switch
        {
            Euro => (legacy, null),
            Dinar => (null, legacy),
            _ => throw new ArgumentException(CurrencyRule),
        };
    }

    public static string Normalize(string? currency)
        => string.IsNullOrWhiteSpace(currency) ? Euro : currency.Trim().ToUpperInvariant();
}
