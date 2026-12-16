using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Pages.Vehicles;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Pages.Drivers;

/// <summary>
/// /drivers/new (and ?id= to change one, ?userId= to start from an account): the driver form,
/// posted to this page and saved by IDriverService (the rules of api/business/drivers). A profile
/// linked to an account takes the account's name and e-mail.
/// </summary>
public sealed class NewModel(IDriverService drivers) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public DriverForm Form { get; set; } = new();

    /// <summary>Driver accounts without a profile yet (the account picker); empty when editing.</summary>
    public IReadOnlyList<DriverAccountOption> Accounts { get; private set; } = [];
    public IReadOnlyList<DispatcherAccountOption> Dispatchers { get; private set; } = [];

    public bool IsEdit => Id is not null;

    /// <summary>The profile belongs to an account: name and e-mail come from it.</summary>
    public bool IsLinked { get; private set; }

    public async Task<IActionResult> OnGetAsync(Guid? userId, CancellationToken ct)
    {
        Dispatchers = await drivers.DispatchersAsync(ct);
        if (Id is Guid id)
        {
            var driver = (await drivers.DriversAsync(ct)).FirstOrDefault(x => x.Id == id);
            if (driver is null)
            {
                TempData["Toast.Error"] = "Vozač nije pronađen.";
                return RedirectToPage("/Drivers/Index");
            }

            Form = DriverForm.From(driver);
            IsLinked = driver.UserId is not null;
            // A profile without an account can get one here (not a second profile on "Novi vozač").
            if (!IsLinked) Accounts = await drivers.DriverAccountsWithoutProfileAsync(ct);
            return Page();
        }

        Accounts = await drivers.DriverAccountsWithoutProfileAsync(ct);
        if (userId is Guid account && Accounts.FirstOrDefault(x => x.Id == account) is { } chosen)
        {
            Form.UserAccount = chosen.Id.ToString();
            Form.FullName = chosen.DisplayName;
            Form.Email = chosen.Email;
            Form.Phone = chosen.PhoneNumber;
            IsLinked = true;
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            var input = Form.ToInput();
            var saved = Id is Guid id
                ? await drivers.UpdateDriverAsync(id, input, ct)
                : await drivers.CreateDriverAsync(input, ct);
            TempData["Toast.Success"] = $"Vozač {saved.FullName} je sačuvan.";
            return Redirect($"/drivers?driver={saved.Id}");
        }
        catch (Exception ex) when (ex is ValidationException or ConflictException or NotFoundException or PermissionDeniedException or FormatException or ArgumentException)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            TempData["Toast.Error"] = ex.Message;
            Dispatchers = await drivers.DispatchersAsync(ct);
            if (!IsEdit || !IsLinked) Accounts = await drivers.DriverAccountsWithoutProfileAsync(ct);
            IsLinked = Guid.TryParse(Form.UserAccount, out _);
            return Page();
        }
    }
}

/// <summary>The driver form as typed, named like its inputs.</summary>
public sealed class DriverForm
{
    public string? UserAccount { get; set; }
    public Guid? DispatcherUserId { get; set; }
    public string? FullName { get; set; }
    public string? EmployeeNumber { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? HireDate { get; set; }
    public string? Address { get; set; }
    public string? LicenseNumber { get; set; }
    public string? LicenseCategories { get; set; }
    public string? LicenseExpiry { get; set; }
    public string? Code95Expiry { get; set; }
    public string? AdrExpiry { get; set; }
    public string? MedicalExpiry { get; set; }
    public string? TachographCardNumber { get; set; }
    public string? TachographCardExpiry { get; set; }
    public string? DriverStatus { get; set; }
    public string? DriverNotes { get; set; }

    public DriverInput ToInput() => new()
    {
        UserId = Guid.TryParse(UserAccount, out var user) ? user : null,
        DispatcherUserId = DispatcherUserId,
        FullName = VehicleForm.Text(FullName),
        EmployeeNumber = VehicleForm.Text(EmployeeNumber)?.ToUpperInvariant(),
        Phone = VehicleForm.Text(Phone),
        Email = VehicleForm.Text(Email),
        HireDate = VehicleForm.Date(HireDate, "datum zaposlenja"),
        Address = VehicleForm.Text(Address),
        LicenseNumber = VehicleForm.Text(LicenseNumber),
        LicenseCategories = VehicleForm.Text(LicenseCategories)?.ToUpperInvariant(),
        LicenseExpiry = VehicleForm.Date(LicenseExpiry, "vozačka važi do"),
        Code95Expiry = VehicleForm.Date(Code95Expiry, "Kod 95"),
        AdrExpiry = VehicleForm.Date(AdrExpiry, "ADR"),
        MedicalExpiry = VehicleForm.Date(MedicalExpiry, "lekarski"),
        TachographCardNumber = VehicleForm.Text(TachographCardNumber),
        TachographCardExpiry = VehicleForm.Date(TachographCardExpiry, "tahograf kartica"),
        Status = VehicleForm.Enum<DriverStatus>(DriverStatus, "status"),
        Notes = VehicleForm.Text(DriverNotes),
    };

    public static DriverForm From(ProMapCargo.Api.Models.Driver d) => new()
    {
        UserAccount = d.UserId?.ToString(),
        DispatcherUserId = d.DispatcherUserId,
        FullName = d.FullName,
        EmployeeNumber = d.EmployeeNumber,
        Phone = d.Phone,
        Email = d.Email,
        HireDate = VehicleForm.Iso(d.HireDate),
        Address = d.Address,
        LicenseNumber = d.LicenseNumber,
        LicenseCategories = d.LicenseCategories,
        LicenseExpiry = VehicleForm.Iso(d.LicenseExpiry),
        Code95Expiry = VehicleForm.Iso(d.Code95Expiry),
        AdrExpiry = VehicleForm.Iso(d.AdrExpiry),
        MedicalExpiry = VehicleForm.Iso(d.MedicalExpiry),
        TachographCardNumber = d.TachographCardNumber,
        TachographCardExpiry = VehicleForm.Iso(d.TachographCardExpiry),
        DriverStatus = d.Status.ToString(),
        DriverNotes = d.Notes,
    };
}
