using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Transport;

namespace ProMapCargo.Api.Pages.Settings;

/// <summary>
/// /settings/tolls: the company's toll rates in EUR per km and country, optionally per axles and
/// emission class. "Kalkulacija ture" uses the most specific rate for the chosen vehicle; a
/// country without a rate here keeps the server's estimate.
/// </summary>
public sealed class TollsModel(ProMapCargoDbContext db, ICurrentUserContext current, AuditWriter audit) : PageModel
{
    public IReadOnlyList<TollRate> Rates { get; private set; } = [];

    /// <summary>The server's estimate per country (shown next to the company's rate).</summary>
    public IReadOnlyDictionary<string, decimal> Defaults { get; } = TripCalculationService.DefaultTolls;

    [BindProperty]
    public RateInput Input { get; set; } = new();

    public sealed class RateInput
    {
        [Required(ErrorMessage = "Unesite državu.")]
        [RegularExpression("^\\s*[A-Za-z]{2}\\s*$", ErrorMessage = "Država: dvoslovna oznaka (npr. HU).")]
        public string CountryCode { get; set; } = "";

        [Range(2, 5, ErrorMessage = "Osovine: 2, 3, 4 ili 5 (5 i više).")]
        public int? Axles { get; set; }

        [StringLength(20)]
        public string? EmissionClass { get; set; }

        /// <summary>Text, read with a dot or a comma: the culture of the server must not change 0.15 into 15.</summary>
        [Required(ErrorMessage = "Unesite stopu.")]
        [StringLength(12)]
        public string EurPerKm { get; set; } = "";

        [StringLength(500)]
        public string? Note { get; set; }
    }

    private bool Allowed => current.CompanyId is not null
        && (User.IsInRole("Administrator") || current.Can("orders.manage") || current.Can("dispatch.manage") || current.Can("finance.manage"));

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!Allowed) return Forbid();
        await LoadAsync(ct);
        return Page();
    }

    /// <summary>Adds the rate, or changes the one for the same country, axles and class.</summary>
    public async Task<IActionResult> OnPostSaveAsync(CancellationToken ct)
    {
        if (!Allowed) return Forbid();
        if (!TryRate(Input.EurPerKm, out var eurPerKm))
        {
            ModelState.AddModelError("Input.EurPerKm", "Stopa: broj od 0 do 10 EUR po km (npr. 0,15).");
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync(ct);
            return Page();
        }

        var companyId = current.CompanyId!.Value;
        var country = Input.CountryCode.Trim().ToUpperInvariant();
        var emission = TollRates.NormalizeEmission(Input.EmissionClass);
        var rate = (await db.TollRates.Where(x => x.CompanyId == companyId && x.CountryCode == country && x.Axles == Input.Axles).ToListAsync(ct))
            .FirstOrDefault(x => TollRates.NormalizeEmission(x.EmissionClass) == emission);
        var old = rate is null ? null : new { rate.EurPerKm, rate.Note };
        if (rate is null)
        {
            rate = new TollRate { Id = Guid.NewGuid(), CompanyId = companyId, CountryCode = country, Axles = Input.Axles, EmissionClass = emission };
            db.TollRates.Add(rate);
        }

        rate.EurPerKm = eurPerKm;
        rate.Note = string.IsNullOrWhiteSpace(Input.Note) ? null : Input.Note.Trim();
        rate.UpdatedAt = DateTimeOffset.UtcNow;
        audit.Add(old is null ? "TollRate.Create" : "TollRate.Update", nameof(TollRate), rate.Id,
            new { rate.CountryCode, rate.Axles, rate.EmissionClass, rate.EurPerKm }, old);
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = $"Putarina za {country} ({Describe(rate)}) je sačuvana.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(Guid id, CancellationToken ct)
    {
        if (!Allowed) return Forbid();
        var companyId = current.CompanyId!.Value;
        var rate = await db.TollRates.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (rate is null) return NotFound();

        db.TollRates.Remove(rate);
        audit.Add("TollRate.Delete", nameof(TollRate), rate.Id, null, new { rate.CountryCode, rate.Axles, rate.EmissionClass, rate.EurPerKm });
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = $"Putarina za {rate.CountryCode} ({Describe(rate)}) je uklonjena; važi procena servera.";
        return RedirectToPage();
    }

    public static bool TryRate(string? text, out decimal rate)
        => decimal.TryParse(text?.Trim().Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out rate)
            && rate is >= 0 and <= 10;

    public static string Describe(TollRate rate)
        => (rate.Axles, rate.EmissionClass) switch
        {
            (null, null) => "sva vozila",
            ({ } a, null) => Axles(a),
            (null, { } e) => e,
            ({ } a, { } e) => $"{Axles(a)}, {e}",
        };

    private static string Axles(int axles) => axles >= 5 ? "5+ osovina" : $"{axles} osovine";

    private async Task LoadAsync(CancellationToken ct)
    {
        var companyId = current.CompanyId!.Value;
        Rates = await db.TollRates.AsNoTracking().Where(x => x.CompanyId == companyId)
            .OrderBy(x => x.CountryCode).ThenBy(x => x.Axles).ThenBy(x => x.EmissionClass)
            .ToListAsync(ct);
    }
}
