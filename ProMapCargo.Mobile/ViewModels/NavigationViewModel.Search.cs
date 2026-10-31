using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;

namespace ProMapCargo.Mobile.ViewModels;

// Where to: place search (server, then the phone's place index), start and destination fields.
public partial class NavigationViewModel
{
    private async Task SearchAsync(string query)
    {
        searchCts?.Cancel();
        var cts = searchCts = new CancellationTokenSource();
        var field = activeField;

        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 3)
        {
            ReplaceItems(Suggestions, []);
            RaisePropertyChanged(nameof(HasSuggestions));
            return;
        }

        try
        {
            await Task.Delay(350, cts.Token);
            var results = await GeocodeWithFallbackAsync(query.Trim(), cts.Token);
            if (cts.IsCancellationRequested) return;
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                suggestionsField = field;
                ReplaceItems(Suggestions, results);
                RaisePropertyChanged(nameof(HasSuggestions));
            });
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                ReplaceItems(Suggestions, []);
                RaisePropertyChanged(nameof(HasSuggestions));
            });
        }
    }

    private void SelectSuggestion(GeocodeResult? item)
    {
        if (item is null) return;
        suppressSearch = true;
        var lat = item.Lat.ToString("0.000000", CultureInfo.InvariantCulture);
        var lon = item.Lon.ToString("0.000000", CultureInfo.InvariantCulture);
        if (suggestionsField == "start")
        {
            StartQuery = item.Title;
            StartLatitude = lat;
            StartLongitude = lon;
        }
        else
        {
            DestinationQuery = item.Title;
            DestinationLatitude = lat;
            DestinationLongitude = lon;
            destinationLabel = item.Title;
        }
        suppressSearch = false;
        // A place was picked: an error about the field typed before it no longer applies.
        ErrorMessage = string.Empty;
        ReplaceItems(Suggestions, []);
        RaisePropertyChanged(nameof(HasSuggestions));
    }

    private async Task UseMyLocationAsync()
    {
        if (!await EnsureCurrentLocationAsync(showWarnings: true).ConfigureAwait(false) || CurrentLocation is null)
        {
            ErrorMessage = "GPS lokacija još nije dostupna.";
            return;
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            suppressSearch = true;
            StartQuery = MyLocationLabel;
            StartLatitude = CurrentLocation.Lat.ToString("0.000000", CultureInfo.InvariantCulture);
            StartLongitude = CurrentLocation.Lon.ToString("0.000000", CultureInfo.InvariantCulture);
            suppressSearch = false;
            ReplaceItems(Suggestions, []);
            RaisePropertyChanged(nameof(HasSuggestions));
        });
    }

    private void SwapPoints()
    {
        suppressSearch = true;
        (StartQuery, DestinationQuery) = (DestinationQuery, StartQuery);
        (StartLatitude, DestinationLatitude) = (DestinationLatitude, StartLatitude);
        (StartLongitude, DestinationLongitude) = (DestinationLongitude, StartLongitude);
        destinationLabel = string.IsNullOrEmpty(DestinationLatitude) ? null : DestinationQuery;
        suppressSearch = false;
    }

    /// <summary>
    /// Fills in route points the driver typed but did not pick from the suggestions
    /// (TomTom-style): an empty start or "Moja lokacija" means the current GPS fix,
    /// any other text is geocoded and the best match is used.
    /// </summary>
    private async Task<bool> ResolveMissingPointsAsync()
    {
        if (string.IsNullOrEmpty(StartLatitude))
        {
            var query = StartQuery?.Trim() ?? "";
            if (query.Length == 0 || string.Equals(query, MyLocationLabel, StringComparison.OrdinalIgnoreCase))
            {
                if (CurrentLocation is null)
                {
                    try
                    {
                        var fix = await Geolocation.Default.GetLocationAsync(
                            new GeolocationRequest(GeolocationAccuracy.Medium, TimeSpan.FromSeconds(10)));
                        if (fix is not null)
                        {
                            CurrentLocation = new GeoPoint(fix.Latitude, fix.Longitude);
                        }
                    }
                    catch
                    {
                        // Permission denied or GPS off: reported below.
                    }
                }

                if (CurrentLocation is null)
                {
                    ErrorMessage = "GPS lokacija još nije dostupna. Uključite lokaciju ili unesite polaznu adresu.";
                    return false;
                }

                await UseMyLocationAsync().ConfigureAwait(false);
            }
            else if (await GeocodeFirstAsync(query) is { } start)
            {
                await MainThread.InvokeOnMainThreadAsync(() => SetPoint("start", start));
            }
            else
            {
                ErrorMessage = $"Polazna adresa „{query}“ nije pronađena.";
                return false;
            }
        }

        if (string.IsNullOrEmpty(DestinationLatitude))
        {
            var query = DestinationQuery?.Trim() ?? "";
            if (query.Length == 0)
            {
                ErrorMessage = "Unesite odredište.";
                return false;
            }

            if (await GeocodeFirstAsync(query) is { } destination)
            {
                await MainThread.InvokeOnMainThreadAsync(() => SetPoint("destination", destination));
            }
            else
            {
                ErrorMessage = $"Odredište „{query}“ nije pronađeno.";
                return false;
            }
        }

        return true;
    }

    private async Task<GeocodeResult?> GeocodeFirstAsync(string query)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var results = await GeocodeWithFallbackAsync(query, cts.Token);
            return results.FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Server geocoder first; without a connection (or no answer) the place index of
    /// the installed offline package on the phone.
    /// </summary>
    private async Task<List<GeocodeResult>> GeocodeWithFallbackAsync(string query, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            var online = RankSerbiaFirst(await apiClient.GeocodeAsync(query, timeout.Token));
            if (online.Count > 0)
            {
                return online;
            }
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // No connection: fall through to the phone.
        }

        cancellationToken.ThrowIfCancellationRequested();
        var offline = await offlineEngine.SearchAsync(query, CurrentLocation, 8, cancellationToken);
        return offline.ToList();
    }

    // The fleet drives in Serbia: "Nis" must mean Niš before Nice. Keeps the geocoder's
    // order within each group (stable sort).
    private static List<GeocodeResult> RankSerbiaFirst(IEnumerable<GeocodeResult> results) =>
        results
            .OrderByDescending(result =>
                result.DisplayName.Contains("Србија", StringComparison.OrdinalIgnoreCase) ||
                result.DisplayName.Contains("Srbija", StringComparison.OrdinalIgnoreCase) ||
                result.DisplayName.Contains("Serbia", StringComparison.OrdinalIgnoreCase))
            .ToList();

    // Sets a resolved point without triggering a new search (keeps the typed text).
    private void SetPoint(string field, GeocodeResult item)
    {
        suppressSearch = true;
        var lat = item.Lat.ToString("0.000000", CultureInfo.InvariantCulture);
        var lon = item.Lon.ToString("0.000000", CultureInfo.InvariantCulture);
        if (field == "start")
        {
            StartLatitude = lat;
            StartLongitude = lon;
        }
        else
        {
            DestinationLatitude = lat;
            DestinationLongitude = lon;
            destinationLabel = string.IsNullOrWhiteSpace(DestinationQuery) ? item.Title : DestinationQuery;
        }
        suppressSearch = false;
        ReplaceItems(Suggestions, []);
        RaisePropertyChanged(nameof(HasSuggestions));
    }

    private void ToggleRouteInput()
    {
        IsRouteInputVisible = !IsRouteInputVisible;
    }
}
