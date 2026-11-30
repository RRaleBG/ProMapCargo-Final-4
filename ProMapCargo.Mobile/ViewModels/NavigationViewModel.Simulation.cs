using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;

namespace ProMapCargo.Mobile.ViewModels;

// Drive simulation along the route, for testing without driving.
public partial class NavigationViewModel
{
    private void ToggleSimulation()
    {
        if (simulationCts is { } running)
        {
            running.Cancel();
            simulationCts = null;
            RaiseSimulationChanged();
            return;
        }

        if (RoutePolylinePoints.Count < 2)
        {
            _ = notifier.ShowInfoAsync("Prvo izračunajte rutu, pa pokrenite simulaciju.");
            return;
        }

        var cts = new CancellationTokenSource();
        simulationCts = cts;
        RaiseSimulationChanged();
        _ = RunSimulationAsync(RoutePolylinePoints.ToList(), cts);
    }

    private void RaiseSimulationChanged()
    {
        RaisePropertyChanged(nameof(IsSimulating));
        RaisePropertyChanged(nameof(SimulationButtonText));
        RaisePropertyChanged(nameof(SimulationButtonIcon));
    }

    private async Task RunSimulationAsync(IReadOnlyList<GeoPoint> route, CancellationTokenSource cts)
    {
        try
        {
            var segment = 0;
            var intoSegment = 0.0;

            while (!cts.IsCancellationRequested && segment < route.Count - 1)
            {
                var from = route[segment];
                var to = route[segment + 1];
                var length = DistanceMeters(from, to);
                var t = length > 0 ? Math.Min(1, intoSegment / length) : 1;
                var lat = from.Lat + (to.Lat - from.Lat) * t;
                var lon = from.Lon + (to.Lon - from.Lon) * t;

                var course = Bearing(from, to);
                await MainThread.InvokeOnMainThreadAsync(() => UpdateCurrentLocation(lat, lon, SimulationSpeedMps, 5, course));
                await Task.Delay(1000, cts.Token);

                // Advance one second of driving, across as many route points as needed.
                intoSegment += SimulationSpeedMps;
                while (segment < route.Count - 1)
                {
                    var segmentLength = DistanceMeters(route[segment], route[segment + 1]);
                    if (intoSegment <= segmentLength)
                    {
                        break;
                    }

                    intoSegment -= segmentLength;
                    segment++;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(simulationCts, cts))
            {
                simulationCts = null;
                await MainThread.InvokeOnMainThreadAsync(RaiseSimulationChanged);
            }

            cts.Dispose();
        }
    }
}
