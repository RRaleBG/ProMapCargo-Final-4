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
    private string searchStatus = string.Empty;

    /// <summary>"Tražim…", "Nema rezultata…" under the field; empty when the list speaks for itself.</summary>
    public string SearchStatus
    {
        get => searchStatus;
        private set
        {
            if (SetProperty(ref searchStatus, value))
            {
                RaisePropertyChanged(nameof(HasSearchStatus));
            }
        }
    }

    public bool HasSearchStatus => SearchStatus.Length > 0;

    /// <summary>
    /// The field got the focus: an empty one shows the recent destinations right away, so a
    /// usual place is one tap away without typing.
    /// </summary>
    public void OnSearchFieldFocused(string field)
    {
        activeField = field;
        var text = field == "start" ? StartQuery : DestinationQuery;
        if (string.IsNullOrWhiteSpace(text) || string.Equals(text, MyLocationLabel, StringComparison.OrdinalIgnoreCase))
        {
            ShowSuggestions(field, RecentSuggestions(), string.Empty);
        }
    }

    private async Task SearchAsync(string query)
    {
        searchCts?.Cancel();
        var cts = searchCts = new CancellationTokenSource();
        var field = activeField;
        var text = query?.Trim() ?? string.Empty;

        if (text.Length == 0)
        {
            ShowSuggestions(field, RecentSuggestions(), string.Empty);
            return;
        }

        // "44.8125, 20.4612" (from a message or a delivery note): the point itself.
        if (TryParseCoordinates(text) is { } point)
        {
            ShowSuggestions(field, [point], string.Empty);
            return;
        }

        if (text.Length < 3)
        {
            // Recent places still narrow down while the first letters are typed.
            ShowSuggestions(field, RecentSuggestions(text), string.Empty);
            return;
        }

        try
        {
            await Task.Delay(200, cts.Token);
            await MainThread.InvokeOnMainThreadAsync(() => SearchStatus = "Tražim…");

            // The phone's place index answers in milliseconds, the server needs the network
            // (seconds on a weak signal): both start now, the phone's results show at once and
            // the server's replace them when they come.
            var recent = RecentSuggestions(text);
            var offlineTask = offlineEngine.SearchAsync(text, CurrentLocation, 8, cts.Token);
            var onlineTask = GeocodeOnlineAsync(text, cts.Token);

            if (await Task.WhenAny(offlineTask, (Task)onlineTask) == offlineTask && !onlineTask.IsCompleted)
            {
                var quick = await SafeResultAsync(offlineTask);
                if (cts.IsCancellationRequested) return;
                if (quick.Count > 0)
                {
                    ShowSuggestions(field, Merge(recent, quick), "Tražim i na serveru…");
                }
            }

            var answer = await onlineTask;
            if (cts.IsCancellationRequested) return;
            var online = answer ?? [];
            if (online.Count > 0)
            {
                ShowSuggestions(field, Merge(recent, online), ContextNote(text, online));
                return;
            }

            var offline = await SafeResultAsync(offlineTask);
            if (cts.IsCancellationRequested) return;
            var merged = Merge(recent, offline);
            // null = the server could not be asked; an empty list = it found nothing.
            var status = merged.Count == 0
                ? $"Nema rezultata za „{text}“. Probajte samo naziv mesta ili ulice."
                : ContextNote(text, offline) is { Length: > 0 } note ? note
                : offline.Count > 0 && answer is null ? "Bez veze sa serverom: rezultati sa telefona (offline region)." : string.Empty;
            // Also when the phone's results were already shown: "Tražim i na serveru…" must go.
            ShowSuggestions(field, merged, status);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            ShowSuggestions(field, [], "Pretraga trenutno ne radi. Proverite vezu ili instalirajte offline region.");
        }
    }

    /// <summary>"Nije pronađeno u Beogradu…" when the part after the comma matched nothing.</summary>
    private static string ContextNote(string text, IReadOnlyList<GeocodeResult> results)
    {
        var comma = text.IndexOf(',');
        if (comma < 0 || results.Count == 0 || !results.All(r => r.ContextIgnored))
        {
            return string.Empty;
        }

        var place = text[(comma + 1)..].Trim();
        return $"„{text[..comma].Trim()}“ nije pronađeno u mestu „{place}“. Prikazana su druga mesta istog naziva.";
    }

    // Recent places that match go first: the driver usually drives to the same ones.
    private static List<GeocodeResult> Merge(IReadOnlyList<GeocodeResult> recent, IEnumerable<GeocodeResult> results)
        => recent
            .Concat(results.Where(result => !recent.Any(r => Math.Abs(r.Lat - result.Lat) < 0.001 && Math.Abs(r.Lon - result.Lon) < 0.001)))
            .Take(10)
            .ToList();

    private static async Task<IReadOnlyList<GeocodeResult>> SafeResultAsync(Task<IReadOnlyList<GeocodeResult>> task)
    {
        try
        {
            return await task;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return [];
        }
    }

    /// <summary>The server geocoder (nearer place first); null without a connection or after 6 s, empty when it found nothing.</summary>
    private async Task<IReadOnlyList<GeocodeResult>?> GeocodeOnlineAsync(string query, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            // Of two places with the same name the nearer one first (without a fix, Serbia
            // first: "Nis" is Niš before Nice).
            var online = await apiClient.GeocodeAsync(query, timeout.Token, CurrentLocation);
            return CurrentLocation is null ? RankSerbiaFirst(online) : online.ToList();
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }
    private void ShowSuggestions(string field, IReadOnlyList<GeocodeResult> results, string status)
    {
        foreach (var result in results)
        {
            result.DistanceText = DistanceFromTruck(result);
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            suggestionsField = field;
            ReplaceItems(Suggestions, results);
            RaisePropertyChanged(nameof(HasSuggestions));
            SearchStatus = status;
        });
    }

    private string DistanceFromTruck(GeocodeResult result)
    {
        if (CurrentLocation is not { } truck || result.Type == "coordinates")
        {
            return string.Empty;
        }

        var km = Location.CalculateDistance(truck.Lat, truck.Lon, result.Lat, result.Lon, DistanceUnits.Kilometers);
        return km < 1 ? $"{km * 1000:0} m" : km < 10 ? $"{km:0.0} km" : $"{km:0} km";
    }

    private static List<GeocodeResult> RecentSuggestions(string? filter = null)
        => RecentDestinations.Load()
            .Where(item => string.IsNullOrEmpty(filter) ||
                           ProMapCargo.OfflineRouting.TextNormalizer.Key(item.Title).Contains(ProMapCargo.OfflineRouting.TextNormalizer.Key(filter), StringComparison.Ordinal))
            .Select(item => new GeocodeResult
            {
                Lat = item.Latitude,
                Lon = item.Longitude,
                DisplayName = item.Address is { Length: > 0 } address ? $"{item.Title}, {address}" : item.Title,
                Type = "recent",
            })
            .ToList();

    private static GeocodeResult? TryParseCoordinates(string text)
    {
        var parts = text.Replace(';', ',').Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 ||
            !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
            !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ||
            lat is < -90 or > 90 || lon is < -180 or > 180 ||
            // "12 34" is a house number, not a point: real coordinates have decimals.
            !parts[0].Contains('.') || !parts[1].Contains('.'))
        {
            return null;
        }

        return new GeocodeResult
        {
            Lat = lat,
            Lon = lon,
            // No comma: the whole pair is the title of the suggestion.
            DisplayName = $"{lat.ToString("0.00000", CultureInfo.InvariantCulture)} {lon.ToString("0.00000", CultureInfo.InvariantCulture)}",
            Type = "coordinates",
        };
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
        SearchStatus = string.Empty;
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
            // Server first for the best match; the phone's index when there is no answer.
            var online = await GeocodeOnlineAsync(query, cts.Token) ?? [];
            return online.Count > 0
                ? online[0]
                : (await offlineEngine.SearchAsync(query, CurrentLocation, 1, cts.Token)).FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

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
        SearchStatus = string.Empty;
        ReplaceItems(Suggestions, []);
        RaisePropertyChanged(nameof(HasSuggestions));
    }

    /// <summary>
    /// Fuel, truck stops and parking, border crossings still ahead of the truck on the route
    /// (from the offline place index), with the distance to drive to each.
    /// </summary>
    public async Task<IReadOnlyList<(OfflineRoutingEngine.PlaceAlongRoute Place, double AheadMeters)>> PlacesAheadAsync(CancellationToken cancellationToken)
    {
        var route = RoutePolylinePoints.ToList();
        var travelled = CurrentLocation is { } truck ? RouteProgressMeters(truck) ?? 0 : 0;
        var places = await offlineEngine.PlacesAlongAsync(route, travelled, 15, cancellationToken).ConfigureAwait(false);
        return places.Select(place => (place, place.AlongMeters - travelled)).ToList();
    }

    /// <summary>All places for trucks along the whole route, for the map (from the offline place index).</summary>
    public async Task<IReadOnlyList<Maps.MapPlace>> PlacesOnRouteAsync(CancellationToken cancellationToken)
    {
        var route = RoutePolylinePoints.ToList();
        // The index of a large region takes tens of MB: not on a device that is short of memory.
        if (route.Count < 2 || !DeviceMemory.CanTake(64 * 1024 * 1024))
        {
            return [];
        }

        var places = await offlineEngine.PlacesForMapAsync(route, cancellationToken).ConfigureAwait(false);
        return places.Select(place => new Maps.MapPlace(place.Kind switch
        {
            ProMapCargo.OfflineRouting.PlaceKind.Fuel => "fuel",
            ProMapCargo.OfflineRouting.PlaceKind.TruckStop => "truckstop",
            ProMapCargo.OfflineRouting.PlaceKind.TruckParking => "parking",
            ProMapCargo.OfflineRouting.PlaceKind.BorderCrossing => "border",
            ProMapCargo.OfflineRouting.PlaceKind.Warehouse => "warehouse",
            _ => "company",
        }, place.Name, place.Lat, place.Lon, place.AlongMeters)).ToList();
    }

    /// <summary>How far ahead of the truck a place on the route is; negative behind it, null off the route.</summary>
    public double? MetersAhead(double alongMeters)
        => alongMeters - (CurrentLocation is { } truck ? RouteProgressMeters(truck) : 0);

    /// <summary>Drives to a place (fuel, parking) instead of the destination.</summary>
    public async Task NavigateToPlaceAsync(string name, double latitude, double longitude)
    {
        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            suppressSearch = true;
            DestinationQuery = name;
            DestinationLatitude = latitude.ToString("0.000000", CultureInfo.InvariantCulture);
            DestinationLongitude = longitude.ToString("0.000000", CultureInfo.InvariantCulture);
            destinationLabel = name;
            suppressSearch = false;
        });

        await RerouteFromCurrentLocationAsync().ConfigureAwait(false);
    }

    private void ToggleRouteInput()
    {
        IsRouteInputVisible = !IsRouteInputVisible;
    }
}
