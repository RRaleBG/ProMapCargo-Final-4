using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services.Customers;

namespace ProMapCargo.Api.Pages.Customers;

public sealed class DetailsModel(CustomerService customers) : PageModel
{
    public CustomerDetails? Details { get; private set; }

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct)
    {
        Details = await customers.GetDetailsAsync(id, ct);
        return Details is null ? NotFound() : Page();
    }
}
