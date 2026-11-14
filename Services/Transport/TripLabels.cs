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
}