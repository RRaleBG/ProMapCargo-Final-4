using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Pages.Driver;

/// <summary>
/// /driver: the signed-in driver's running trip, rendered by .NET (DriverPortalQueries.View).
/// Actions are form POSTs through the same service as the phone (IDriverAppService):
/// arrival at / completion of the next stop, break start/end, incident report.
/// </summary>
public sealed class IndexModel(DriverPortalQueries portal, IDriverAppService driverApp) : PageModel
{
    public DriverPortalView? Portal { get; private set; }

    /// <summary>Why there is nothing to show (not a driver, no linked driver profile).</summary>
    public string? Problem { get; private set; }

    private bool MayUse => User.IsInRole("Administrator") || User.IsInRole("Driver");

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!MayUse)
        {
            Problem = "Portal je dostupan vozačima i administratoru.";
            return Page();
        }

        var data = await portal.PortalAsync(ct);
        if (data is null)
            return Unauthorized();

        Portal = data.View;

        Problem = Portal is null ? "Nalog nije povezan sa profilom vozača. Administrator ga povezuje na strani Vozači." : null;
        return Page();
    }

    public Task<IActionResult> OnPostStopAsync(Guid stopId, bool arrive, CancellationToken ct)
        => RunAsync(() => driverApp.UpdateStopAsync(stopId, arrive, null, ct), arrive ? "Dolazak na stanicu je evidentiran." : "Stanica je završena.");

    public Task<IActionResult> OnPostPauseAsync(CancellationToken ct)
        => RunAsync(() => driverApp.TogglePauseAsync(ct), "Status pauze je promenjen.");

    public Task<IActionResult> OnPostIncidentAsync(string? message, string? severity, CancellationToken ct)
        => string.IsNullOrWhiteSpace(message)
            ? Fail("Opišite šta se dogodilo i gde.")
            : RunAsync(() => driverApp.ReportIncidentAsync(new IncidentRequest(message.Trim(), severity), ct), "Incident je prijavljen dispečeru.");

    private async Task<IActionResult> RunAsync(Func<Task> action, string success)
    {
        if (!MayUse) return Forbid();
        try
        {
            await action();
            TempData["Toast.Success"] = success;
        }
        catch (Exception ex) when (ex is ValidationException or NotFoundException or ConflictException or PermissionDeniedException)
        {
            TempData["Toast.Error"] = ex.Message;
        }

        return RedirectToPage();
    }

    private Task<IActionResult> Fail(string message)
    {
        TempData["Toast.Error"] = message;
        return Task.FromResult<IActionResult>(RedirectToPage());
    }

    // ---- Display ----

    public static (string Label, string Css) StopType(string type) => type switch
    {
        "Loading" => ("Utovar", ""),
        "Unloading" => ("Istovar", "pm-badge--success"),
        "LoadingAndUnloading" => ("Utovar i istovar", ""),
        "Border" => ("Granica", "pm-badge--warning"),
        "Rest" => ("Odmor", ""),
        "Fuel" => ("Gorivo", ""),
        _ => ("Stanica", ""),
    };

    public static string StopStatus(string status) => status switch
    {
        "Planned" => "planirano",
        "Arrived" => "na stanici",
        "InService" => "u toku",
        "Completed" => "završeno",
        "Skipped" => "preskočeno",
        _ => status,
    };

    public static string TripState(string status) => status switch
    {
        "Active" => "Na dužnosti",
        "Paused" => "Pauza",
        "Planned" => "Pre polaska",
        "Completed" => "Tura završena",
        _ => status,
    };
}
