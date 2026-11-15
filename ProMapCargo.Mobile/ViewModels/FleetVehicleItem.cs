using System.Globalization;
using System.Text.Json;

namespace ProMapCargo.Mobile.ViewModels;

/// <summary>A label and its value in the opened vehicle ("Gorivo ukupno" = "247,18 l").</summary>
public sealed record FleetDetailRow(string Name, string Value);

/// <summary>
/// One vehicle in the list under the fleet map (api/dispatch/vehicles): what the row shows
/// and, when it is opened, every tracking value, the trip and the actions.
/// </summary>
public sealed class FleetVehicleItem : ViewModelBase
{
    private static readonly CultureInfo Sr = CultureInfo.GetCultureInfo("sr-Latn-RS");
    private bool isExpanded;

    public FleetVehicleItem(JsonElement vehicle, bool expanded)
    {
        Id = Guid.TryParse(Text(vehicle, "id"), out var id) ? id : Guid.Empty;
        Registration = Text(vehicle, "registration") ?? "Vozilo";
        Motion = Text(vehicle, "motion") ?? "offline";
        DriverPhone = Text(vehicle, "driverPhone");
        HasPosition = Number(vehicle, "latitude") is not null && Number(vehicle, "longitude") is not null;
        isExpanded = expanded;

        var driver = Text(vehicle, "driver");
        var fixAt = Date(vehicle, "fixAt");
        var address = Text(vehicle, "address");
        var speed = Number(vehicle, "speedKmh");

        JsonElement trip = default;
        var hasTrip = vehicle.TryGetProperty("trip", out trip) && trip.ValueKind == JsonValueKind.Object;
        TripId = hasTrip && Guid.TryParse(Text(trip, "id"), out var tripId) ? tripId : null;

        Line1 = (driver ?? "Vozač nije dodeljen") + (hasTrip ? $" · tura {Text(trip, "tripNumber")}" : string.Empty);
        Line2 = string.Join(" · ", new[]
        {
            speed is { } kmh ? $"{kmh.ToString("0", Sr)} km/h" : null,
            address ?? (HasPosition ? "pozicija poznata" : "bez pozicije"),
            Ago(fixAt),
        }.Where(part => !string.IsNullOrEmpty(part)));

        var alerts = vehicle.TryGetProperty("openAlerts", out var a) && a.ValueKind == JsonValueKind.Number ? a.GetInt32() : 0;
        AlertText = alerts == 0 ? string.Empty : alerts == 1 ? "1 upozorenje" : $"{alerts} upozorenja";

        var rows = new List<FleetDetailRow>();
        if (hasTrip)
        {
            var progress = Number(trip, "progressPercent") ?? 0;
            var remaining = Number(trip, "remainingMeters") ?? 0;
            rows.Add(new("Tura", $"{Text(trip, "tripNumber")} · {TripState(Text(trip, "state"))}"));
            Add(rows, "Ruta", Text(trip, "route"));
            rows.Add(new("Napredak", $"{progress.ToString("0", Sr)} %" + (remaining > 0 ? $" · preostalo {(remaining / 1000).ToString("0", Sr)} km" : string.Empty)));
            Add(rows, "Sledeća stanica", Text(trip, "nextStop"));
            Add(rows, "Planirani dolazak", Date(trip, "plannedArrivalAt")?.ToLocalTime().ToString("dd.MM.yyyy. HH:mm", Sr));
        }

        Add(rows, "Lokacija", address);
        if (Number(vehicle, "latitude") is { } lat && Number(vehicle, "longitude") is { } lon)
        {
            rows.Add(new("Koordinate", string.Create(CultureInfo.InvariantCulture, $"{lat:0.00000}, {lon:0.00000}")));
        }

        Add(rows, "Brzina", speed is { } s ? $"{s.ToString("0", Sr)} km/h" : null);
        Add(rows, "Poslednja pozicija", fixAt is { } at ? $"{at.ToLocalTime().ToString("dd.MM.yyyy. HH:mm", Sr)} ({Ago(at)})" : null);
        Add(rows, "Izvor pozicije", Text(vehicle, "source") switch { "iTrack" => "iTrack", "GPS" => "telefon vozača", _ => null });
        Add(rows, "Kilometraža", Unit(vehicle, "odometerKm", 0, "km"));
        Add(rows, "Gorivo ukupno", Unit(vehicle, "fuelTotalLiters", 2, "l"));
        Add(rows, "Gorivo 1", Unit(vehicle, "fuel1Liters", 2, "l"));
        Add(rows, "Gorivo 2", Unit(vehicle, "fuel2Liters", 2, "l"));
        Add(rows, "Napon akumulatora", Unit(vehicle, "batteryVoltage", 2, "V"));
        Add(rows, "Temperatura motora", Unit(vehicle, "engineTemperatureC", 0, "°C"));
        Details = rows;
    }

    public Guid Id { get; }

    public string Registration { get; }

    /// <summary>"moving", "stopped" or "offline" (last fix older than 30 minutes).</summary>
    public string Motion { get; }

    public string MotionLabel => Motion switch { "moving" => "VOZI", "stopped" => "STOJI", _ => "BEZ SIGNALA" };

    public bool IsMoving => Motion == "moving";

    public bool IsStopped => Motion == "stopped";

    public string Line1 { get; }

    public string Line2 { get; }

    public string AlertText { get; }

    public bool HasAlert => AlertText.Length > 0;

    public bool HasPosition { get; }

    public string? DriverPhone { get; }

    public bool CanCall => !string.IsNullOrWhiteSpace(DriverPhone);

    public Guid? TripId { get; }

    public bool HasTrip => TripId is not null;

    public IReadOnlyList<FleetDetailRow> Details { get; }

    /// <summary>Opened in the list: the details show under the row.</summary>
    public bool IsExpanded
    {
        get => isExpanded;
        set
        {
            if (SetProperty(ref isExpanded, value))
            {
                RaisePropertyChanged(nameof(Chevron));
            }
        }
    }

    public string Chevron => isExpanded ? "⌃" : "⌄";

    private static void Add(List<FleetDetailRow> rows, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            rows.Add(new(name, value));
        }
    }

    private static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? Number(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    private static string? Unit(JsonElement element, string name, int decimals, string unit)
        => Number(element, name) is { } value ? $"{value.ToString("N" + decimals, Sr)} {unit}" : null;

    private static DateTimeOffset? Date(JsonElement element, string name)
        => DateTimeOffset.TryParse(Text(element, name), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var value) ? value : null;

    private static string Ago(DateTimeOffset? value)
    {
        if (value is not { } at)
        {
            return string.Empty;
        }

        var minutes = Math.Max(0, (DateTimeOffset.UtcNow - at).TotalMinutes);
        return minutes < 1 ? "upravo"
            : minutes < 60 ? $"pre {minutes:0} min"
            : minutes < 1440 ? $"pre {minutes / 60:0} h"
            : $"pre {minutes / 1440:0} d";
    }

    // The server sends the state's name; the same Serbian labels as the web (TripLabels.State).
    private static string TripState(string? state) => state switch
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
        _ => state ?? string.Empty,
    };
}
