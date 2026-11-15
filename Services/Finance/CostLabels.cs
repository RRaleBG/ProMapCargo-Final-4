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

    /// <summary>The group a category is filtered and summed by on /finance: fuel, toll, parking, allowance, payment or other.</summary>
    public static string Group(string category) => category switch
    {
        "Fuel" or "AdBlue" => "fuel",
        "Toll" => "toll",
        "Parking" => "parking",
        "Allowance" => "allowance",
        "Payment" => "payment",
        _ => "other",
    };

    /// <summary>The tile of a cost on /finance: its colour class (finance-transaction-icon) and its sign.</summary>
    public static (string Css, string Glyph) Icon(string category) => category switch
    {
        "Fuel" or "AdBlue" => ("fuel", "⛽"),
        "Toll" => ("toll", "⇄"),
        "Parking" => ("parking", "P"),
        "Allowance" => ("allowance", "€"),
        "Payment" => ("payment", "↗"),
        "Border" => ("other", "B"),
        "Waiting" => ("other", "◷"),
        "Ferry" => ("other", "⛴"),
        "Maintenance" => ("other", "⚙"),
        "Food" => ("other", "☕"),
        "Accommodation" => ("other", "⌂"),
        _ => ("other", "◇"),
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