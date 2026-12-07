namespace ProMapCargo.Api.Models;

public enum InvoiceStatus
{
    Issued, Paid, Cancelled
}

/// <summary>
/// An invoice to a customer for transport orders (W4). The customer's and the company's data
/// are copied at issue, so a later change of the register does not change an issued invoice.
/// Numbered per company and year ("2026-0001"); a mistake is cancelled, not deleted.
/// </summary>
public sealed class Invoice
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Number { get; set; } = "";
    public int Year { get; set; }
    public int Sequence { get; set; }
    public Guid CustomerId { get; set; }
    public string CustomerName { get; set; } = "";
    public string? CustomerTaxId { get; set; }
    public string? CustomerRegistrationNumber { get; set; }
    public string? CustomerAddress { get; set; }
    public DateOnly IssueDate { get; set; }
    /// <summary>Datum prometa: when the transport was done.</summary>
    public DateOnly ServiceDate { get; set; }
    public DateOnly DueDate { get; set; }
    public string Currency { get; set; } = "EUR";
    /// <summary>VAT in percent (20, 10 or 0).</summary>
    public decimal VatRate { get; set; }
    /// <summary>Why there is no VAT (e.g. international transport, Art. 24 ZPDV).</summary>
    public string? VatExemptionNote { get; set; }
    public decimal NetAmount { get; set; }
    public decimal VatAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Issued;
    public DateOnly? PaidDate { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
}

/// <summary>A line of an invoice: usually one transport order.</summary>
public sealed class InvoiceLine
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid InvoiceId { get; set; }
    public int Position { get; set; }
    public Guid? TransportOrderId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
}
