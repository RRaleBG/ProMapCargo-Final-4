using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Sent;

namespace ProMapCargo.Api.Pages.Dispatch;

/// <summary>
/// /sent: the Polish SENT register without manual work per vehicle. The company enters its PUESC
/// account and carrier data once, each vehicle's SENT locator once, and per order only what the
/// Polish sender/recipient gives (SENT number, carrier key, CMR, border crossing). The rest
/// (truck, trailer, dates) comes from the trip, and SentAutomationService sends the supplement and
/// sends it again when the trip's vehicle or trailer changes.
/// </summary>
[Authorize(Policy = "dispatch.manage")]
public sealed class SentModel(
    ProMapCargoDbContext db,
    ICurrentUserContext current,
    SentSecretProtector secrets,
    SentAutomationService automation) : PageModel
{
    public SentSettings Settings { get; private set; } = new();
    public bool HasPassword { get; private set; }
    public IReadOnlyList<Row> Rows { get; private set; } = [];
    public IReadOnlyList<(Guid Id, string Label)> Orders { get; private set; } = [];
    public IReadOnlyList<Vehicle> Vehicles { get; private set; } = [];

    [BindProperty]
    public SettingsInput Setup { get; set; } = new();

    [BindProperty]
    public DeclarationInput Input { get; set; } = new();

    public sealed record Row(SentDeclaration Declaration, string OrderNumber, string? Customer, string? Truck, string? Trailer);

    public sealed class SettingsInput
    {
        public bool Enabled { get; set; }
        public bool UseTestEnvironment { get; set; } = true;
        [StringLength(200)] public string? Username { get; set; }
        [StringLength(200)] public string? Password { get; set; }
        [StringLength(300)] public string? CarrierName { get; set; }
        [StringLength(10)] public string? IdentityType { get; set; }
        [StringLength(32)] public string? IdentityNumber { get; set; }
        [StringLength(80)] public string? Street { get; set; }
        [StringLength(10)] public string? HouseNumber { get; set; }
        [StringLength(60)] public string? City { get; set; }
        [StringLength(9)] public string? PostalCode { get; set; }
        [StringLength(2, MinimumLength = 2, ErrorMessage = "Država: dvoslovna oznaka (npr. RS).")] public string? Country { get; set; }
        [EmailAddress(ErrorMessage = "Neispravna e-adresa.")][StringLength(255)] public string? FailoverEmail { get; set; }
        [StringLength(80)] public string? SignerFirstName { get; set; }
        [StringLength(80)] public string? SignerLastName { get; set; }
    }

    public sealed class DeclarationInput
    {
        [Required(ErrorMessage = "Izaberite nalog.")]
        public Guid? OrderId { get; set; }

        public SentKind Kind { get; set; } = SentKind.Import;

        [Required(ErrorMessage = "Unesite SENT broj.")]
        [RegularExpression("^\\s*SENT[0-9]{14}\\s*$", ErrorMessage = "SENT broj: SENT i 14 cifara.")]
        public string SentNumber { get; set; } = "";

        [Required(ErrorMessage = "Unesite ključ prevoznika.")]
        [RegularExpression("^\\s*KD-[1-9]{2}[XLANTCYDRUEFZPHMJSKW]{2}\\s*$", ErrorMessage = "Ključ prevoznika: KD- i 4 znaka (npr. KD-12AX).")]
        public string CarrierKey { get; set; } = "";

        [StringLength(32, MinimumLength = 2)] public string DocumentType { get; set; } = "CMR";

        [Required(ErrorMessage = "Unesite broj CMR-a.")]
        [StringLength(32, MinimumLength = 2)] public string DocumentNumber { get; set; } = "";

        public DateOnly? StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        [StringLength(255)] public string? BorderPlace { get; set; }
        [StringLength(10)] public string? BorderRoad { get; set; }
        [StringLength(20)] public string? DriverKey { get; set; }
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (current.CompanyId is null) return Forbid();
        await LoadAsync(ct);
        Setup = ToInput(Settings);
        return Page();
    }

    public async Task<IActionResult> OnPostSettingsAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId) return Forbid();
        ClearOther(nameof(Input));
        if (!ModelState.IsValid)
        {
            await LoadAsync(ct);
            return Page();
        }

        var s = await db.SentSettings.FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
        if (s is null)
        {
            s = new SentSettings { CompanyId = companyId };
            db.SentSettings.Add(s);
        }

        s.Enabled = Setup.Enabled;
        s.UseTestEnvironment = Setup.UseTestEnvironment;
        s.Username = Clean(Setup.Username);
        if (!string.IsNullOrWhiteSpace(Setup.Password))
        {
            s.Password = secrets.Protect(Setup.Password);
        }

        s.CarrierName = Clean(Setup.CarrierName);
        s.IdentityType = Clean(Setup.IdentityType)?.ToUpperInvariant();
        s.IdentityNumber = Clean(Setup.IdentityNumber);
        s.Street = Clean(Setup.Street);
        s.HouseNumber = Clean(Setup.HouseNumber);
        s.City = Clean(Setup.City);
        s.PostalCode = Clean(Setup.PostalCode);
        s.Country = Clean(Setup.Country)?.ToUpperInvariant();
        s.FailoverEmail = Clean(Setup.FailoverEmail);
        s.SignerFirstName = Clean(Setup.SignerFirstName);
        s.SignerLastName = Clean(Setup.SignerLastName);
        s.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = s.Enabled ? "SENT podešavanja su sačuvana; automatika je uključena." : "SENT podešavanja su sačuvana.";
        return RedirectToPage();
    }

    /// <summary>Takes the company's data (name, PIB, address) into the carrier fields.</summary>
    public async Task<IActionResult> OnPostFromCompanyAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId) return Forbid();
        var company = await db.Companies.AsNoTracking().FirstAsync(x => x.Id == companyId, ct);
        await LoadAsync(ct);
        ModelState.Clear();
        Setup = ToInput(Settings);
        Setup.CarrierName = company.LegalName ?? company.Name;
        Setup.IdentityNumber = company.TaxNumber;
        Setup.City = company.City;
        Setup.PostalCode = company.PostalCode;
        Setup.Country = company.CountryCode;
        Setup.Street = company.Address;
        return Page();
    }

    public async Task<IActionResult> OnPostAddAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId)
            return Forbid();

        ClearOther(nameof(Setup));

        var number = Input.SentNumber.Trim().ToUpperInvariant();

        if (ModelState.IsValid && !await db.TransportOrders.AnyAsync(o => o.Id == Input.OrderId && o.CompanyId == companyId, ct))
        {
            ModelState.AddModelError("Input.OrderId", "Nalog nije pronađen.");
        }

        if (ModelState.IsValid && await db.SentDeclarations.AnyAsync(d => d.CompanyId == companyId && d.SentNumber == number, ct))
        {
            ModelState.AddModelError("Input.SentNumber", "Ovaj SENT broj je već unet.");
        }

        if (Input.Kind == SentKind.Import && string.IsNullOrWhiteSpace(Input.BorderPlace))
        {
            ModelState.AddModelError("Input.BorderPlace", "Za uvoz u Poljsku unesite granični prelaz.");
        }

        if (Input.StartDate is { } a && Input.EndDate is { } b && b < a)
        {
            ModelState.AddModelError("Input.EndDate", "Kraj ne može biti pre početka.");
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync(ct);
            return Page();
        }

        db.SentDeclarations.Add(new SentDeclaration
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            TransportOrderId = Input.OrderId!.Value,
            Kind = Input.Kind,
            SentNumber = number,
            CarrierKey = secrets.Protect(Input.CarrierKey.Trim().ToUpperInvariant()),
            DocumentType = Input.DocumentType.Trim().ToUpperInvariant(),
            DocumentNumber = Input.DocumentNumber.Trim(),
            StartDate = Input.StartDate,
            EndDate = Input.EndDate,
            BorderPlace = Clean(Input.BorderPlace),
            BorderRoad = Clean(Input.BorderRoad)?.ToUpperInvariant(),
            DriverKey = Clean(Input.DriverKey),
            Status = SentDeclarationStatus.Ready,
            StatusMessage = "Čeka slanje.",
        });

        await db.SaveChangesAsync(ct);
        await automation.RunOnceAsync(companyId, ct);

        TempData["Toast.Success"] = $"SENT {number} je dodat; status je u listi.";

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostLocatorAsync(Guid vehicleId, string? geo, string? failover, CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId)
            return Forbid();

        var vehicle = await db.Vehicles.FirstOrDefaultAsync(v => v.Id == vehicleId && v.CompanyId == companyId, ct);
        if (vehicle is null)
            return NotFound();

        geo = Clean(geo)?.ToUpperInvariant();
        failover = Clean(failover)?.ToUpperInvariant();

        if (geo is not null && !SentXmlBuilder.IsGeoLocator(geo) || failover is not null && !SentXmlBuilder.IsFailoverLocator(failover))
        {
            TempData["Toast.Error"] = $"{vehicle.Registration}: broj lokatora nije u SENT obliku (npr. Z01-AB12CE-3).";
            return RedirectToPage(null, null, "lokatori");
        }

        vehicle.SentGeoLocatorNumber = geo;
        vehicle.SentFailoverLocatorNumber = failover;
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = $"{vehicle.Registration}: lokator je sačuvan.";

        return RedirectToPage(null, null, "lokatori");
    }

    public async Task<IActionResult> OnPostSendNowAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId)
            return Forbid();

        await automation.RunOnceAsync(companyId, ct);

        TempData["Toast.Success"] = "SENT prijave su proverene; status je u listi.";

        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(Guid id, CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId)
            return Forbid();

        var d = await db.SentDeclarations.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (d is null)
            return NotFound();

        db.SentDeclarations.Remove(d);
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = $"SENT {d.SentNumber} je uklonjen iz automatike (u PUESC-u ostaje kako je).";

        return RedirectToPage();
    }

    public static string StatusLabel(SentDeclarationStatus s) => s switch
    {
        SentDeclarationStatus.NeedsData => "Nedostaju podaci",
        SentDeclarationStatus.Ready => "Čeka slanje",
        SentDeclarationStatus.Sent => "Poslato",
        SentDeclarationStatus.Confirmed => "Potvrđeno",
        SentDeclarationStatus.Rejected => "Odbijeno",
        SentDeclarationStatus.Failed => "Greška slanja",
        _ => s.ToString(),
    };

    public static string StatusClass(SentDeclarationStatus s) => s switch
    {
        SentDeclarationStatus.Confirmed => "is-ok",
        SentDeclarationStatus.Rejected or SentDeclarationStatus.Failed => "is-error",
        SentDeclarationStatus.NeedsData => "is-warning",
        _ => "is-info",
    };

    private async Task LoadAsync(CancellationToken ct)
    {
        var companyId = current.CompanyId!.Value;
        Settings = await db.SentSettings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId, ct) ?? new SentSettings { CompanyId = companyId };
        HasPassword = !string.IsNullOrEmpty(Settings.Password);

        var declarations = await db.SentDeclarations.AsNoTracking().Where(d => d.CompanyId == companyId)
            .OrderByDescending(d => d.CreatedAt).Take(300).ToListAsync(ct);
        var orderIds = declarations.Select(d => d.TransportOrderId).Distinct().ToList();
        var orders = await db.TransportOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => (o.OrderNumber, o.CustomerName), ct);
        var trips = (await db.Trips.AsNoTracking().Where(t => orderIds.Contains(t.TransportOrderId) && t.Status != TripStatus.Cancelled).ToListAsync(ct))
            .GroupBy(t => t.TransportOrderId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(t => t.Status == TripStatus.Active).ThenByDescending(t => t.CreatedAt).First().VehicleId);

        Vehicles = await db.Vehicles.AsNoTracking().Where(v => v.CompanyId == companyId && v.Status != VehicleStatus.Inactive)
            .OrderBy(v => v.Registration).ToListAsync(ct);
        var byId = Vehicles.ToDictionary(v => v.Id);

        Rows = declarations.Select(d =>
        {
            var o = orders.GetValueOrDefault(d.TransportOrderId);
            Vehicle? truck = trips.GetValueOrDefault(d.TransportOrderId) is { } vid ? byId.GetValueOrDefault(vid) : null;
            Vehicle? trailer = truck?.TrailerId is { } tid ? byId.GetValueOrDefault(tid) : null;
            return new Row(d, o.OrderNumber ?? "?", o.CustomerName, truck?.Registration, trailer?.Registration);
        }).ToList();

        Orders = await db.TransportOrders.AsNoTracking()
            .Where(o => o.CompanyId == companyId && o.Status != TransportOrderStatus.Cancelled && o.Status != TransportOrderStatus.Closed && o.Status != TransportOrderStatus.Delivered)
            .OrderByDescending(o => o.CreatedAt).Take(200)
            .Select(o => new ValueTuple<Guid, string>(o.Id, o.OrderNumber + " · " + o.CustomerName))
            .ToListAsync(ct);
    }

    private static SettingsInput ToInput(SentSettings s) => new()
    {
        Enabled = s.Enabled,
        UseTestEnvironment = s.UseTestEnvironment,
        Username = s.Username,
        CarrierName = s.CarrierName,
        IdentityType = s.IdentityType,
        IdentityNumber = s.IdentityNumber,
        Street = s.Street,
        HouseNumber = s.HouseNumber,
        City = s.City,
        PostalCode = s.PostalCode,
        Country = s.Country,
        FailoverEmail = s.FailoverEmail,
        SignerFirstName = s.SignerFirstName,
        SignerLastName = s.SignerLastName,
    };

    private void ClearOther(string prefix)
    {
        foreach (var key in ModelState.Keys.Where(k => k.StartsWith(prefix + ".", StringComparison.Ordinal)).ToList())
        {
            ModelState.Remove(key);
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
