using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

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
        View = new DispatchView(board, vehicle);
        return Page();
    }

    /// <summary>Counters, list, side panel and map positions again (refresh and vehicle choice).</summary>
    public async Task<IActionResult> OnGetLiveAsync(Guid? vehicle, CancellationToken ct)
    {
        var board = await dispatch.BoardAsync(ct);
        if (board is null) return Unauthorized();
        return Partial("_DispatchLive", new DispatchView(board, vehicle));
    }
}

/// <summary>The board with the vehicle chosen on the page (null: running trips and alerts in the side panel).</summary>
public sealed record DispatchView(DispatchBoard Board, Guid? SelectedId)
{
    public static readonly DispatchView Empty = new(
        new DispatchBoard(new DispatchKpi(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), [], [], [], DateTimeOffset.UtcNow), null);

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

    public static string TripState(string state) => state switch
    {
        "Planned" => "Planirana",
        "Assigned" => "Dodeljena",
        "ReadyForDeparture" => "Spremna za polazak",
        "Loading" => "Utovar",
        "Loaded" => "Utovareno",
        "InTransit" => "U vožnji",
        "ApproachingStop" => "Prilazi stanici",
        "AtStop" => "Na stanici",
        "Waiting" => "Čeka",
        "BorderCrossing" => "Na granici",
        "Unloading" => "Istovar",
        "Completed" => "Završena",
        "Cancelled" => "Otkazana",
        "Suspended" => "Zaustavljena",
        _ => state,
    };
}