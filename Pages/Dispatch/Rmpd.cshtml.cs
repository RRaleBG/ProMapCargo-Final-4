using System.ComponentModel.DataAnnotations;
using System.Globalization;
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
/// /sent/rmpd/{id}: one RMPD notification. The order, truck, trailer, locator and dates are shown
/// from the trip; the dispatcher completes the rest. A notification registered on the PUESC portal
/// gets its number here by hand.
/// </summary>
[Authorize(Policy = "dispatch.manage")]
public sealed class RmpdModel(
    ProMapCargoDbContext db,
    ICurrentUserContext current,
    SentSecretProtector secrets,
    RmpdAutomationService automation) : PageModel
{
    public static readonly string[] IdentityTypes = ["BRAK", "NIP", "VAT UE", "INNY", "PESEL", "DO", "KS", "PJ", "PS"];

    public RmpdDeclaration Declaration { get; private set; } = new();
    public TransportOrder Order { get; private set; } = new();
    public Trip? Trip { get; private set; }
    public Vehicle? Truck { get; private set; }
    public Vehicle? Trailer { get; private set; }
    public bool SendingOn { get; private set; }
    public bool HasCarrierKey { get; private set; }
    public IReadOnlyList<TransportPermit> Permits { get; private set; } = [];

    public bool Closed => Declaration.Status is RmpdDeclarationStatus.Cancelled or RmpdDeclarationStatus.Completed;

    [BindProperty]
    public RmpdInput Input { get; set; } = new();

    public sealed class RmpdInput
    {
        public bool Loaded { get; set; } = true;
        [StringLength(2)] public string? CountryLoad { get; set; }
        [StringLength(2)] public string? CountryUnload { get; set; }
        public RmpdTransportType TransportType { get; set; }
        public RmpdPermitType PermitType { get; set; }
        public Guid? PermitId { get; set; }
        [StringLength(200)] public string? NotObligedLegalBase { get; set; }
        [Range(1, 2)] public int JourneyDirection { get; set; } = 1;
        [RegularExpression("^\\s*RMPD[0-9]{14}\\s*$", ErrorMessage = "RMPD broj: RMPD i 14 cifara.")] public string? PreviousRmpdNumber { get; set; }
        [StringLength(32)] public string? DocumentType { get; set; } = "CMR";
        [StringLength(32)] public string? DocumentNumber { get; set; }
        public DateOnly? StartDate { get; set; }
        public DateOnly? EndDate { get; set; }
        [StringLength(2)] public string? TruckCountry { get; set; }
        [StringLength(2)] public string? TrailerCountry { get; set; }
        [StringLength(5000)] public string? Comments { get; set; }
        public PartyInput Sender { get; set; } = new();
        public PartyInput Recipient { get; set; } = new();
        public PlaceInput Entry { get; set; } = new();
        public PlaceInput Exit { get; set; } = new();
        public PlaceInput StartInPoland { get; set; } = new();
        public PlaceInput EndInPoland { get; set; } = new();
    }

    public sealed class PartyInput
    {
        [StringLength(300)] public string? Name { get; set; }
        [StringLength(10)] public string? IdentityType { get; set; }
        [StringLength(32)] public string? IdentityNumber { get; set; }
        [StringLength(80)] public string? Street { get; set; }
        [StringLength(10)] public string? HouseNumber { get; set; }
        [StringLength(60)] public string? City { get; set; }
        [StringLength(9)] public string? PostalCode { get; set; }
        [StringLength(2)] public string? Country { get; set; }
    }

    /// <summary>
    /// A border crossing (Place, Road) or a place in Poland (Street...). Coordinates are text: the
    /// server's culture may use a decimal comma, the browser sends what was typed.
    /// </summary>
    public sealed class PlaceInput
    {
        [StringLength(255)] public string? Place { get; set; }
        [StringLength(32)] public string? Road { get; set; }
        [StringLength(80)] public string? Street { get; set; }
        [StringLength(10)] public string? HouseNumber { get; set; }
        [StringLength(60)] public string? City { get; set; }
        [StringLength(9)] public string? PostalCode { get; set; }
        [StringLength(2)] public string? Province { get; set; }
        [StringLength(20)] public string? Latitude { get; set; }
        [StringLength(20)] public string? Longitude { get; set; }
    }

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct)
    {
        if (!await LoadAsync(id, ct)) return NotFound();
        Input = ToInput(Declaration);
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(Guid id, CancellationToken ct)
    {
        if (!await LoadAsync(id, ct)) return NotFound();
        if (Closed) return RedirectToPage(new { id });

        CheckCoordinates("Entry", Input.Entry);
        CheckCoordinates("Exit", Input.Exit);
        CheckCoordinates("StartInPoland", Input.StartInPoland);
        CheckCoordinates("EndInPoland", Input.EndInPoland);
        if (Input.StartDate is { } a && Input.EndDate is { } b && b < a)
        {
            ModelState.AddModelError("Input.EndDate", "Kraj ne može biti pre početka.");
        }

        if (Input.PermitId is { } permitId && Permits.All(p => p.Id != permitId))
        {
            ModelState.AddModelError("Input.PermitId", "Dozvola nije pronađena.");
        }

        if (!ModelState.IsValid) return Page();

        var d = await db.RmpdDeclarations.FirstAsync(x => x.Id == id && x.CompanyId == current.CompanyId, ct);
        d.Loaded = Input.Loaded;
        d.CountryLoad = Code(Input.CountryLoad);
        d.CountryUnload = Code(Input.CountryUnload);
        d.TransportType = Input.TransportType;
        d.PermitType = Input.PermitType;
        d.PermitId = Input.PermitType == RmpdPermitType.NotObliged ? null : Input.PermitId;
        d.NotObligedLegalBase = Clean(Input.NotObligedLegalBase);
        d.JourneyDirection = Input.JourneyDirection;
        d.PreviousRmpdNumber = Code(Input.PreviousRmpdNumber);
        d.DocumentType = Code(Input.DocumentType) ?? "CMR";
        d.DocumentNumber = Clean(Input.DocumentNumber);
        d.StartDate = Input.StartDate;
        d.EndDate = Input.EndDate;
        d.TruckCountry = Code(Input.TruckCountry);
        d.TrailerCountry = Code(Input.TrailerCountry);
        d.Comments = Clean(Input.Comments);
        Apply(d.Sender, Input.Sender);
        Apply(d.Recipient, Input.Recipient);
        Apply(d.Entry, Input.Entry);
        Apply(d.Exit, Input.Exit);
        Apply(d.StartInPoland, Input.StartInPoland);
        Apply(d.EndInPoland, Input.EndInPoland);
        d.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await automation.RunOnceAsync(current.CompanyId, ct);

        TempData["Toast.Success"] = "Prijava je sačuvana; status je na vrhu strane.";
        return RedirectToPage(new { id });
    }

    /// <summary>Registered on the PUESC portal: the number (and key) from the confirmation.</summary>
    public async Task<IActionResult> OnPostNumberAsync(Guid id, string? number, string? key, CancellationToken ct)
    {
        var d = await db.RmpdDeclarations.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == current.CompanyId, ct);
        if (d is null) return NotFound();

        number = Code(number);
        key = Code(key);
        string? error =
            d.Status is RmpdDeclarationStatus.Cancelled or RmpdDeclarationStatus.Completed ? "Prijava je zatvorena."
            : d.Status == RmpdDeclarationStatus.Sent ? "Prijava je već poslata; broj stiže sa odgovorom RMPD-a."
            : !RmpdXmlBuilder.IsRmpdNumber(number) ? "RMPD broj: RMPD i 14 cifara."
            : key is not null && !SentXmlBuilder.IsCarrierKey(key) ? "Ključ prevoznika: KD- i 4 znaka (npr. KD-78CL)."
            : await db.RmpdDeclarations.AnyAsync(x => x.CompanyId == d.CompanyId && x.RmpdNumber == number && x.Id != id, ct) ? "Ovaj RMPD broj je već na drugoj prijavi."
            : null;
        if (error is not null)
        {
            TempData["Toast.Error"] = error;
            return RedirectToPage(new { id });
        }

        d.RmpdNumber = number;
        if (key is not null)
        {
            d.CarrierKey = secrets.Protect(key);
        }

        d.SentDataHash = RmpdPlanner.ManualHash;
        d.RegisteredAt ??= DateTimeOffset.UtcNow;
        d.Status = RmpdDeclarationStatus.Registered;
        d.StatusMessage = "Broj je upisan ručno; izmene prijavljujete na PUESC portalu.";
        d.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = $"RMPD broj {number} je upisan.";
        return RedirectToPage(new { id });
    }

    /// <summary>The same data once more, after a refusal or a timeout the dispatcher has checked.</summary>
    public async Task<IActionResult> OnPostResendAsync(Guid id, CancellationToken ct)
    {
        var d = await db.RmpdDeclarations.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == current.CompanyId, ct);
        if (d is null) return NotFound();
        if (d.Status is RmpdDeclarationStatus.Rejected or RmpdDeclarationStatus.Failed)
        {
            d.SentDataHash = null;
            d.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await automation.RunOnceAsync(current.CompanyId, ct);
            TempData["Toast.Success"] = "Prijava je ponovo obrađena; status je na vrhu strane.";
        }

        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostCancelAsync(Guid id, string? reason, CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId || !await db.RmpdDeclarations.AnyAsync(x => x.Id == id && x.CompanyId == companyId, ct)) return NotFound();
        try
        {
            TempData["Toast.Info"] = await automation.CancelAsync(companyId, id, Clean(reason) ?? "Prevoz se ne obavlja", ct);
        }
        catch (Exception e) when (e is PuescException or HttpRequestException || e is TaskCanceledException && !ct.IsCancellationRequested)
        {
            TempData["Toast.Error"] = "PUESC nije potvrdio prijem otkazivanja. Proverite prijavu na portalu. " + e.Message;
        }

        return RedirectToPage(new { id });
    }

    private async Task<bool> LoadAsync(Guid id, CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId) return false;
        var d = await db.RmpdDeclarations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (d is null) return false;

        Declaration = d;
        HasCarrierKey = d.CarrierKey is not null;
        Order = await db.TransportOrders.AsNoTracking().FirstAsync(o => o.Id == d.TransportOrderId, ct);
        Trip = (await RmpdAutomationService.LatestTripsAsync(db, [d.TransportOrderId], ct)).GetValueOrDefault(d.TransportOrderId);
        if (Trip is not null)
        {
            var vehicles = await RmpdAutomationService.VehiclesAsync(db, [Trip], ct);
            Truck = Trip.VehicleId is { } v ? vehicles.GetValueOrDefault(v) : null;
            Trailer = Truck?.TrailerId is { } t ? vehicles.GetValueOrDefault(t) : null;
        }

        SendingOn = await db.SentSettings.AnyAsync(s => s.CompanyId == companyId && s.Enabled, ct);
        Permits = await db.TransportPermits.AsNoTracking()
            .Where(p => p.CompanyId == companyId && (p.IsActive || p.Id == d.PermitId))
            .OrderBy(p => p.ValidTo == null).ThenBy(p => p.ValidTo).ToListAsync(ct);
        return true;
    }

    private void CheckCoordinates(string field, PlaceInput p)
    {
        if (!TryCoordinate(p.Latitude, out _)) ModelState.AddModelError($"Input.{field}.Latitude", "Geografska širina: broj, npr. 53.796254.");
        if (!TryCoordinate(p.Longitude, out _)) ModelState.AddModelError($"Input.{field}.Longitude", "Geografska dužina: broj, npr. 20.700168.");
    }

    private static bool TryCoordinate(string? text, out double? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v)) return false;
        value = v;
        return true;
    }

    private static double? Coordinate(string? text) => TryCoordinate(text, out var v) ? v : null;

    private static string? Text(double? value) => value?.ToString("0.######", CultureInfo.InvariantCulture);

    private static void Apply(RmpdParty p, PartyInput i)
    {
        p.Name = Clean(i.Name);
        p.IdentityType = Code(i.IdentityType);
        p.IdentityNumber = p.IdentityType == "BRAK" ? "BRAK" : Clean(i.IdentityNumber);
        p.Street = Clean(i.Street);
        p.HouseNumber = Clean(i.HouseNumber);
        p.City = Clean(i.City);
        p.PostalCode = Clean(i.PostalCode);
        p.Country = Code(i.Country);
    }

    private static void Apply(RmpdBorder b, PlaceInput i)
    {
        b.Place = Clean(i.Place);
        b.Road = Code(i.Road);
        b.Province = Clean(i.Province);
        b.Latitude = Coordinate(i.Latitude);
        b.Longitude = Coordinate(i.Longitude);
    }

    private static void Apply(RmpdPlace p, PlaceInput i)
    {
        p.Street = Clean(i.Street);
        p.HouseNumber = Clean(i.HouseNumber);
        p.City = Clean(i.City);
        p.PostalCode = Clean(i.PostalCode);
        p.Province = Clean(i.Province);
        p.Latitude = Coordinate(i.Latitude);
        p.Longitude = Coordinate(i.Longitude);
    }

    private static RmpdInput ToInput(RmpdDeclaration d) => new()
    {
        Loaded = d.Loaded,
        CountryLoad = d.CountryLoad,
        CountryUnload = d.CountryUnload,
        TransportType = d.TransportType,
        PermitType = d.PermitType,
        PermitId = d.PermitId,
        NotObligedLegalBase = d.NotObligedLegalBase,
        JourneyDirection = d.JourneyDirection,
        PreviousRmpdNumber = d.PreviousRmpdNumber,
        DocumentType = d.DocumentType,
        DocumentNumber = d.DocumentNumber,
        StartDate = d.StartDate,
        EndDate = d.EndDate,
        TruckCountry = string.IsNullOrWhiteSpace(d.TruckCountry) ? "RS" : d.TruckCountry,
        TrailerCountry = string.IsNullOrWhiteSpace(d.TrailerCountry) ? "RS" : d.TrailerCountry,
        Comments = d.Comments,
        Sender = Party(d.Sender),
        Recipient = Party(d.Recipient),
        Entry = Border(d.Entry),
        Exit = Border(d.Exit),
        StartInPoland = Place(d.StartInPoland),
        EndInPoland = Place(d.EndInPoland),
    };

    private static PartyInput Party(RmpdParty p) => new()
    {
        Name = p.Name, IdentityType = p.IdentityType, IdentityNumber = p.IdentityNumber, Street = p.Street,
        HouseNumber = p.HouseNumber, City = p.City, PostalCode = p.PostalCode, Country = p.Country,
    };

    private static PlaceInput Border(RmpdBorder b) => new()
    {
        Place = b.Place, Road = b.Road, Province = b.Province, Latitude = Text(b.Latitude), Longitude = Text(b.Longitude),
    };

    private static PlaceInput Place(RmpdPlace p) => new()
    {
        Street = p.Street, HouseNumber = p.HouseNumber, City = p.City, PostalCode = p.PostalCode,
        Province = p.Province, Latitude = Text(p.Latitude), Longitude = Text(p.Longitude),
    };

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Code(string? value) => Clean(value)?.ToUpperInvariant();
}
