using Microsoft.Maui.Controls;
using Microsoft.Maui;
using Microsoft.Extensions.DependencyInjection;
using Android.Content;
using Android.Views;
using Android.Widget;
using MapLibreNative.Maui.Handlers;
using MapLibreNative.Maui.Handlers.EventArgs;
using MapLibreNative.Maui.Handlers.Geometry;
using ProMapCargo.Mobile.Services;
using Grid = Microsoft.Maui.Controls.Grid;

namespace ProMapCargo.Mobile.Maps;

/// <summary>
/// The MapLibre Native map with the app's style, shared by navigation and Flota uživo.
/// Android destroys the drawing surface when the page goes away (another tab) and with it the
/// native map, so everything on the map is put back in <see cref="OnStyleReady"/>, which runs
/// after every (re)start of the map.
/// </summary>
public abstract class NativeMapView : Grid
{
    // The tilt of the web map; MapLibre Native allows 60 unless the limit is raised.
    protected const double MaxPitch = 68;

    private static readonly TimeSpan BanRefresh = TimeSpan.FromMinutes(1);

    private readonly MapLibreMap map;
    private readonly Border callout;
    private readonly Label calloutText;
    private readonly IDispatcherTimer banTimer;
    private string? style;
    private int loadVersion;
    private bool loadPending;

