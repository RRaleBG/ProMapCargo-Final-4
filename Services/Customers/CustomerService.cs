using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Transport;
using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Api.Services.Customers;

/// <summary>What the customer form sends (Kupci, new and edit).</summary>
public sealed record CustomerInput
{
    public string? Name { get; init; }
    public string? TaxId { get; init; }
    public string? RegistrationNumber { get; init; }
    public string? Address { get; init; }
    public string? City { get; init; }
    public string? PostalCode { get; init; }
    public string? CountryCode { get; init; }
    public string? ContactPerson { get; init; }
    public string? Email { get; init; }
    public string? Phone { get; init; }
    public string? Currency { get; init; }
    public int? PaymentDays { get; init; }
    public string? Notes { get; init; }
    public bool IsActive { get; init; } = true;
}

/// <summary>A row of the customer list: the customer with its orders and the agreed prices per currency.</summary>
public sealed record CustomerRow(Customer Customer, int Orders, int OpenOrders, IReadOnlyList<CurrencyTotal> Revenue, DateTimeOffset? LastOrderAt);

/// <summary>
/// The customer register (W3). An order is linked to its customer by name: a name the company
/// does not know yet becomes a new customer (only the name; the rest is filled in on Kupci).
/// </summary>
public sealed class CustomerService(ProMapCargoDbContext context, ICurrentUserContext currentUser, AuditWriter auditWriter)
    : CompanyScopedService(context, currentUser, auditWriter)
{
    public static readonly string[] Currencies = ["EUR", "RSD", "BAM", "MKD", "HUF", "RON", "BGN", "CHF", "USD"];

    public async Task<IReadOnlyList<CustomerRow>> ListAsync(string? search, bool includeInactive, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("orders.manage", "dispatch.manage", "finance.manage");

        var query = db.Customers.AsNoTracking().Where(x => x.CompanyId == companyId && (includeInactive || x.IsActive));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            var key = TextNormalizer.Key(text);
            query = query.Where(x => x.NameKey.Contains(key) || (x.TaxId != null && x.TaxId.Contains(text)) || (x.City != null && EF.Functions.ILike(x.City, "%" + text + "%")));
        }

        var customers = await query.OrderBy(x => x.Name).Take(500).ToListAsync(ct);
        var ids = customers.Select(x => x.Id).ToList();
        var orders = await db.TransportOrders.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.CustomerId != null && ids.Contains(x.CustomerId.Value))
            .Select(x => new { CustomerId = x.CustomerId!.Value, x.Status, x.TransportPrice, x.Currency, x.CreatedAt })
            .ToListAsync(ct);

        return customers.Select(c =>
        {
            var mine = orders.Where(o => o.CustomerId == c.Id && o.Status != TransportOrderStatus.Cancelled).ToList();
            return new CustomerRow(
                c,
                mine.Count,
                mine.Count(o => o.Status is not (TransportOrderStatus.Delivered or TransportOrderStatus.Closed or TransportOrderStatus.Cancelled)),
                mine.Where(o => o.TransportPrice is > 0).GroupBy(o => o.Currency)
                    .Select(g => new CurrencyTotal(g.Key, g.Sum(o => o.TransportPrice!.Value))).OrderByDescending(x => x.Amount).ToList(),
                mine.Count == 0 ? null : mine.Max(o => o.CreatedAt));
        }).ToList();
    }

    public async Task<Customer?> GetAsync(Guid id, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("orders.manage", "dispatch.manage", "finance.manage");
        return await db.Customers.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == id, ct);
    }

    public async Task<Customer> SaveAsync(Guid? id, CustomerInput input, CancellationToken ct)
    {
        var companyId = GetRequiredCompanyId();
        Require("orders.manage", "dispatch.manage", "finance.manage");
        var name = Validate(input);
        var key = TextNormalizer.Key(name);

        if (await db.Customers.AnyAsync(x => x.CompanyId == companyId && x.NameKey == key && x.Id != id, ct))
        {
            throw new ConflictException("Conflict", $"Kupac „{name}“ već postoji.");
        }

        var taxId = Clean(input.TaxId);
        if (taxId is not null && await db.Customers.FirstOrDefaultAsync(x => x.CompanyId == companyId && x.TaxId == taxId && x.Id != id, ct) is { } sameTax)
        {
            throw new ConflictException("Conflict", $"PIB {taxId} već ima kupac „{sameTax.Name}“.");
        }

        Customer customer;
        object? old = null;
        if (id is Guid existingId)
        {
            customer = await db.Customers.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == existingId, ct)
                       ?? throw new NotFoundException("NotFound", "Kupac nije pronađen.");
            old = new { customer.Name, customer.TaxId, customer.Address, customer.City, customer.Currency, customer.PaymentDays, customer.IsActive };
        }
        else
        {
            customer = new Customer { Id = Guid.NewGuid(), CompanyId = companyId, CreatedAt = DateTimeOffset.UtcNow };
            db.Customers.Add(customer);
        }

        customer.Name = name;
        customer.NameKey = key;
        customer.TaxId = taxId;
        customer.RegistrationNumber = Clean(input.RegistrationNumber);
        customer.Address = Clean(input.Address);
        customer.City = Clean(input.City);
        customer.PostalCode = Clean(input.PostalCode);
        customer.CountryCode = NormalizeCountryCode(input.CountryCode);
        customer.ContactPerson = Clean(input.ContactPerson);
        customer.Email = Clean(input.Email)?.ToLowerInvariant();
        customer.Phone = Clean(input.Phone);
        customer.Currency = NormalizeCurrency(input.Currency);
        customer.PaymentDays = input.PaymentDays ?? 30;
        customer.Notes = Clean(input.Notes);
        customer.IsActive = input.IsActive;
        customer.UpdatedAt = DateTimeOffset.UtcNow;

        audit.Add(old is null ? "Customer.Create" : "Customer.Update", nameof(Customer), customer.Id,
            new { customer.Name, customer.TaxId, customer.Address, customer.City, customer.Currency, customer.PaymentDays, customer.IsActive }, old);
        await db.SaveChangesAsync(ct);
        return customer;
    }

    /// <summary>
    /// The customer of an order by its name (the order form): the known one, or a new customer
    /// with only the name. Called inside the order's save (no SaveChanges here).
    /// </summary>
    public static async Task<Customer> ForOrderAsync(ProMapCargoDbContext db, Guid companyId, string name, string? currency, CancellationToken ct)
    {
        var clean = name.Trim();
        var key = TextNormalizer.Key(clean);
        var customer = db.Customers.Local.FirstOrDefault(x => x.CompanyId == companyId && x.NameKey == key)
                       ?? await db.Customers.FirstOrDefaultAsync(x => x.CompanyId == companyId && x.NameKey == key, ct);
        if (customer is not null)
        {
            return customer;
        }

        customer = new Customer
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Name = clean,
            NameKey = key,
            Currency = string.IsNullOrWhiteSpace(currency) ? "EUR" : currency.Trim().ToUpperInvariant(),
            Notes = "Dodat iz transportnog naloga.",
        };
        db.Customers.Add(customer);
        return customer;
    }

    /// <summary>Orders without a customer (made before the register) get theirs, found or created by name.</summary>
    public static async Task<int> LinkOrdersAsync(ProMapCargoDbContext db, CancellationToken ct)
    {
        var orders = await db.TransportOrders.Where(x => x.CustomerId == null && x.CustomerName != "").ToListAsync(ct);
        foreach (var order in orders.OrderBy(x => x.CreatedAt))
        {
            order.CustomerId = (await ForOrderAsync(db, order.CompanyId, order.CustomerName, order.Currency, ct)).Id;
        }

        await db.SaveChangesAsync(ct);
        return orders.Count;
    }

    private static string Validate(CustomerInput input)
    {
        var name = input.Name?.Trim();
        if (string.IsNullOrEmpty(name)) throw new ValidationException("Naziv kupca je obavezan.");
        if (name.Length > 200) throw new ValidationException("Naziv kupca može imati najviše 200 karaktera.");
        if (TextNormalizer.Key(name).Length == 0) throw new ValidationException("Naziv kupca mora sadržati slova ili cifre.");
        if (input.TaxId?.Trim() is { Length: > 40 }) throw new ValidationException("PIB može imati najviše 40 karaktera.");
        if (input.RegistrationNumber?.Trim() is { Length: > 40 }) throw new ValidationException("Matični broj može imati najviše 40 karaktera.");
        if (input.PaymentDays is < 0 or > 365) throw new ValidationException("Rok plaćanja mora biti između 0 i 365 dana.");
        if (input.CountryCode?.Trim() is { Length: > 0 } country && !Regex.IsMatch(country, "^[A-Za-z]{2}$"))
            throw new ValidationException("Država se upisuje sa dva slova (npr. RS, DE).");
        if (input.Email?.Trim() is { Length: > 0 } email && !Regex.IsMatch(email, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            throw new ValidationException("E-mail nije ispravan.");
        if (input.Currency?.Trim() is { Length: > 0 } currency && !Currencies.Contains(currency.ToUpperInvariant()))
            throw new ValidationException("Valuta nije podržana.");
        // A Serbian PIB has 9 digits; a foreign VAT number is free text.
        if ((input.CountryCode?.Trim().ToUpperInvariant() ?? "RS") == "RS" && input.TaxId?.Trim() is { Length: > 0 } pib && !Regex.IsMatch(pib, @"^\d{9}$"))
            throw new ValidationException("PIB kupca iz Srbije ima 9 cifara.");
        return name;
    }
}
