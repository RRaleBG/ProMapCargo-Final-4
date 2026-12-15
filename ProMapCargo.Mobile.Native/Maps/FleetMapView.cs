using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ProMapCargo.Mobile.Maps;

/// <summary>
/// The map of Flota uživo drawn by MapLibre Native: the counterpart of the WebView class of the
/// same name in ProMapCargo.Mobile/Maps and of promap-fleet-layer.js.
/// </summary>
public sealed class FleetMapView : NativeMapView
{
    private IReadOnlyList<Vehicle> vehicles = [];
    private bool asked;
    private bool fitted;

    public void EnsureLoaded(string navigationUrl)
    {
        if (!asked)
        {
            asked = true;
            LoadMap();
        }
    }

    /// <summary>The vehicles (api/dispatch/vehicles) on the map; their count, or -1 while the map is not ready.</summary>
    public Task<int> SetVehiclesAsync(IReadOnlyList<JsonElement> list)
    {
        vehicles = list
            .Select(item => item.Deserialize<Vehicle>(JsonSerializerOptions.Web)!)
            .Where(vehicle => vehicle is { Id: not null, Latitude: not null, Longitude: not null })
            .ToList();
        if (!StyleReady)
        {
            return Task.FromResult(-1);
        }

        Draw();
        return Task.FromResult(vehicles.Count);
    }

    /// <summary>Goes to one vehicle and opens its details.</summary>
    public Task FocusVehicleAsync(Guid id)
    {
        if (StyleReady && vehicles.FirstOrDefault(vehicle => vehicle.Id == id) is { } chosen && Controller is { } controller)
        {
            controller.EaseTo(chosen.Latitude!.Value, chosen.Longitude!.Value, Math.Max(controller.GetZoom(), NativeZoom(13)), 0, 0, 500);
            ShowCallout(Describe(chosen));
        }

        return Task.CompletedTask;
    }

    protected override void OnStyleReady()
    {
        // The native map starts anew after a return to the page: the whole fleet in view again.
        fitted = false;
        Controller?.JumpTo(44.2, 20.9, NativeZoom(5), 0, 0);
        Draw();
    }

    protected override bool OnTapped(double x, double y)
    {
        var reach = 22 * Density;
        var found = Controller?.QueryRenderedFeaturesInBox(x - reach, y - reach, x + reach, y + reach, MapStyle.FleetLayer);
        var id = found is null ? null : JsonNode.Parse(found)?["features"]?.AsArray().FirstOrDefault()?["properties"]?["id"]?.GetValue<string>();
        if (id is null || vehicles.FirstOrDefault(vehicle => vehicle.Id?.ToString("D") == id) is not { } chosen)
        {
            return false;
        }

        ShowCallout(Describe(chosen));
        return true;
    }

    private void Draw()
    {
        SetSource(MapStyle.FleetSource, new JsonObject
        {
            ["type"] = "FeatureCollection",
            ["features"] = new JsonArray(vehicles.Select(vehicle => (JsonNode)new JsonObject
            {
                ["type"] = "Feature",
                ["geometry"] = new JsonObject { ["type"] = "Point", ["coordinates"] = new JsonArray(vehicle.Longitude, vehicle.Latitude) },
                ["properties"] = new JsonObject
                {
                    ["id"] = vehicle.Id!.Value.ToString("D"),
                    ["label"] = vehicle.Registration ?? vehicle.Name ?? "Vozilo",
                    ["color"] = vehicle.Motion switch { "moving" => "#10b981", "stopped" => "#f59e0b", _ => "#64748b" },
                },
            }).ToArray()),
        }.ToJsonString());

        // The whole fleet once; afterwards the dispatcher's own pan and zoom stay.
        if (!fitted && vehicles.Count > 0)
        {
            fitted = true;
            var space = 60 * Density;
            FitBounds(vehicles.Select(vehicle => (vehicle.Latitude!.Value, vehicle.Longitude!.Value)), space, space, space, NativeZoom(12), 0);
        }
    }

    private static string Describe(Vehicle vehicle)
    {
        var motion = vehicle.Motion switch { "moving" => "u vožnji", "stopped" => "stoji", _ => "bez signala" };
        var speed = vehicle.SpeedKmh is { } kmh ? $"{Math.Round(kmh)} km/h" : "—";
        var fix = vehicle.FixAt is { } at ? at.ToLocalTime().ToString("dd.MM. HH:mm", CultureInfo.InvariantCulture) : "nema pozicije";
        return $"{vehicle.Registration} {vehicle.Name}".Trim() + $"\nVozač: {vehicle.Driver ?? "—"}\n{motion} · {speed}\n{fix}" +
               (string.IsNullOrEmpty(vehicle.Address) ? "" : "\n" + vehicle.Address);
    }

    private sealed record Vehicle(Guid? Id, string? Registration, string? Name, string? Driver, string? Motion,
        double? SpeedKmh, double? Latitude, double? Longitude, DateTimeOffset? FixAt, string? Address);
}
