namespace ProMapCargo.Api.Models;

/// <summary>
/// A customer of the company (W3): who orders the transport and gets the invoice. Orders keep
/// the customer's name as it was (transport_orders.customer_name) and point here.
/// Customers are not deleted, only made inactive (orders and invoices refer to them).
/// </summary>
public sealed class Customer
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Name in the form used to find the same customer (TextNormalizer.Key): unique per company.</summary>
    public string NameKey { get; set; } = "";
    /// <summary>PIB / VAT number.</summary>
    public string? TaxId { get; set; }
    /// <summary>Matični broj / company registration number.</summary>
    public string? RegistrationNumber { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    public string? CountryCode { get; set; }
    public string? ContactPerson { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string Currency { get; set; } = "EUR";
    /// <summary>Payment term of invoices in days.</summary>
    public int PaymentDays { get; set; } = 30;
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