    protected NativeMapView()
    {
        map = new MapLibreMap { ShowNavigationControls = false, ShowGpsControl = false };
        map.MapReady += (_, _) => ApplyStyle();
        map.StyleLoaded += (_, _) => OnStyleLoaded();
        map.CameraMove += (_, _) => OnCameraMoved();
        map.MapClick += OnMapClick;

        calloutText = new Label { FontSize = 13, TextColor = Colors.White };
        callout = new Border
        {
            Content = calloutText,
            BackgroundColor = Color.FromArgb("#F20B1512"),
            Stroke = Color.FromArgb("#33FFFFFF"),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
            Padding = new Thickness(14, 10),
            Margin = new Thickness(24),
            MaximumWidthRequest = 320,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            IsVisible = false,
            ZIndex = 2,
        };
        callout.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(HideCallout) });

        banTimer = Dispatcher.CreateTimer();
        banTimer.Interval = BanRefresh;
        banTimer.Tick += (_, _) => RefreshBans();
        Unloaded += (_, _) => banTimer.Stop();

        IsClippedToBounds = true;
        Children.Add(map);
        Children.Add(callout);
    }

    /// <summary>The map asked for is ready (true) or could not be loaded.</summary>
    public event EventHandler<bool>? MapLoaded;

    public static void AddHandlers(IMauiHandlersCollection handlers)
        => handlers.AddHandler<MapLibreMap, TouchMapHandler>();

    protected bool StyleReady { get; private set; }

    protected IMapLibreMapController? Controller => (map.Handler as MapLibreMapHandler)?.Controller;

    /// <summary>Physical pixels in one unit of the layout.</summary>
    protected static double Density => DeviceDisplay.Current.MainDisplayInfo.Density is > 0 and var density ? density : 1;

    /// <summary>The map's zoom for a zoom of the web map (see MapStyle.Build).</summary>
    protected static double NativeZoom(double webZoom) => webZoom + Math.Log2(Density);

    protected (double Width, double Height) PixelSize => (Math.Max(1, map.Width * Density), Math.Max(1, map.Height * Density));

    /// <summary>The map's sources are empty and wait for their content; also after a return to the page.</summary>
    protected abstract void OnStyleReady();

    protected virtual void OnCameraMoved()
    {
    }

    /// <summary>The driver moves the map with a finger.</summary>
    protected virtual void OnTouchMoved()
    {
    }

    /// <summary>A tap; true when it was on something of this map.</summary>
    protected virtual bool OnTapped(double x, double y) => false;

    /// <summary>Loads the style for the map file that covers the truck (OfflineWebCache), else the server's map.</summary>
    protected void LoadMap()
    {
        loadPending = true;
        StyleReady = false;
        var version = ++loadVersion;
        SafeUi.Run(async () =>
        {
            string built;
            try
            {
                built = await BuildStyleAsync();
            }
            catch (Exception) when (version == loadVersion)
            {
                loadPending = false;
                MapLoaded?.Invoke(this, false);
                throw; // reported by SafeUi
            }

            if (version == loadVersion)
            {
                style = built;
                ApplyStyle();
            }
        });
    }

    protected void SetSource(string source, string geoJson) => Controller?.SetGeoJsonSource(source, geoJson);

    protected void ShowCallout(string text)
    {
        calloutText.Text = text;
        callout.IsVisible = true;
    }

    protected void HideCallout() => callout.IsVisible = false;

    /// <summary>Camera that shows all points with free space around them (pixels), straight from above.</summary>
    protected void FitBounds(IEnumerable<(double Lat, double Lon)> points, double top, double side, double bottom, double maxZoom, long durationMs)
    {
        double minLat = 90, minLon = 180, maxLat = -90, maxLon = -180;
        foreach (var (lat, lon) in points)
        {
            (minLat, maxLat) = (Math.Min(minLat, lat), Math.Max(maxLat, lat));
            (minLon, maxLon) = (Math.Min(minLon, lon), Math.Max(maxLon, lon));
        }

        if (minLat > maxLat)
        {
            return;
        }

        // Web Mercator: the world is 512 px wide at zoom 0.
        static double Y(double lat) => Math.Log(Math.Tan(Math.PI / 4 + lat * Math.PI / 360)) / (2 * Math.PI);
        var (width, height) = PixelSize;
        var spanX = Math.Max((maxLon - minLon) / 360, 1e-9);
        var spanY = Math.Max(Y(maxLat) - Y(minLat), 1e-9);
        var zoom = Math.Min(
            Math.Log2(Math.Max(50, width - 2 * side) / (512 * spanX)),
            Math.Log2(Math.Max(50, height - top - bottom) / (512 * spanY)));
        var middle = (Y(minLat) + Y(maxLat)) * Math.PI;
        var centerLat = Math.Atan(Math.Exp(middle)) * 360 / Math.PI - 90;
        Controller?.EaseTo(centerLat, (minLon + maxLon) / 2, Math.Min(zoom, maxZoom), 0, 0, top, side, bottom, side, durationMs);
    }

    private static Task<string> BuildStyleAsync()
    {
        var services = IPlatformApplication.Current!.Services;
        var maps = services.GetRequiredService<OfflineWebCache>();
        var server = services.GetRequiredService<MobileServerEndpointService>();
        var day = AppSettings.MapTheme == "day" || (AppSettings.MapTheme == "auto" && DateTime.Now.Hour is >= 7 and < 19);
        var shift = Math.Log2(Density);
        return Task.Run(async () =>
        {
            var tiles = maps.LocalMapPath is { } file ? "file://" + file : server.CreateUri("maps/europe.pmtiles").AbsoluteUri;
            var webStyle = await MapAssets.ReadTextAsync(day ? "map/promap-day.json" : "map/promap-dark3.json").ConfigureAwait(false);
            return MapStyle.Build(webStyle, tiles, await MapAssets.GlyphsUrlAsync().ConfigureAwait(false), shift);
        });
    }

    // Either of the two can be the later one: the native map or the style.
    private void ApplyStyle()
    {
        StyleReady = false;
        if (style is not null)
        {
            Controller?.SetStyleString(style);
        }
    }

    private void OnStyleLoaded()
    {
        if (style is null || Controller is not { } controller)
        {
            return;
        }

        StyleReady = true;
        controller.SetCameraTargetBounds(new LatLngBounds(ne: new LatLng(85, 180), sw: new LatLng(-85, -180)), maxPitch: MaxPitch);
        // Tiles for the zoom the web map would use, not for the higher pixel zoom (several times fewer).
        controller.SetTileLodZoomShift(-Math.Log2(Density));
        OnStyleReady();
        RefreshBans();
        banTimer.Start();

        if (loadPending)
        {
            loadPending = false;
            MapLoaded?.Invoke(this, true);
        }
    }

    private void RefreshBans() => SafeUi.Run(async () =>
    {
        var countries = await TruckBanMap.BuildAsync();
        if (StyleReady)
        {
            SetSource(MapStyle.BanSource, countries);
        }
    });

    private void OnMapClick(object? sender, MapClickEventArgs e)
    {
        HideCallout();
        if (!OnTapped(e.ScreenX, e.ScreenY) && TruckBanMap.Describe(e.LatLng.Latitude, e.LatLng.Longitude) is { } ban)
        {
            ShowCallout(ban);
        }
    }

    /// <summary>The library's map in a frame that also tells when a finger moves over it.</summary>
    private sealed class TouchMapHandler : MapLibreMapHandler
    {
        protected override FrameLayout CreatePlatformView()
        {
            var frame = new TouchFrame(Context, () => (VirtualView?.Parent as NativeMapView)?.OnTouchMoved());
            frame.AddView(base.CreatePlatformView(), new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            return frame;
        }
    }

    private sealed class TouchFrame(Context context, Action moved) : FrameLayout(context)
    {
        private readonly int slop = ViewConfiguration.Get(context)!.ScaledTouchSlop;
        private float downX;
        private float downY;

        // A plain tap must not stop following, so only a real pan or pinch counts.
        public override bool DispatchTouchEvent(MotionEvent? e)
        {
            if (e?.ActionMasked == MotionEventActions.Down)
            {
                (downX, downY) = (e.GetX(), e.GetY());
            }
            else if (e?.ActionMasked == MotionEventActions.Move &&
                     (e.PointerCount > 1 || Math.Abs(e.GetX() - downX) > slop || Math.Abs(e.GetY() - downY) > slop))
            {
                moved();
            }

            return base.DispatchTouchEvent(e);
        }
    }
}
