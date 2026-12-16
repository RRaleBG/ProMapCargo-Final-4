#if !ANDROID
using System.Globalization;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Maps;

/// <summary>
/// The navigation map: the web page /navigation in a WebView (window.proMapMobile).
/// Only outside Android: there Platforms/Android/Maps has a class of the same name and members,
/// drawn by MapLibre Native; a change of the public members here belongs there too.
/// </summary>
public sealed class NavigationMapView : WebView
{
    /// <summary>The map asked for with <see cref="Load"/> is ready (true) or could not be loaded.</summary>
    public event EventHandler<bool>? MapLoaded;

    /// <summary>Never raised here: the web map shows its own popups.</summary>
    public event EventHandler<MapPlace>? PlaceTapped
    {
        add { }
        remove { }
    }

    public NavigationMapView()
    {
        Navigated += (_, e) => MapLoaded?.Invoke(this, e.Result == WebNavigationResult.Success);
    }

    /// <summary>Handlers this map needs (MauiProgram); the WebView has its own.</summary>
    public static void AddHandlers(IMauiHandlersCollection handlers)
    {
    }

    public void Load(string navigationUrl) => Source = navigationUrl;

    /// <summary>The web map draws its own places.</summary>
    public void ShowPlaces(IReadOnlyList<MapPlace> along)
    {
    }

    public void ShowTarget(MapPlace? place, bool moveCamera = false)
    {
    }

    /// <summary>Once after loading: hides the web page's own route panels, the app draws them.</summary>
    public async Task PrepareAsync()
    {
        const string cleanupScript = "(function(){try{var selectors=['.route-planner','.route-input','.route-form','.route-card','.route-panel','.mobile-route-panel','.pm-route-panel','.panel-bottom','.navigation-bottom','.planner-card','.planner-panel'];selectors.forEach(function(sel){document.querySelectorAll(sel).forEach(function(el){if(el){el.style.display='none';el.style.visibility='hidden';el.style.opacity='0';el.style.pointerEvents='none';}});});var mapHosts=['#map','.map-container','.leaflet-container','.navigation-map'];mapHosts.forEach(function(sel){document.querySelectorAll(sel).forEach(function(el){if(el){el.style.bottom='0';el.style.height='100%';}});});return true;}catch(e){return false;}})();";

        try
        {
            await EvaluateJavaScriptAsync(cleanupScript);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Mobile embedded layout tweak failed: {ex.Message}");
        }
    }

    /// <summary>Hands the state to the map; false when it did not take it (still starting).</summary>
    public async Task<bool> ApplyStateAsync(NavigationMapState.Update update)
        => IsTrue(await EvaluateJavaScriptAsync($"window.proMapMobile?.applyState?.({update.Json}) ?? false;"));

    /// <summary>Back to the truck, following it.</summary>
    public async Task<bool> RecenterAsync()
        => IsTrue(await EvaluateJavaScriptAsync("window.proMapMobile?.recenter?.() ?? false;"));

    /// <summary>The whole route from above.</summary>
    public async Task<bool> ShowOverviewAsync()
        => IsTrue(await EvaluateJavaScriptAsync("window.proMapMobile?.overview?.() ?? false;"));

    public async Task<bool> ShowLocationAsync(double latitude, double longitude)
        => IsTrue(await EvaluateJavaScriptAsync(string.Create(CultureInfo.InvariantCulture,
            $"window.proMapMobile?.updateLocation?.({{ latitude: {latitude}, longitude: {longitude}, follow: true }}) ?? false;")));

    /// <summary>
    /// Truck bans on the drawn route, one per line; empty without any, null while the map does
    /// not know yet (calendar or borders still loading).
    /// </summary>
    public async Task<string?> RouteBanWarningAsync()
    {
        var text = await EvaluateJavaScriptAsync(
            "(function(){var w=window.ProMapTruckBans&&window.ProMapTruckBans.routeWarning&&window.ProMapTruckBans.routeWarning();return w===null||w===undefined?'?':w;})()");

        // EvaluateJavaScriptAsync returns JS strings escaped (\n as "\\n").
        text = text?.Replace("\\n", "\n").Trim('"');
        return text == "?" ? null : text;
    }

    private static bool IsTrue(string? result) => string.Equals(result, "true", StringComparison.OrdinalIgnoreCase);
}
#endif
