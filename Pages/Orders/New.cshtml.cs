using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Pages.Orders;

/// <summary>
/// /orders/new (and ?id= to change one): the order form. The drivers with the vehicle each one
/// drives now come from the database with the page; the stops (added and removed while typing,
/// with place search) and saving stay in orders-new.js, which sends the same JSON the phone
/// sends to api/business/orders, so the order rules live in one place (IOrderService).
/// </summary>
public sealed class NewModel(IDriverService drivers, IVehicleService vehicles, IOrderService orders, ProMapCargo.Api.Services.Customers.CustomerService customers) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    public bool IsEdit => Id is not null;

    /// <summary>"PMC-2026-0001" when an order is changed.</summary>
    public string? OrderNumber { get; private set; }

    public string? SelectedDriverId { get; private set; }

    public IReadOnlyList<DriverOption> Drivers { get; private set; } = [];

    /// <summary>The active customers for the "Firma" field (name and currency).</summary>
    public IReadOnlyList<(string Name, string Currency)> Customers { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (Id is Guid id)
        {
            var details = await orders.OrderDetailsAsync(id, ct);
            if (details is null)
            {
                TempData["Toast.Error"] = "Nalog nije pronađen.";
                return RedirectToPage("/Orders/Index");
            }

            OrderNumber = details.Order.OrderNumber;
            SelectedDriverId = details.Order.DriverId?.ToString();
        }

        Drivers = await DriverOptionsAsync(ct);
        Customers = (await customers.ListAsync(null, false, ct)).Select(x => (x.Customer.Name, x.Customer.Currency)).ToList();
        return Page();
    }

    // A user who may write orders but not see the fleet gets the form without the driver list
    // (as before, when the API refused the list), not an error page.
    private async Task<IReadOnlyList<DriverOption>> DriverOptionsAsync(CancellationToken ct)
    {
        try
        {
            var registrations = (await vehicles.VehiclesAsync(ct)).ToDictionary(x => x.Id, x => x.Registration);
            return (await drivers.DriversAsync(ct))
                .Select(d => new DriverOption(
                    d.Id.ToString(),
                    d.FullName,
                    d.CurrentVehicleId is Guid vehicleId ? registrations.GetValueOrDefault(vehicleId) : null))
                .ToList();
        }
        catch (PermissionDeniedException)
        {
            return [];
        }
    }

    public sealed record DriverOption(string Id, string FullName, string? Registration)
    {
        public string Label => Registration is null ? FullName : $"{FullName} · {Registration}";
    }
}
