namespace ProMapCargo.Api.Services.Finance;

/// <summary>Serbian names of cost categories, payment methods and cost states for server-rendered pages.</summary>
public static class CostLabels
{
    public static string Category(string category) => category switch
    {
        "Fuel" => "Gorivo",
        "AdBlue" => "AdBlue",
        "Toll" => "Putarina",
        "Parking" => "Parking",
        "Allowance" => "Dnevnica",
        "Payment" => "Isplata",
        "Border" => "Granica",
        "Waiting" => "Čekanje",
        "Ferry" => "Trajekt",
        "Driver" => "Vozač",
        "Maintenance" => "Servis / popravka",
        "Food" => "Hrana",
        "Accommodation" => "Smeštaj",
        "Other" => "Ostalo",
        _ => category,
    };

    public static string Payment(string? method) => method switch
    {
        "fuel-card" => "Kartica za gorivo",
        "company-card" => "Službena kartica",
        "cash" => "Gotovina",
        "driver-card" => "Lična kartica vozača",
        null or "" => "—",
        _ => method,
    };

    public static (string Label, string Css) Status(string status) => status switch
    {
        "Approved" => ("Odobreno", "pm-status--active"),
        "Paid" => ("Isplaćeno", "pm-status--completed"),
        "Rejected" => ("Odbijeno", "pm-status--cancelled"),
        _ => ("Na čekanju", "pm-status--paused"),
    };
}