using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Customers;

namespace ProMapCargo.Api.Pages.Customers;

/// <summary>/customers/edit (and ?id= to change one): the customer form, saved by CustomerService.</summary>
public sealed class EditModel(CustomerService customers) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public CustomerForm Form { get; set; } = new();

    public bool IsEdit => Id is not null;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Id is Guid id)
        {
            if (await customers.GetAsync(id, ct) is not { } customer)
            {
                TempData["Toast.Error"] = "Kupac nije pronađen.";
                return RedirectToPage("/Customers/Index");
            }

            Form = CustomerForm.From(customer);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            var saved = await customers.SaveAsync(Id, Form.ToInput(), ct);
            TempData["Toast.Success"] = $"Kupac {saved.Name} je sačuvan.";
            return Redirect("/customers");
        }
        catch (Exception ex) when (ex is ValidationException or ConflictException or NotFoundException or PermissionDeniedException or FormatException)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            TempData["Toast.Error"] = ex.Message;
            return Page();
        }
    }
}

/// <summary>The form's fields as typed.</summary>
public sealed class CustomerForm
{
    public string? Name { get; set; }
    public string? TaxId { get; set; }
    public string? RegistrationNumber { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? PostalCode { get; set; }
    public string? CountryCode { get; set; } = "RS";
    public string? ContactPerson { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Currency { get; set; } = "EUR";
    public string? PaymentDays { get; set; } = "30";
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;

    public CustomerInput ToInput() => new()
    {
        Name = Name,
        TaxId = TaxId,
        RegistrationNumber = RegistrationNumber,
        Address = Address,
        City = City,
        PostalCode = PostalCode,
        CountryCode = CountryCode,
        ContactPerson = ContactPerson,
        Email = Email,
        Phone = Phone,
        Currency = Currency,
        PaymentDays = string.IsNullOrWhiteSpace(PaymentDays) ? null
            : int.TryParse(PaymentDays.Trim(), out var days) ? days : throw new FormatException("Rok plaćanja mora biti ceo broj dana."),
        Notes = Notes,
        IsActive = IsActive,
    };

    public static CustomerForm From(Models.Customer c) => new()
    {
        Name = c.Name,
        TaxId = c.TaxId,
        RegistrationNumber = c.RegistrationNumber,
        Address = c.Address,
        City = c.City,
        PostalCode = c.PostalCode,
        CountryCode = c.CountryCode,
        ContactPerson = c.ContactPerson,
        Email = c.Email,
        Phone = c.Phone,
        Currency = c.Currency,
        PaymentDays = c.PaymentDays.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Notes = c.Notes,
        IsActive = c.IsActive,
    };
}
