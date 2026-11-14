using System.Text.Json;
using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile.Views;

/// <summary>
/// Flota uživo: the map page of navigation with the company's vehicles on it. The app reads
/// the vehicles (it has the sign-in) and hands them to the page every 15 s while it shows.
/// </summary>
public partial class FleetMapPage : ContentPage
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(15);

    private readonly ApiClient apiClient;
    private readonly MobileServerEndpointService endpoints;
    private CancellationTokenSource? refreshCts;
    private bool pageLoaded;

    public FleetMapPage(ApiClient apiClient, MobileServerEndpointService endpoints)
    {
        InitializeComponent();
        this.apiClient = apiClient;
        this.endpoints = endpoints;
        FleetWebView.Navigated += (_, e) => pageLoaded = e.Result == WebNavigationResult.Success;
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

        // The map may still be loading: try again shortly (ProMapFleet.set answers -1 then).
        var json = JsonSerializer.Serialize(vehicles);
        for (var attempt = 0; attempt < 20 && !cancellationToken.IsCancellationRequested; attempt++)
        {
            if (pageLoaded)
            {
                var result = await FleetWebView.EvaluateJavaScriptAsync($"window.ProMapFleet ? window.ProMapFleet.set({json}) : -1");
                if (int.TryParse(result, out var shown) && shown >= 0)
                {
                    var moving = vehicles.Count(v => v.TryGetProperty("motion", out var m) && m.GetString() == "moving");
                    StatusLabel.Text = $"{shown} na mapi · {moving} u vožnji · osveženo {DateTime.Now:HH:mm}";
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

        StatusLabel.Text = "Mapa se još učitava…";
    }

    private void OnBackClicked(object? sender, EventArgs e) => SafeUi.Run(() => Shell.Current.GoToAsync(".."));
}
