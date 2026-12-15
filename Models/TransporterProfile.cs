namespace ProMapCargo.Api.Models;

/// <summary>A Serbian carrier profile used by SENT and invoice documents.</summary>
public sealed class TransporterProfile
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = "";
    public string? LegalName { get; set; }
    public string? TaxNumber { get; set; }
    public string CountryCode { get; set; } = "RS";
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    public string? DispatchPhone { get; set; }
    public string? RegistrationNumber { get; set; }
    public string? BankAccount { get; set; }
    public string? Email { get; set; }
    public string? InvoiceNote { get; set; }
    public string SignerFirstName { get; set; } = "Saša";
    public string SignerLastName { get; set; } = "Smiljanić";
    public bool IsInvoiceIssuer { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
