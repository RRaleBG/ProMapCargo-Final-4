using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services.Invoicing;

namespace ProMapCargo.Api.Pages.Invoices;

/// <summary>/invoices: invoices with their status and the receivables per customer (W4).</summary>
public sealed class IndexModel(InvoiceService invoices) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Status { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid? Customer { get; set; }

    public InvoiceBoard Board { get; private set; } = null!;

    public async Task OnGetAsync(CancellationToken ct)
        => Board = await invoices.BoardAsync(Status, Customer, ct);

    public async Task<IActionResult> OnGetResultsAsync(CancellationToken ct)
    {
        Board = await invoices.BoardAsync(Status, Customer, ct);
        return Partial("_InvoiceRows", this);
    }
}
