using System.Collections.ObjectModel;
using System.Text.Json;
using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Views;

/// <summary>
/// Flota uživo: the map page of navigation with the company's vehicles on it and the list of
/// vehicles under it. The app reads the vehicles (it has the sign-in) and hands them to the
/// map every 15 s while the page shows; the list is filtered by state, and a vehicle chosen
/// in it opens in place and is shown on the map.
/// </summary>
public partial class FleetMapPage : ContentPage
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(15);

    private readonly ApiClient apiClient;
    private readonly MobileServerEndpointService endpoints;
    private readonly ObservableCollection<FleetVehicleItem> shown = new();
    private IReadOnlyList<FleetVehicleItem> all = [];
    private CancellationTokenSource? refreshCts;
    private bool pageLoaded;
    private string filter = "all";
    private Guid? expandedId;

    public FleetMapPage(ApiClient apiClient, MobileServerEndpointService endpoints)
    {
        InitializeComponent();
        this.apiClient = apiClient;
        this.endpoints = endpoints;
        VehicleList.ItemsSource = shown;
        FleetWebView.Navigated += (_, e) => pageLoaded = e.Result == WebNavigationResult.Success;
        ApplyFilter();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (FleetWebView.Source is null)
        {
            FleetWebView.Source = endpoints.NavigationUrl;
        }

        refreshCts?.Cancel();
        refreshCts = new CancellationTokenSource();
        SafeUi.Run(() => RefreshLoopAsync(refreshCts.Token));
    }

    protected override void OnDisappearing()
    {
        refreshCts?.Cancel();
        refreshCts = null;
        base.OnDisappearing();
    }

    private async Task RefreshLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await RefreshAsync(cancellationToken);
            try
            {
                await Task.Delay(RefreshInterval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<JsonElement> vehicles;
        try
        {
            vehicles = await apiClient.GetJsonListAsync("api/dispatch/vehicles", cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            StatusLabel.Text = $"Vozila nisu učitana: {ApiClient.DescribeError(ex)}";
            return;
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // The list does not wait for the map.
        all = vehicles.Select(v => new FleetVehicleItem(v, expanded: false)).Where(item => item.Id != Guid.Empty).ToList();
        ApplyFilter();

        // The map may still be loading: try again shortly (ProMapFleet.set answers -1 then).
        var json = JsonSerializer.Serialize(vehicles);
        var moving = all.Count(item => item.IsMoving);
        for (var attempt = 0; attempt < 20 && !cancellationToken.IsCancellationRequested; attempt++)
        {
            if (pageLoaded)
            {
                var result = await FleetWebView.EvaluateJavaScriptAsync($"window.ProMapFleet ? window.ProMapFleet.set({json}) : -1");
                if (int.TryParse(result, out var onMap) && onMap >= 0)
                {
                    StatusLabel.Text = $"{onMap} na mapi · {moving} u vožnji · osveženo {DateTime.Now:HH:mm}";
                    return;
                }
            }

            try
            {
                await Task.Delay(500, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        StatusLabel.Text = $"{all.Count} vozila · mapa se još učitava…";
    }

    // Counters on the chips, the chosen chip marked, the list for that state. The opened
    // vehicle stays open across the 15-second refresh.
    private void ApplyFilter()
    {
        (Button Chip, string Key, string Label)[] chips =
        [
            (FilterAll, "all", "Sva"),
            (FilterMoving, "moving", "Vozi"),
            (FilterStopped, "stopped", "Stoji"),
            (FilterOffline, "offline", "Bez signala"),
        ];
        var brand = Resource("Brand", Colors.SeaGreen);
        var brandOn = Resource("BrandOn", Colors.Black);
        var surface = Resource("SurfaceOverlay", Colors.Transparent);
        var text = Resource("TextPrimary", Colors.White);
        foreach (var (chip, key, label) in chips)
        {
            var count = key == "all" ? all.Count : all.Count(item => item.Motion == key);
            chip.Text = $"{label} {count}";
            chip.BackgroundColor = key == filter ? brand : surface;
            chip.TextColor = key == filter ? brandOn : text;
        }

        shown.Clear();
        foreach (var item in all.Where(item => filter == "all" || item.Motion == filter))
        {
            item.IsExpanded = item.Id == expandedId;
            shown.Add(item);
        }
    }

    // The app's colours (Resources/Styles/Colors.xaml), for the chip that is chosen in code.
    private static Color Resource(string key, Color fallback)
        => Application.Current?.Resources.TryGetValue(key, out var value) == true && value is Color color ? color : fallback;

    private void OnFilterClicked(object? sender, EventArgs e)
    {
        if ((sender as Button)?.CommandParameter is string key)
        {
            filter = key;
            ApplyFilter();
        }
    }

    private void OnVehicleClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is not FleetVehicleItem item)
        {
            return;
        }

        // One vehicle open at a time; a tap on the open one closes it.
        expandedId = item.IsExpanded ? null : item.Id;
        foreach (var other in shown)
        {
            other.IsExpanded = other.Id == expandedId;
        }

        if (expandedId is not null && item.HasPosition)
        {
            FocusOnMap(item);
        }
    }

    private void OnShowOnMapClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is FleetVehicleItem item)
        {
            FocusOnMap(item);
        }
    }

    private void FocusOnMap(FleetVehicleItem item)
    {
        if (!pageLoaded)
        {
            return;
        }

        SafeUi.Run(() => FleetWebView.EvaluateJavaScriptAsync($"window.ProMapFleet && window.ProMapFleet.focus('{item.Id:D}')"));
    }

    private void OnCallClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is not FleetVehicleItem { DriverPhone: { Length: > 0 } phone })
        {
            return;
        }

        SafeUi.Run(async () =>
        {
            if (PhoneDialer.Default.IsSupported)
            {
                PhoneDialer.Default.Open(phone);
            }
            else
            {
                await DisplayAlertAsync("Poziv", $"Ovaj uređaj ne može da zove. Broj vozača: {phone}", "U redu");
            }
        });
    }

    private void OnTripClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is FleetVehicleItem { TripId: { } tripId })
        {
            SafeUi.Run(() => AppNavigation.GoToAsync(AppNavigation.GetTripDetailsRoute(tripId)));
        }
    }

    private void OnBackClicked(object? sender, EventArgs e) => SafeUi.Run(() => Shell.Current.GoToAsync(".."));
}
