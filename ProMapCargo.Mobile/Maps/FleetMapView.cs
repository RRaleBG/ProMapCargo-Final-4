using System.Text.Json;

namespace ProMapCargo.Mobile.Maps;

/// <summary>
/// The map of Flota uživo: the navigation web page with the vehicles handed to
/// window.ProMapFleet. Its native counterpart is in ProMapCargo.Mobile.Native/Maps (see
/// <see cref="NavigationMapView"/>).
/// </summary>
public sealed class FleetMapView : WebView
{
    private bool loaded;

    public FleetMapView()
    {
        Navigated += (_, e) => loaded = e.Result == WebNavigationResult.Success;
    }

    /// <summary>Loads the map the first time it is shown.</summary>
    public void EnsureLoaded(string navigationUrl) => Source ??= navigationUrl;

    /// <summary>The vehicles (api/dispatch/vehicles) on the map; their count, or -1 while the map is not ready.</summary>
    public async Task<int> SetVehiclesAsync(IReadOnlyList<JsonElement> vehicles)
    {
        if (!loaded)
        {
            return -1;
        }

        var result = await EvaluateJavaScriptAsync($"window.ProMapFleet ? window.ProMapFleet.set({JsonSerializer.Serialize(vehicles)}) : -1");
        return int.TryParse(result, out var onMap) ? onMap : -1;
    }

    /// <summary>Goes to one vehicle and opens its details.</summary>
    public async Task FocusVehicleAsync(Guid id)
    {
        if (loaded)
        {
            await EvaluateJavaScriptAsync($"window.ProMapFleet && window.ProMapFleet.focus('{id:D}')");
        }
    }
}
