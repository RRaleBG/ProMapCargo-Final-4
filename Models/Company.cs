namespace ProMapCargo.Api.Models;

// The company: every record of the system belongs to one.

public sealed class Company
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string? LegalName { get; set; }
    public string? TaxNumber { get; set; }
    public string CountryCode { get; set; } = "RS";
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    public string? DispatchPhone { get; set; }
    // On the invoices (W4): matični broj, bank account, e-mail and a fixed note.
    public string? RegistrationNumber { get; set; }
    public string? BankAccount { get; set; }
    public string? Email { get; set; }
    public string? InvoiceNote { get; set; }
    public bool IsActive
    { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
