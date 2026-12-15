using System.Xml.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Services.Rmpd;
using ProMapCargo.Api.Services.Sent;

namespace ProMapCargo.Api.Pages.Dispatch;

/// <summary>/sent/rmpd/{id}/pdf: the RMPD confirmation on one sheet, as PUESC prints it; ?handler=File is the PDF itself.</summary>
[Authorize(Policy = "dispatch.manage")]
public sealed class RmpdDocumentModel(ProMapCargoDbContext db, ICurrentUserContext current, SentSecretProtector secrets) : PageModel
{
    public RmpdDocument Document { get; private set; } = null!;
    public Guid Id { get; private set; }

    /// <summary>The browser offers the title as the name of the PDF.</summary>
    public string FileName => string.Join(' ', new[] { Document.TruckNumber, Document.StartDate, Document.Number }.Where(x => !string.IsNullOrEmpty(x)));

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct) => await LoadAsync(id, ct) ?? Page();

    public async Task<IActionResult> OnGetFileAsync(Guid id, CancellationToken ct)
        => await LoadAsync(id, ct) ?? File(RmpdPdf.Render(Document), "application/pdf", FileName + ".pdf");

    /// <summary>Fills <see cref="Document"/>; a result instead when there is nothing to show.</summary>
    private async Task<IActionResult?> LoadAsync(Guid id, CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId) return Forbid();
        var d = await db.RmpdDeclarations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (d is null) return NotFound();
        if (d.RmpdNumber is null)
        {
            TempData["Toast.Warning"] = "PDF postoji tek kad prijava dobije RMPD broj.";
            return RedirectToPage("/Dispatch/Rmpd", new { id });
        }

        Id = id;
        var key = secrets.Reveal(d.CarrierKey);
        if (secrets.Reveal(d.ConfirmationXml) is { } xml)
        {
            Document = RmpdDocument.FromAnswer(XDocument.Parse(xml), key);
            return null;
        }

        var trip = (await RmpdAutomationService.LatestTripsAsync(db, [d.TransportOrderId], ct)).GetValueOrDefault(d.TransportOrderId);
        var vehicles = trip is null ? [] : await RmpdAutomationService.VehiclesAsync(db, [trip], ct);
        var truck = trip?.VehicleId is { } v ? vehicles.GetValueOrDefault(v) : null;
        var trailer = truck?.TrailerId is { } t ? vehicles.GetValueOrDefault(t) : null;
        var settings = await db.SentSettings.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == companyId, ct);
        var permit = d.PermitId is { } p ? await db.TransportPermits.AsNoTracking().FirstOrDefaultAsync(x => x.Id == p && x.CompanyId == companyId, ct) : null;
        Document = RmpdDocument.FromData(d, key, settings, trip, truck, trailer, permit);
        return null;
    }
}
