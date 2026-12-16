using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Pages.Settings;

/// <summary>/settings/company: the company's own data, printed as the issuer on the invoices (W4).</summary>
[Authorize(Policy = "finance.manage")]
public sealed class CompanyModel(ProMapCargoDbContext db, ICurrentUserContext current, AuditWriter audit) : PageModel
{
    [BindProperty]
    public Company Form { get; set; } = new();
    public IReadOnlyList<TransporterProfile> Transporters { get; private set; } = [];

    [BindProperty]
    public Guid? SelectedInvoiceTransporterId { get; set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is not { } company) return NotFound();
        Transporters = await TransporterProfileDefaults.EnsureAsync(db, company.Id, ct);
        Form = company;
        SelectedInvoiceTransporterId = Transporters.FirstOrDefault(x => x.IsInvoiceIssuer)?.Id;
        return Page();
    }

    public async Task<IActionResult> OnPostInvoiceTransporterAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is not { } company) return NotFound();
        var profiles = await TransporterProfileDefaults.EnsureAsync(db, company.Id, ct);
        var selected = profiles.FirstOrDefault(x => x.Id == SelectedInvoiceTransporterId);
        if (selected is null)
        {
            TempData["Toast.Error"] = "Izaberite firmu za fakture.";
            return RedirectToPage();
        }

        foreach (var profile in profiles) profile.IsInvoiceIssuer = profile.Id == selected.Id;
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = $"Za fakture je izabrana firma {selected.Name}.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        if (await LoadAsync(ct) is not { } company) return NotFound();
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        if (string.IsNullOrWhiteSpace(Form.Name))
        {
            ModelState.AddModelError("Form.Name", "Naziv firme je obavezan.");
            return Page();
        }

        if (Clean(Form.TaxNumber) is { } pib && company.CountryCode == "RS" && !System.Text.RegularExpressions.Regex.IsMatch(pib, @"^\d{9}$"))
        {
            ModelState.AddModelError("Form.TaxNumber", "PIB firme iz Srbije ima 9 cifara.");
            return Page();
        }

        var old = new { company.Name, company.LegalName, company.TaxNumber, company.RegistrationNumber, company.Address, company.City, company.BankAccount };
        company.Name = Form.Name.Trim();
        company.LegalName = Clean(Form.LegalName);
        company.TaxNumber = Clean(Form.TaxNumber);
        company.RegistrationNumber = Clean(Form.RegistrationNumber);
        company.Address = Clean(Form.Address);
        company.PostalCode = Clean(Form.PostalCode);
        company.City = Clean(Form.City);
        company.DispatchPhone = Clean(Form.DispatchPhone);
        company.Email = Clean(Form.Email);
        company.BankAccount = Clean(Form.BankAccount);
        company.InvoiceNote = Clean(Form.InvoiceNote);
        audit.Add("Company.Update", nameof(Company), company.Id,
            new { company.Name, company.LegalName, company.TaxNumber, company.RegistrationNumber, company.Address, company.City, company.BankAccount }, old);
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = "Podaci firme su sačuvani.";
        return Redirect("/settings/company");
    }

    private async Task<Company?> LoadAsync(CancellationToken ct)
        => current.CompanyId is Guid id ? await db.Companies.SingleOrDefaultAsync(x => x.Id == id, ct) : null;
}
