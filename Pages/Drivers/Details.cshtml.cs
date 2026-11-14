using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Pages.Drivers;

/// <summary>
/// Karton vozača: the server renders everything (now, contact, documents, EES, trips with costs);
/// the page script only adds and deletes manual EES stays.
/// </summary>
public sealed class DetailsModel(IDriverService drivers, IEesService ees) : PageModel
{
    [BindProperty(SupportsGet = true, Name = "driverId")]
    public Guid DriverId { get; set; }

    public DriverRow Driver { get; private set; } = null!;

    public IReadOnlyList<DriverTripSummary> Trips { get; private set; } = [];

    /// <summary>Null when the EES days of this driver may not be read or are unavailable.</summary>
    public EesStatus? Ees { get; private set; }

    /// <summary>Every Schengen stay on one list: entered by hand (can be deleted) and counted from GPS.</summary>
    public IReadOnlyList<StayRow> Stays { get; private set; } = [];

    public sealed record StayRow(DateOnly From, DateOnly? To, Guid? ManualId, string Note);

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        var row = (await drivers.DriverBoardAsync(ct)).Rows.FirstOrDefault(x => x.Id == DriverId);
        if (row is null)
        {
            return RedirectToPage("/Drivers/Index");
        }

        Driver = row;
        Trips = (await drivers.DriverDetailsAsync(DriverId, ct))?.Trips ?? [];

        if (await EesReportAsync(ct) is { } report)
        {
            Ees = report.Status;
            Stays = AllStays(report);
        }

        ViewData["PageAssetKey"] = "driver-details-page";
        return Page();
    }

    private async Task<EesDriverReport?> EesReportAsync(CancellationToken ct)
    {
        try
        {
            return await ees.ForDriverAsync(DriverId, ct);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or KeyNotFoundException or PermissionDeniedException)
        {
            return null;
        }
    }

    // The report's periods mix GPS days and manual stays. Days a manual stay already covers are
    // shown by that stay; what is left of a period was counted from GPS alone.
    private static StayRow[] AllStays(EesDriverReport report)
    {
        var today = report.Status.Today;
        var rows = report.ManualStays
            .Select(stay => new StayRow(stay.EnteredOn, stay.ExitedOn, stay.Id, stay.Note))
            .ToList();

        bool Manual(DateOnly day) => report.ManualStays.Any(stay => day >= stay.EnteredOn && day <= (stay.ExitedOn ?? today));

        foreach (var period in report.Status.Periods)
        {
            DateOnly? start = null;
            for (var day = period.From; day <= period.To; day = day.AddDays(1))
            {
                if (!Manual(day))
                {
                    start ??= day;
                }
                else if (start is { } from)
                {
                    rows.Add(new StayRow(from, day.AddDays(-1), null, "Iz GPS-a telefona"));
                    start = null;
                }
            }

            if (start is { } open)
            {
                rows.Add(new StayRow(open, period.To, null, "Iz GPS-a telefona"));
            }
        }

        return rows.OrderByDescending(row => row.From).ToArray();
    }
}
