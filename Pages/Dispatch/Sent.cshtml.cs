using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Rmpd;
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
    SentAutomationService automation,
    RmpdAutomationService rmpd) : PageModel
{
    public SentSettings Settings { get; private set; } = new();
    public bool HasPassword { get; private set; }
    public IReadOnlyList<Row> Rows { get; private set; } = [];
    public IReadOnlyList<(Guid Id, string Label)> Orders { get; private set; } = [];
    public IReadOnlyList<Vehicle> Vehicles { get; private set; } = [];
    public IReadOnlyList<TransporterProfile> Transporters { get; private set; } = [];

    public IReadOnlyList<RmpdRow> RmpdRows { get; private set; } = [];
    public IReadOnlyList<TransportPermit> Permits { get; private set; } = [];

    public sealed record RmpdRow(RmpdDeclaration Declaration, string OrderNumber, string? Customer, string? Truck, string? Trailer);

    public sealed class PermitInput
    {
        public RmpdPermitType Type { get; set; } = RmpdPermitType.RoadPermission;

        [Required(ErrorMessage = "Unesite broj dozvole.")]
        [StringLength(32, ErrorMessage = "Broj dozvole: najviše 32 znaka.")]
        public string Number { get; set; } = "";

        [Required(ErrorMessage = "Unesite državu.")]
        [RegularExpression("^\\s*[A-Za-z]{2}\\s*$", ErrorMessage = "Država: dvoslovna oznaka (npr. RS).")]
        public string Country { get; set; } = "RS";

        [Required(ErrorMessage = "Unesite od kada važi.")]
        public DateOnly? ValidFrom { get; set; }

        public DateOnly? ValidTo { get; set; }
        public bool SingleUse { get; set; }
    }

    [BindProperty]
    public PermitInput Permit { get; set; } = new();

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
        public Guid? TransporterProfileId { get; set; }
        [StringLength(300)] public string? CarrierName { get; set; }
        [StringLength(10)] public string? IdentityType { get; set; } = "INNY";
        [RegularExpression("^\\s*\\d{9}\\s*$", ErrorMessage = "Srpski PIB mora imati 9 cifara.")]
        [StringLength(32)] public string? IdentityNumber { get; set; }
        [StringLength(80)] public string? Street { get; set; }
        [StringLength(10)] public string? HouseNumber { get; set; }
        [StringLength(60)] public string? City { get; set; }
        [StringLength(9)] public string? PostalCode { get; set; }
        [RegularExpression("^\\s*RS\\s*$", ErrorMessage = "Prevoznik na ovoj aplikaciji mora biti registrovan u Srbiji (RS).")]
        [StringLength(2, MinimumLength = 2, ErrorMessage = "Država prevoznika mora biti RS.")] public string? Country { get; set; } = "RS";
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
        Setup.TransporterProfileId ??= Transporters.FirstOrDefault()?.Id;
        return Page();
    }

    public async Task<IActionResult> OnPostSettingsAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId) return Forbid();
        Transporters = await TransporterProfileDefaults.EnsureAsync(db, companyId, ct);
        ClearOther(nameof(Input));
        ClearOther(nameof(Permit));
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

        var transporter = Transporters.FirstOrDefault(x => x.Id == Setup.TransporterProfileId);
        if (transporter is null)
        {
            ModelState.AddModelError("Setup.TransporterProfileId", "Izaberite prevoznika.");
            await LoadAsync(ct);
            return Page();
        }

        s.Enabled = Setup.Enabled;
        s.UseTestEnvironment = Setup.UseTestEnvironment;
        s.Username = Clean(Setup.Username);
        if (!string.IsNullOrWhiteSpace(Setup.Password))
        {
            s.Password = secrets.Protect(Setup.Password);
        }

        s.TransporterProfileId = transporter.Id;
        s.CarrierName = transporter.LegalName ?? transporter.Name;
        s.IdentityType = "INNY";
        s.IdentityNumber = transporter.TaxNumber;
        s.Street = transporter.Address;
        s.HouseNumber = null;
        s.City = transporter.City;
        s.PostalCode = transporter.PostalCode;
        s.Country = "RS";
        s.FailoverEmail = transporter.Email;
        s.SignerFirstName = transporter.SignerFirstName;
        s.SignerLastName = transporter.SignerLastName;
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
        Setup.IdentityType = "INNY";
        Setup.IdentityNumber = company.TaxNumber;
        Setup.City = company.City;
        Setup.PostalCode = company.PostalCode;
        Setup.Country = "RS";
        Setup.Street = company.Address;
        return Page();
    }

    public async Task<IActionResult> OnPostAddAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId)
            return Forbid();

        ClearOther(nameof(Setup));
        ClearOther(nameof(Permit));

        // An empty field is bound as null; ModelState already carries its message.
        var number = Clean(Input.SentNumber)?.ToUpperInvariant() ?? "";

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
            // Otherwise the settings form comes back empty and the next save would wipe the account.
            Setup = ToInput(Settings);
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

    /// <summary>"Nova RMPD prijava": filled from the order, then completed on its own page.</summary>
    public async Task<IActionResult> OnPostRmpdAsync(Guid? orderId, CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId)
            return Forbid();

        if (orderId is not { } id || !await db.TransportOrders.AnyAsync(o => o.Id == id && o.CompanyId == companyId, ct))
        {
            TempData["Toast.Error"] = "Izaberite nalog za RMPD prijavu.";
            return RedirectToPage();
        }

        var d = await RmpdAutomationService.OpenForOrderAsync(db, companyId, id, automatic: false, ct);
        return RedirectToPage("/Dispatch/Rmpd", new { id = d.Id });
    }

    public async Task<IActionResult> OnPostPermitAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId)
            return Forbid();

        ClearOther(nameof(Setup));
        ClearOther(nameof(Input));
        if (Permit.Type == RmpdPermitType.NotObliged)
        {
            ModelState.AddModelError("Permit.Type", "Izaberite vrstu dozvole.");
        }

        if (Permit.ValidFrom is { } from && Permit.ValidTo is { } to && to < from)
        {
            ModelState.AddModelError("Permit.ValidTo", "Kraj važenja ne može biti pre početka.");
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync(ct);
            Setup = ToInput(Settings);
            return Page();
        }

        db.TransportPermits.Add(new TransportPermit
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Type = Permit.Type,
            Number = Permit.Number.Trim(),
            Country = Permit.Country.Trim().ToUpperInvariant(),
            ValidFrom = Permit.ValidFrom!.Value,
            ValidTo = Permit.ValidTo,
            SingleUse = Permit.SingleUse,
        });
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = $"Dozvola {Permit.Number.Trim()} je dodata.";
        return RedirectToPage(null, null, "dozvole");
    }

    /// <summary>A permit stays on the notifications that used it; here it only leaves the choice.</summary>
    public async Task<IActionResult> OnPostPermitOffAsync(Guid id, CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId)
            return Forbid();

        var permit = await db.TransportPermits.FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == companyId, ct);
        if (permit is null)
            return NotFound();

        permit.IsActive = false;
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = $"Dozvola {permit.Number} je povučena iz izbora.";
        return RedirectToPage(null, null, "dozvole");
    }

    public async Task<IActionResult> OnPostSendNowAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId)
            return Forbid();

        await automation.RunOnceAsync(companyId, ct);
        await rmpd.RunOnceAsync(companyId, ct);

        var rmpdOpen = await db.RmpdDeclarations.AsNoTracking().Where(d => d.CompanyId == companyId
            && d.Status != RmpdDeclarationStatus.Cancelled && d.Status != RmpdDeclarationStatus.Completed).Select(d => d.Status).ToListAsync(ct);
        var sentOpen = await db.SentDeclarations.AsNoTracking().CountAsync(d => d.CompanyId == companyId && d.Status != SentDeclarationStatus.Confirmed, ct);
        var sending = await db.SentSettings.AnyAsync(s => s.CompanyId == companyId && s.Enabled, ct);
        TempData[sending ? "Toast.Success" : "Toast.Info"] = CheckedText(rmpdOpen, sentOpen, sending);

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

    /// <summary>What "Proveri i pošalji sada" found, in plain words.</summary>
    public static string CheckedText(IReadOnlyCollection<RmpdDeclarationStatus> rmpd, int sent, bool sending)
    {
        var text = rmpd.Count == 0 && sent == 0
            ? "Nema otvorenih prijava."
            : $"Otvorene prijave: RMPD {rmpd.Count}, SENT {sent}.";
        var incomplete = rmpd.Count(s => s == RmpdDeclarationStatus.NeedsData);
        if (incomplete > 0)
        {
            text += $" Podaci nedostaju na {incomplete} RMPD; kliknite „Otvori” u tabeli „RMPD prijave prevoza”.";
        }

        return sending ? text : text + " Ništa nije poslato: slanje u PUESC nije uključeno.";
    }

    public static string RmpdStatusLabel(RmpdDeclarationStatus s) => s switch
    {
        RmpdDeclarationStatus.NeedsData => "Nedostaju podaci",
        RmpdDeclarationStatus.Ready => "Čeka slanje",
        RmpdDeclarationStatus.Sent => "Poslato",
        RmpdDeclarationStatus.Registered => "Registrovano",
        RmpdDeclarationStatus.Rejected => "Odbijeno",
        RmpdDeclarationStatus.Failed => "Greška slanja",
        RmpdDeclarationStatus.Cancelled => "Otkazano",
        RmpdDeclarationStatus.Completed => "Završeno",
        _ => s.ToString(),
    };

    public static string RmpdStatusClass(RmpdDeclarationStatus s) => s switch
    {
        RmpdDeclarationStatus.Registered or RmpdDeclarationStatus.Completed => "is-ok",
        RmpdDeclarationStatus.Rejected or RmpdDeclarationStatus.Failed => "is-error",
        RmpdDeclarationStatus.NeedsData => "is-warning",
        _ => "is-info",
    };

    public static string TransportTypeLabel(RmpdTransportType t) => t switch
    {
        RmpdTransportType.Transit => "Tranzit kroz Poljsku",
        RmpdTransportType.ThirdCountry => "Treća zemlja",
        RmpdTransportType.Cabotage => "Kabotaža",
        _ => "Bilateralni",
    };

    public static string PermitTypeLabel(RmpdPermitType t) => t switch
    {
        RmpdPermitType.EkmtPermission => "CEMT / EKMT dozvola",
        RmpdPermitType.Cabotage => "Dozvola za kabotažu",
        RmpdPermitType.NotObliged => "Dozvola nije potrebna",
        _ => "Bilateralna dozvola",
    };

    private async Task LoadAsync(CancellationToken ct)
    {
        var companyId = current.CompanyId!.Value;
        var notifications = await db.RmpdDeclarations.AsNoTracking().Where(d => d.CompanyId == companyId)
            .OrderByDescending(d => d.CreatedAt).Take(200).ToListAsync(ct);
        var rmpdOrderIds = notifications.Select(d => d.TransportOrderId).Distinct().ToList();
        var rmpdOrders = await db.TransportOrders.AsNoTracking().Where(o => rmpdOrderIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => (o.OrderNumber, o.CustomerName), ct);
        var rmpdTrips = await RmpdAutomationService.LatestTripsAsync(db, rmpdOrderIds, ct);
        var rmpdVehicles = await RmpdAutomationService.VehiclesAsync(db, rmpdTrips.Values, ct);
        RmpdRows = notifications.Select(d =>
        {
            var o = rmpdOrders.GetValueOrDefault(d.TransportOrderId);
            var truck = rmpdTrips.GetValueOrDefault(d.TransportOrderId)?.VehicleId is { } v ? rmpdVehicles.GetValueOrDefault(v) : null;
            var trailer = truck?.TrailerId is { } t ? rmpdVehicles.GetValueOrDefault(t) : null;
            return new RmpdRow(d, o.OrderNumber ?? "?", o.CustomerName, truck?.Registration, trailer?.Registration);
        }).ToList();
        Permits = await db.TransportPermits.AsNoTracking().Where(p => p.CompanyId == companyId && p.IsActive)
            .OrderBy(p => p.ValidTo == null).ThenBy(p => p.ValidTo).ToListAsync(ct);
        Settings = await db.SentSettings.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == companyId, ct) ?? new SentSettings { CompanyId = companyId };
        Transporters = await TransporterProfileDefaults.EnsureAsync(db, companyId, ct);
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
        TransporterProfileId = s.TransporterProfileId,
        CarrierName = s.CarrierName,
        IdentityType = string.IsNullOrWhiteSpace(s.IdentityType) ? "INNY" : s.IdentityType,
        IdentityNumber = s.IdentityNumber,
        Street = s.Street,
        HouseNumber = s.HouseNumber,
        City = s.City,
        PostalCode = s.PostalCode,
        Country = string.IsNullOrWhiteSpace(s.Country) ? "RS" : s.Country,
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
