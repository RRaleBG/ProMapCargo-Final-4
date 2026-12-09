using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Finance;

/// <summary>
/// Finansije: the server renders the counters, the active and the previous trip, the fuel card,
/// the balance and the cost ledger (FinanceQueries.BoardAsync), in the driver's view or, with
/// ?mode=dispatch, for all drivers. The page script only filters the ledger, runs the
/// "Novi trošak" form and sends approve/reject; handler Export downloads the ledger as CSV.
/// </summary>
public sealed class IndexModel(FinanceQueries finance) : PageModel
{
    public FinanceBoard Board { get; private set; } = null!;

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
