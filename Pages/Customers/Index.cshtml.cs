using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services.Customers;

namespace ProMapCargo.Api.Pages.Customers;

/// <summary>
/// /customers: the customer register (W3), rendered by the server. The search is a GET form;
/// while typing, js/core/live-search.js asks handler Results for the rows (partial _CustomerRows).
/// </summary>
public sealed class IndexModel(CustomerService customers) : PageModel
{
    [BindProperty(SupportsGet = true, Name = "q")]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public bool Inactive { get; set; }

    public IReadOnlyList<CustomerRow> Rows { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct)
        => Rows = await customers.ListAsync(Search, Inactive, ct);

    public async Task<IActionResult> OnGetResultsAsync(CancellationToken ct)
    {
        Rows = await customers.ListAsync(Search, Inactive, ct);
        return Partial("_CustomerRows", this);
    }
}
