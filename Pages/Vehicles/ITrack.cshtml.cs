using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Fleet;

namespace ProMapCargo.Api.Pages.Vehicles;

/// <summary>
/// /vehicles/itrack: the company's iTrack share links. A pasted link is checked against iTrack
/// (sign-in, shared vehicles) and stored; its vehicles and drivers appear in the system on the
/// next read (right away) and stay live every 15 seconds.
/// </summary>
public sealed class ITrackModel(ProMapCargoDbContext db, ICurrentUserContext current, ITrackSyncService itrack, TelematicsTokenProtector tokens) : PageModel
{
    public IReadOnlyList<LinkRow> Links { get; private set; } = [];

    [BindProperty]
    public LinkInput Input { get; set; } = new();

    /// <summary>False on a run outside Docker: links are added and read by the Docker API only.</summary>
    public bool SyncEnabled => itrack.Enabled;

    public sealed record LinkRow(Guid Id, string? Label, string TokenTail, bool IsActive, DateTimeOffset CreatedAt, DateTimeOffset? LastSyncAt, string? LastError, int VehicleCount, IReadOnlyList<string> Vehicles, IReadOnlyList<VehicleFeed> Feeds);

    /// <summary>What a vehicle of the link last sent: its position, and its sensors (fuel, FMS km), which come only with the ignition on.</summary>
    public sealed record VehicleFeed(string Name, DateTimeOffset? PositionAt, DateTimeOffset? SensorsAt)
    {
        public bool SensorsStale => PositionAt is { } position && (SensorsAt is null || position - SensorsAt.Value > TimeSpan.FromHours(24));
    }

    public sealed class LinkInput
    {
        [Required(ErrorMessage = "Nalepite iTrack link za deljenje.")]
        [Display(Name = "iTrack link")]
        public string Link { get; set; } = "";

        [StringLength(200)]
        [Display(Name = "Naziv")]
        public string? Label { get; set; }
    }

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (current.CompanyId is null) return Forbid();
        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostAddAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId) return Forbid();
        if (!itrack.Enabled)
        {
            // Its token would be encrypted with this server's keys, which the Docker API cannot read.
            ModelState.AddModelError("Input.Link", "Linkove dodajte na glavnom serveru (Docker): ovde iTrack čitanje nije uključeno.");
        }

        var token = ITrackSyncService.TokenFromLink(Input.Link);
        if (ModelState.IsValid && token is null)
        {
            ModelState.AddModelError("Input.Link", "To nije iTrack link za deljenje (share.m.itrack.hu/tracking?t=...).");
        }

        var tokenHash = token is null ? "" : TelematicsTokenProtector.Hash(token);
        if (ModelState.IsValid && await db.TelematicsLinks.AnyAsync(x => x.CompanyId == companyId && (x.TokenHash == tokenHash || x.Token == token), ct))
        {
            ModelState.AddModelError("Input.Link", "Ovaj link je već dodat.");
        }

        ITrackSyncService.LinkCheck? check = null;
        if (ModelState.IsValid)
        {
            check = await itrack.CheckAsync(token!, ct);
            if (!check.Ok)
            {
                ModelState.AddModelError("Input.Link", check.Error ?? "iTrack ne prihvata ovaj link.");
            }
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync(ct);
            return Page();
        }

        db.TelematicsLinks.Add(new TelematicsLink
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Provider = ITrackSyncService.Provider,
            Token = tokens.Protect(token!),
            TokenHash = tokenHash,
            TokenTail = TelematicsTokenProtector.Tail(token!),
            Label = string.IsNullOrWhiteSpace(Input.Label) ? string.Join(", ", check!.Names) : Input.Label.Trim(),
            CreatedByUserId = current.UserId,
            VehicleCount = check!.Vehicles,
        });
        await db.SaveChangesAsync(ct);

        // Vehicles and drivers of the link right away, not only on the next 15-second read.
        await itrack.SyncAllAsync(ct);
        TempData["Toast.Success"] = check.Vehicles == 1
            ? $"Link je dodat: vozilo {check.Names.FirstOrDefault()} je u sistemu."
            : $"Link je dodat: {check.Vehicles} vozila su u sistemu.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostToggleAsync(Guid id, CancellationToken ct)
    {
        var link = await FindAsync(id, ct);
        if (link is null) return NotFound();
        link.IsActive = !link.IsActive;
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = link.IsActive ? "Praćenje je uključeno." : "Praćenje je pauzirano.";
        return RedirectToPage();
    }

    /// <summary>Removes the link; its vehicles, drivers and stored positions stay.</summary>
    public async Task<IActionResult> OnPostDeleteAsync(Guid id, CancellationToken ct)
    {
        var link = await FindAsync(id, ct);
        if (link is null) return NotFound();
        await db.VehicleTelematics.Where(x => x.LinkId == link.Id).ExecuteDeleteAsync(ct);
        db.TelematicsLinks.Remove(link);
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = "Link je uklonjen. Vozila i istorija pozicija ostaju.";
        return RedirectToPage();
    }

    private Task<TelematicsLink?> FindAsync(Guid id, CancellationToken ct) =>
        db.TelematicsLinks.SingleOrDefaultAsync(x => x.Id == id && x.CompanyId == current.CompanyId, ct);

    private async Task LoadAsync(CancellationToken ct)
    {
        var companyId = current.CompanyId;
        var links = await db.TelematicsLinks.AsNoTracking().Where(x => x.CompanyId == companyId).OrderBy(x => x.CreatedAt).ToListAsync(ct);
        var linkIds = links.Select(x => x.Id).ToList();
        var vehicles = await db.VehicleTelematics.AsNoTracking().Where(x => linkIds.Contains(x.LinkId))
            .Select(x => new { x.LinkId, x.ExternalName, x.DriverName, x.FixAt, x.MeasuresJson }).ToListAsync(ct);
        Links = links.Select(x => new LinkRow(
            x.Id, x.Label, x.TokenTail.Length > 0 ? $"…{x.TokenTail}" : TelematicsTokenProtector.IsProtected(x.Token) ? "…" : $"…{TelematicsTokenProtector.Tail(x.Token)}", x.IsActive, x.CreatedAt, x.LastSyncAt, x.LastError, x.VehicleCount,
            vehicles.Where(v => v.LinkId == x.Id).Select(v => v.DriverName is null ? v.ExternalName : $"{v.ExternalName} · {v.DriverName}").ToList(),
            vehicles.Where(v => v.LinkId == x.Id).Select(v => new VehicleFeed(v.ExternalName, v.FixAt, NewestSensor(v.MeasuresJson))).ToList()))
            .ToList();
    }

    private static DateTimeOffset? NewestSensor(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            return document.RootElement.EnumerateArray()
                .Select(x => x.TryGetProperty("at", out var at) && at.ValueKind == System.Text.Json.JsonValueKind.String && DateTimeOffset.TryParse(at.GetString(), out var value) ? value : (DateTimeOffset?)null)
                .Max();
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
