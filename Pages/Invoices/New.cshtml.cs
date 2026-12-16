using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Customers;
using ProMapCargo.Api.Services.Invoicing;

namespace ProMapCargo.Api.Pages.Invoices;

/// <summary>
/// /invoices/new: choose the customer (only those with delivered, not invoiced orders), tick its
/// orders, the VAT and the dates; InvoiceService issues the invoice.
/// </summary>
public sealed class NewModel(InvoiceService invoices, CustomerService customers) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Customer { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid? Order { get; set; }

    [BindProperty]
    public List<Guid> OrderIds { get; set; } = [];

    [BindProperty]
    public decimal VatRate { get; set; } = 20m;

    [BindProperty]
    public string? VatExemptionNote { get; set; }

    [BindProperty]
    public DateOnly? IssueDate { get; set; }

    [BindProperty]
    public DateOnly? ServiceDate { get; set; }

    [BindProperty]
    public string? Note { get; set; }

    public IReadOnlyList<(Guid Id, string Name, int Orders)> Customers { get; private set; } = [];

    public IReadOnlyList<InvoiceableOrder> Orders { get; private set; } = [];

    public Models.Customer? Chosen { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        await LoadAsync(ct);
        OrderIds = Orders.Select(x => x.Id).ToList();
        // A customer abroad: international transport, no VAT by default.
        VatRate = Chosen?.CountryCode is { } country && country != "RS" ? 0m : 20m;
        if (VatRate == 0) VatExemptionNote = InvoiceMath.InternationalTransportNote;
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        try
        {
            var invoice = await invoices.CreateAsync(new InvoiceRequest
            {
                CustomerId = Customer ?? Guid.Empty,
                OrderIds = OrderIds,
                VatRate = VatRate,
                VatExemptionNote = VatExemptionNote,
                IssueDate = IssueDate,
                ServiceDate = ServiceDate,
                Note = Note,
            }, ct);
            TempData["Toast.Success"] = $"Faktura {invoice.Number} je izdata.";
            return Redirect($"/invoices/{invoice.Id}");
        }
        catch (Exception ex) when (ex is ValidationException or ConflictException or NotFoundException or PermissionDeniedException)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            TempData["Toast.Error"] = ex.Message;
            await LoadAsync(ct);
            return Page();
        }
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        Customers = await invoices.CustomersToInvoiceAsync(ct);
        if (Customer is Guid id)
        {
            Chosen = await customers.GetAsync(id, ct);
            var invoiceableOrders = Chosen is null ? [] : await invoices.InvoiceableOrdersAsync(id, ct);
            Orders = Order is { } orderId ? invoiceableOrders.Where(x => x.Id == orderId).ToList() : invoiceableOrders;
        }
    }
}
