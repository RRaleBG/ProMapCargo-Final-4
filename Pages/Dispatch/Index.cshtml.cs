using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Api.Pages.Dispatch;

/// <summary>
/// Dispatch: the one live page of the fleet (it replaces Dispatch, Praćenje and the web
/// navigation). The server renders counters, the vehicle list and the side panel (the chosen
/// vehicle with every tracking value, or the running trips and open alerts); the page script
/// only draws the map and asks for the same HTML again every 15 seconds (handler Live).
/// </summary>
public sealed class IndexModel(DispatchQueries dispatch) : PageModel
{
    public DispatchView View { get; private set; } = DispatchView.Empty;

    public async Task<IActionResult> OnGetAsync(Guid? vehicle, CancellationToken ct)
    {
        var board = await dispatch.BoardAsync(ct);
        if (board is null) return Unauthorized();
        View = new DispatchView(board, vehicle) { Driving = vehicle is Guid id ? await dispatch.DrivingAsync(id, ct) : null };
        return Page();
    }

    /// <summary>Counters, list, side panel and map positions again (refresh and vehicle choice).</summary>
    public async Task<IActionResult> OnGetLiveAsync(Guid? vehicle, CancellationToken ct)
    {
        var board = await dispatch.BoardAsync(ct);
        if (board is null) return Unauthorized();
        return Partial("_DispatchLive", new DispatchView(board, vehicle) { Driving = vehicle is Guid id ? await dispatch.DrivingAsync(id, ct) : null });
    }
}

/// <summary>The board with the vehicle chosen on the page (null: running trips and alerts in the side panel).</summary>
public sealed record DispatchView(DispatchBoard Board, Guid? SelectedId)
{
    public static readonly DispatchView Empty = new(
        new DispatchBoard(new DispatchKpi(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), [], [], [], DateTimeOffset.UtcNow), null);

    /// <summary>Driving and rest time of the chosen vehicle (EU 561/2006, from its GPS); null without one.</summary>
    public DrivingStatus? Driving { get; init; }

    public DispatchVehicle? Selected => SelectedId is Guid id ? Board.Vehicles.FirstOrDefault(x => x.Id == id) : null;

    /// <summary>Map markers: only what the map needs.</summary>
    public object Positions => Board.Vehicles
        .Where(x => x.Latitude is not null && x.Longitude is not null)
        .Select(x => new { x.Id, x.Registration, x.Driver, x.Motion, x.Latitude, x.Longitude, x.Bearing, x.SpeedKmh });

    public static (string Css, string Label) Motion(string motion) => motion switch
    {
        "moving" => ("green", "VOZI"),
        "stopped" => ("yellow", "STOJI"),
        _ => ("red", "BEZ SIGNALA"),
    };

    /// <summary>Where the vehicle is: the address, else its coordinates.</summary>
    public static string Place(DispatchVehicle v) => v switch
    {
        { Address: { Length: > 0 } address } => address,
        { Latitude: { } lat, Longitude: { } lon } => string.Create(CultureInfo.InvariantCulture, $"{lat:0.000}, {lon:0.000}"),
        _ => "bez pozicije",
    };

    /// <summary>A CSS width for a progress bar; the value may be over its limit.</summary>
    public static string Percent(double value) => string.Create(CultureInfo.InvariantCulture, $"{Math.Clamp(value, 0, 100):0}%");

    /// <summary>The regulation's clocks, each with its limit, for the bars of the chosen vehicle.</summary>
    public static IEnumerable<(string Name, TimeSpan Used, TimeSpan Limit, string Note)> Clocks(DrivingStatus d) =>
    [
        ("Od poslednje pauze", d.SinceBreak, DrivingRules.MaxContinuous,
            d.BreakNeeded > TimeSpan.Zero && d.SinceBreak > TimeSpan.Zero ? $"sledeća pauza {(int)d.BreakNeeded.TotalMinutes} min" : ""),
        ("Danas", d.Today, d.DailyLimit, $"preostalo {DrivingRules.Format(d.TodayLeft < TimeSpan.Zero ? TimeSpan.Zero : d.TodayLeft)}"),
        ("Ova sedmica", d.Week, DrivingRules.WeeklyDriving, d.ExtendedDaysThisWeek > 0 ? $"produženih dana {d.ExtendedDaysThisWeek}/2" : ""),
        ("Dve sedmice", d.Fortnight, DrivingRules.FortnightDriving, ""),
    ];

    public static string TripState(string state) => TripLabels.State(state);
}