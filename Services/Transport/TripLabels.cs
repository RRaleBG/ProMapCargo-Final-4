namespace ProMapCargo.Api.Services.Transport;

/// <summary>Serbian names of trip states, the same on every server-rendered page.</summary>
public static class TripLabels
{
    public static string State(string state) => state switch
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

    public static string Status(string status) => status switch
    {
        "Planned" => "Planirana",
        "Active" => "U toku",
        "Paused" => "Pauza",
        "Completed" => "Završena",
        "Cancelled" => "Otkazana",
        _ => status,
    };

    public static string StopType(string type) => type switch
    {
        "Loading" => "Utovar",
        "Unloading" => "Istovar",
        "LoadingAndUnloading" => "Utovar i istovar",
        "Border" => "Granica",
        "Rest" => "Odmor",
        "Fuel" => "Gorivo",
        _ => "Ostalo",
    };

    public static string StopStatus(string status) => status switch
    {
        "Arrived" => "stigao",
        "InService" => "u toku",
        "Completed" => "završeno",
        "Skipped" => "preskočeno",
        _ => "planirano",
    };

    public static string StatusCss(string status) => status switch
    {
        "Active" => "pm-status--active",
        "Paused" => "pm-status--paused",
        "Completed" => "pm-status--completed",
        "Cancelled" => "pm-status--cancelled",
        _ => "pm-status--planned",
    };
}