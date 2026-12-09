using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Pages.Orders;

/// <summary>/orders/tracking?id=: the customer's tracking link of an order (W5): make, copy, revoke.</summary>
public sealed class TrackingModel(OrderTrackingService tracking, ProMapCargoDbContext db, ICurrentUserContext current, IConfiguration configuration) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid Id { get; set; }

    [BindProperty]
    public int Days { get; set; } = OrderTrackingService.DefaultDays;

    public TransportOrder? Order { get; private set; }

    public OrderTrackingLink? Link { get; private set; }

    // The address the client opens: the public one (App:PublicOrigin, PUBLIC_ORIGIN in .env, e.g.
    // https://desktop.tail862c05.ts.net), not the one this page was opened by (http://localhost:8080
    // on the PC gave the client a link only the PC can open).
    public string? LinkUrl => Link is null ? null : $"{PublicOrigin}/t/{Link.Token}";

    private string PublicOrigin => configuration["App:PublicOrigin"] is { Length: > 0 } origin
        ? origin.TrimEnd('/')
        : $"{Request.Scheme}://{Request.Host}";

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!await LoadAsync(ct)) return RedirectToPage("/Orders/Index");
        return Page();
    }

    public async Task<IActionResult> OnPostCreateAsync(CancellationToken ct)
    {
        try
        {
            await tracking.CreateAsync(Id, Days, ct);
            TempData["Toast.Success"] = "Link za praćenje je spreman. Kopirajte ga i pošaljite klijentu.";
        }
        catch (Exception ex) when (ex is NotFoundException or PermissionDeniedException)
        {
            TempData["Toast.Error"] = ex.Message;
        }

        return Redirect($"/orders/tracking?id={Id}");
    }

    public async Task<IActionResult> OnPostRevokeAsync(CancellationToken ct)
    {
        await tracking.RevokeAsync(Id, ct);
        TempData["Toast.Success"] = "Link je povučen; klijent ga više ne može otvoriti.";
        return Redirect($"/orders/tracking?id={Id}");
    }

    private async Task<bool> LoadAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid companyId) return false;
        Order = await db.TransportOrders.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == Id, ct);
        if (Order is null) return false;
        Link = await tracking.ActiveLinkAsync(Id, ct);
        return true;
    }
}
