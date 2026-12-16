using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Pages.Finance;

/// <summary>
/// Finansije: the server renders the counters, the active and the previous trip, the fuel card,
/// the balance and the cost ledger (FinanceQueries.BoardAsync), in the driver's view or, with
/// ?mode=dispatch, for all drivers. Everything goes through this model: "Novi trošak" is a form
/// posted to handler Cost (with the receipt), Odobri / Odbij to handler Review, the ledger as CSV
/// from handler Export; after a change the page is rendered again with a message. The page
/// script only opens the form, shows the fuel fields and filters the ledger.
/// </summary>
public sealed class IndexModel(FinanceQueries finance, IFinanceService costs) : PageModel
{
    public FinanceBoard Board { get; private set; } = null!;

    /// <summary>"Novi trošak": the fields of CostForm, the date as typed (Belgrade time).</summary>
    [BindProperty]
    public CostForm NewCost { get; set; } = new();

    [BindProperty]
    public string? NewCostAt { get; set; }

    public async Task<IActionResult> OnPostCostAsync(string? mode, Guid? driverId, CancellationToken ct)
    {
        try
        {
            NewCost.IncurredAt = LocalTime(NewCostAt);
            if (!string.Equals(NewCost.Category, "Fuel", StringComparison.OrdinalIgnoreCase))
            {
                (NewCost.Quantity, NewCost.UnitPrice, NewCost.OdometerKm, NewCost.VehicleId) = (null, null, null, null);
            }

            if (string.Equals(NewCost.PaymentMethod, "cash", StringComparison.OrdinalIgnoreCase))
            {
                NewCost.CardLabel = null;
            }

            if (NewCost.Id is Guid editId)
            {
                await costs.UpdateCostAsync(editId, NewCost, ct);
                TempData["Toast.Success"] = "Trošak je izmenjen i vraćen na proveru.";
            }
            else
            {
                await costs.AddCostAsync(NewCost, ct);
                TempData["Toast.Success"] = "Trošak je sačuvan.";
            }
        }
        catch (Exception ex) when (ex is ValidationException or PermissionDeniedException or NotFoundException)
        {
            TempData["Toast.Error"] = $"Trošak nije sačuvan: {ex.Message}";
        }

        return RedirectToPage(new { mode, driverId });
    }

    /// <summary>Odobri / Odbij of a cost in the ledger or the "Za proveru" list.</summary>
    public async Task<IActionResult> OnPostReviewAsync(Guid id, string status, string? mode, Guid? driverId, CancellationToken ct)
    {
        try
        {
            await costs.SetStatusAsync(id, new CostStatusRequest(status), ct);
            TempData["Toast.Success"] = status == "Approved" ? "Trošak je odobren." : status == "Rejected" ? "Trošak je odbijen." : "Status troška je promenjen.";
        }
        catch (PermissionDeniedException)
        {
            TempData["Toast.Error"] = "Odobravanje troškova je dozvoljeno dispečeru, knjigovođi i administratoru.";
        }
        catch (Exception ex) when (ex is ValidationException or NotFoundException)
        {
            TempData["Toast.Error"] = $"Status troška nije promenjen: {ex.Message}";
        }

        return RedirectToPage(new { mode, driverId });
    }

    // The date field is in Belgrade time (the company's), whatever the server's own time zone.
    private static DateTimeOffset? LocalTime(string? value)
    {
        if (!DateTime.TryParseExact(value, ["yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            return null;
        }

        var belgrade = DisplayFormat.Local(DateTimeOffset.UtcNow).Offset;
        var at = new DateTimeOffset(local, DisplayFormat.Local(new DateTimeOffset(local, belgrade)).Offset);
        return at > DateTimeOffset.UtcNow ? DateTimeOffset.UtcNow : at;
    }

    public async Task OnGetAsync(string? mode, CancellationToken ct, Guid? driverId = null)
    {
        Board = await finance.BoardAsync(mode, ct, driverId);
    }

    public async Task<IActionResult> OnGetExportAsync(string? mode, CancellationToken ct, Guid? driverId = null)
    {
        var board = await finance.BoardAsync(mode, ct, driverId);
        var csv = new StringBuilder();
        csv.AppendLine(Line("Datum", "Kategorija", "Lokacija", "Tura", "Vozilo", "Vozač", "Plaćanje", "Kartica", "Status", "Iznos", "Valuta"));
        foreach (var row in board.Rows)
        {
            csv.AppendLine(Line(
                DisplayFormat.Local(row.At).ToString("yyyy-MM-dd HH:mm", DisplayFormat.Culture),
                row.CategoryLabel, row.Title, row.TripNumber, row.Vehicle, row.Driver, row.PaymentMethodLabel, row.CardLabel, row.StatusLabel,
                row.Amount.Amount.ToString("0.00", DisplayFormat.Culture), row.Amount.Currency));
        }

        // With a byte order mark, so that Excel reads the Serbian letters.
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"finansije-{DisplayFormat.Local(DateTimeOffset.UtcNow):yyyy-MM-dd}.csv");
    }

    // Excel's list separator for Serbian is ";". Text typed by a driver that would be read as a
    // formula (=, +, -, @) is written as text.
    private static string Line(params string?[] cells) => string.Join(';', cells.Select(cell =>
    {
        var value = cell ?? "";
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@') value = "'" + value;
        return $"\"{value.Replace("\"", "\"\"")}\"";
    }));
}
