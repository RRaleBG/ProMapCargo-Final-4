namespace ProMapCargo.Api.Services.Invoicing;

/// <summary>Amounts of an invoice: lines rounded to cents, VAT on the net total.</summary>
public static class InvoiceMath
{
    public static readonly decimal[] VatRates = [20m, 10m, 0m];

    /// <summary>Default note for 0 % VAT: international road transport of goods is exempt (ZPDV, Art. 24).</summary>
    public const string InternationalTransportNote = "Promet oslobođen PDV-a u skladu sa članom 24. stav 1. tačka 7) Zakona o PDV-u (međunarodni prevoz dobara).";

    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static (decimal Net, decimal Vat, decimal Total) Totals(IEnumerable<(decimal Quantity, decimal UnitPrice)> lines, decimal vatRate)
    {
        var net = lines.Sum(l => Round(l.Quantity * l.UnitPrice));
        var vat = Round(net * vatRate / 100m);
        return (net, vat, net + vat);
    }

    /// <summary>"2026-0007".</summary>
    public static string Number(int year, int sequence) => $"{year}-{sequence:0000}";

    /// <summary>Open = issued and not paid; overdue = open after the due date.</summary>
    public static bool Overdue(Models.InvoiceStatus status, DateOnly due, DateOnly today)
        => status == Models.InvoiceStatus.Issued && due < today;
}
