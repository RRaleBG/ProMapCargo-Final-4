using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Invoicing;

namespace ProMapCargo.Api.Pages.Invoices;

/// <summary>/invoices/{id}: the invoice as an A4 sheet (print or "Sačuvaj kao PDF"), with paid / cancel.</summary>
public sealed class DetailsModel(InvoiceService invoices) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid InvoiceId { get; set; }

    public InvoiceDocument Document { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await invoices.DocumentAsync(InvoiceId, ct) is not { } document)
        {
            return NotFound();
        }

        Document = document;
        return Page();
    }

    public Task<IActionResult> OnPostPaidAsync(DateOnly? paidDate, CancellationToken ct)
        => ChangeAsync(InvoiceStatus.Paid, paidDate, "Faktura je označena kao plaćena.", ct);

    public Task<IActionResult> OnPostUnpaidAsync(CancellationToken ct)
        => ChangeAsync(InvoiceStatus.Issued, null, "Plaćanje je poništeno; faktura je ponovo otvorena.", ct);

    public Task<IActionResult> OnPostCancelAsync(CancellationToken ct)
        => ChangeAsync(InvoiceStatus.Cancelled, null, "Faktura je stornirana; njeni nalozi mogu na novu fakturu.", ct);

    private async Task<IActionResult> ChangeAsync(InvoiceStatus status, DateOnly? paidDate, string message, CancellationToken ct)
    {
        try
        {
            await invoices.SetStatusAsync(InvoiceId, status, paidDate, ct);
            TempData["Toast.Success"] = message;
        }
        catch (Exception ex) when (ex is ConflictException or NotFoundException or PermissionDeniedException)
        {
            TempData["Toast.Error"] = ex.Message;
        }

        return Redirect($"/invoices/{InvoiceId}");
    }
}
