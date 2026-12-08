using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Input;
using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile.ViewModels;

/// <summary>A driver the trip can be given to, with the vehicle he drives now.</summary>
public sealed record TripDriverOption(Guid? Id, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// One end of the trip on the form (loading or unloading): the search text, the results
/// under it and the place chosen from them, with the planned day and time.
/// </summary>
public sealed class TripPlaceField : ViewModelBase
{
    private readonly ApiClient apiClient;
    private readonly Func<GeoPoint?> near;
    private CancellationTokenSource? searchCancellation;
    private string searchText = string.Empty;
    private GeocodeResult? chosen;
    private DateTime date = DateTime.Today;
    private TimeSpan time;
    private bool isSearching;

    public TripPlaceField(string caption, TimeSpan time, ApiClient apiClient, Func<GeoPoint?> near)
    {
        Caption = caption;
        this.time = time;
        this.apiClient = apiClient;
        this.near = near;
        PickCommand = new Command<GeocodeResult>(Pick);
        ClearCommand = new Command(() =>
        {
            Chosen = null;
            SearchText = string.Empty;
        });
    }

    public string Caption { get; }

    public ObservableCollection<GeocodeResult> Results { get; } = new();

    public ICommand PickCommand { get; }

    public ICommand ClearCommand { get; }

    public string SearchText
    {
        get => searchText;
        set
        {
            if (!SetProperty(ref searchText, value))
            {
                return;
            }

            // Typing after a choice means another place is wanted.
            if (chosen is not null && value != chosen.DisplayName)
            {
                Chosen = null;
            }

            if (chosen is null)
            {
                _ = SearchAsync(value);
            }
        }
    }

    public GeocodeResult? Chosen
    {
        get => chosen;
        private set
        {
            if (SetProperty(ref chosen, value))
            {
                RaisePropertyChanged(nameof(HasChosen));
                RaisePropertyChanged(nameof(ChosenText));
                RaisePropertyChanged(nameof(HasResults));
            }
        }
    }

    public bool HasChosen => chosen is not null;

    public string ChosenText => chosen is null ? string.Empty : $"✓ {chosen.DisplayName}";

    public bool HasResults => chosen is null && Results.Count > 0;

    public bool IsSearching
    {
        get => isSearching;
        private set => SetProperty(ref isSearching, value);
    }

    public DateTime Date
    {
        get => date;
        set => SetProperty(ref date, value);
    }

    public TimeSpan Time
    {
        get => time;
        set => SetProperty(ref time, value);
    }

    /// <summary>The planned moment in the phone's time zone.</summary>
    public DateTimeOffset PlannedAt => new(DateTime.SpecifyKind(Date.Date + Time, DateTimeKind.Local));

    private void Pick(GeocodeResult? result)
    {
        if (result is null)
        {
            return;
        }

        searchCancellation?.Cancel();
        Chosen = result;
        searchText = result.DisplayName;
        RaisePropertyChanged(nameof(SearchText));
        Results.Clear();
        RaisePropertyChanged(nameof(HasResults));
    }

    private async Task SearchAsync(string text)
    {
        searchCancellation?.Cancel();
        var cancellation = searchCancellation = new CancellationTokenSource();
        var query = text.Trim();
        if (query.Length < 2)
        {
            Results.Clear();
            RaisePropertyChanged(nameof(HasResults));
            IsSearching = false;
            return;
        }

        try
        {
            // The driver is still typing: one request for the last text, not one per letter.
            await Task.Delay(350, cancellation.Token);
            IsSearching = true;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var found = await apiClient.GeocodeAsync(query, timeout.Token, near(), 6);
            if (cancellation.IsCancellationRequested)
            {
                return;
            }

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Results.Clear();
                foreach (var item in found)
                {
                    Results.Add(item);
                }

                RaisePropertyChanged(nameof(HasResults));
            });
        }
        catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException)
        {
            // A newer search replaced this one, or no connection: the list stays as it is.
        }
        finally
        {
            if (ReferenceEquals(searchCancellation, cancellation))
            {
                IsSearching = false;
            }
        }
    }
}

/// <summary>
/// "Nova tura" for the dispatcher away from the computer: customer, loading and unloading
/// place (searched like in navigation), planned times, the driver and optionally the price.
/// Sent as a transport order (the same request as the web "Novi nalog"); the server makes the
/// trip from it and the driver sees it on his phone. The driver brings the vehicle he has now.
/// </summary>
public sealed partial class NewTripViewModel : ViewModelBase
{
    private static readonly CultureInfo Sr = CultureInfo.GetCultureInfo("sr-Latn-RS");
    private static readonly TripDriverOption NoDriver = new(null, "Bez vozača (dodeliti kasnije)");

    private readonly ApiClient apiClient;
    private readonly GpsTracker gpsTracker;
    private readonly IMobileNotifier notifier;
    private string customerName = string.Empty;
    private string orderNumber = string.Empty;
    private string cargoDescription = string.Empty;
    private string priceText = string.Empty;
    private string currency = "EUR";
    private TripDriverOption selectedDriver = NoDriver;
    private string? errorMessage;
    private bool isBusy;
    private bool driversLoaded;

    public NewTripViewModel(ApiClient apiClient, GpsTracker gpsTracker, IMobileNotifier notifier)
    {
        this.apiClient = apiClient;
        this.gpsTracker = gpsTracker;
        this.notifier = notifier;
        Loading = new TripPlaceField("Utovar", new TimeSpan(8, 0, 0), apiClient, Near);
        Unloading = new TripPlaceField("Istovar", new TimeSpan(16, 0, 0), apiClient, Near) { Date = DateTime.Today.AddDays(1) };
        SubmitCommand = new Command(async () => await SubmitAsync(), () => !IsBusy);
    }

    /// <summary>Raised after the server accepted the trip: the page goes back.</summary>
    public event EventHandler? Saved;

    public TripPlaceField Loading { get; }

    public TripPlaceField Unloading { get; }

    /// <summary>Loading, then unloading: the two blocks of the form.</summary>
    public IReadOnlyList<TripPlaceField> Places => [Loading, Unloading];

    public ObservableCollection<TripDriverOption> Drivers { get; } = new() { NoDriver };

    public IReadOnlyList<string> CurrencyOptions { get; } = ["EUR", "RSD", "BAM", "MKD", "ALL", "HUF", "RON", "BGN", "CZK", "PLN", "CHF"];

    public ICommand SubmitCommand { get; }

    public string CustomerName
    {
        get => customerName;
        set => SetProperty(ref customerName, value);
    }

    public string OrderNumber
    {
        get => orderNumber;
        set => SetProperty(ref orderNumber, value);
    }

    public string CargoDescription
    {
        get => cargoDescription;
        set => SetProperty(ref cargoDescription, value);
    }

    public string PriceText
    {
        get => priceText;
        set => SetProperty(ref priceText, value);
    }

    public string Currency
    {
        get => currency;
        set => SetProperty(ref currency, value ?? "EUR");
    }

    public TripDriverOption SelectedDriver
    {
        get => selectedDriver;
        set
        {
            if (SetProperty(ref selectedDriver, value ?? NoDriver))
            {
                RaisePropertyChanged(nameof(SubmitText));
            }
        }
    }

    public string? ErrorMessage
    {
        get => errorMessage;
        private set => SetProperty(ref errorMessage, value);
    }

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (SetProperty(ref isBusy, value))
            {
                RaisePropertyChanged(nameof(SubmitText));
                MainThread.BeginInvokeOnMainThread(() => (SubmitCommand as Command)?.ChangeCanExecute());
            }
        }
    }

    public string SubmitText => IsBusy ? "Slanje…" : SelectedDriver.Id is null ? "Napravi turu" : "Napravi i dodeli turu";

    /// <summary>A fresh form each time the page opens; the drivers are read once.</summary>
    public async Task PrepareAsync()
    {
        if (string.IsNullOrWhiteSpace(OrderNumber))
        {
            OrderNumber = $"N-{DateTime.Now:yyMMdd-HHmm}";
        }

        if (driversLoaded)
        {
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var driversTask = apiClient.GetJsonListAsync("api/business/drivers", timeout.Token);
            var vehiclesTask = apiClient.GetJsonListAsync("api/business/vehicles", timeout.Token);
            var drivers = await driversTask.ConfigureAwait(false);
            var vehicles = await vehiclesTask.ConfigureAwait(false);
            var registrations = vehicles
                .Where(v => Id(v, "id") is not null)
                .ToDictionary(v => Id(v, "id")!.Value, v => Text(v, "registration") ?? "vozilo");

            // DriverStatus: Active = 0; a driver on leave or suspended is not offered.
            var options = drivers
                .Where(d => Id(d, "id") is not null && (!d.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.Number || status.GetInt32() == 0))
                .Select(d =>
                {
                    var vehicle = Id(d, "currentVehicleId") is { } vehicleId && registrations.TryGetValue(vehicleId, out var registration) ? registration : "bez vozila";
                    return new TripDriverOption(Id(d, "id"), $"{Text(d, "fullName") ?? "Vozač"} · {vehicle}");
                })
                .OrderBy(option => option.Label, StringComparer.Create(Sr, ignoreCase: true))
                .ToList();

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Drivers.Clear();
                Drivers.Add(NoDriver);
                foreach (var option in options)
                {
                    Drivers.Add(option);
                }

                // One driver in the company: he is the obvious choice.
                SelectedDriver = options.Count == 1 ? options[0] : NoDriver;
                driversLoaded = true;
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            ErrorMessage = "Vozači nisu učitani (nema veze sa serverom). Tura se može napraviti bez vozača.";
        }
    }

    private GeoPoint? Near() => gpsTracker.LastLocation is { } fix ? new GeoPoint(fix.Latitude, fix.Longitude) : null;

    private async Task SubmitAsync()
    {
        if (IsBusy)
        {
            return;
        }

        ErrorMessage = null;
        if (string.IsNullOrWhiteSpace(CustomerName))
        {
            ErrorMessage = "Unesite klijenta.";
            return;
        }

        if (string.IsNullOrWhiteSpace(OrderNumber))
        {
            ErrorMessage = "Unesite broj naloga.";
            return;
        }

        if (Loading.Chosen is not { } from || Unloading.Chosen is not { } to)
        {
            ErrorMessage = "Izaberite mesto utovara i mesto istovara iz rezultata pretrage.";
            return;
        }

        if (Unloading.PlannedAt <= Loading.PlannedAt)
        {
            ErrorMessage = "Istovar mora biti posle utovara.";
            return;
        }

        decimal? price = null;
        if (!string.IsNullOrWhiteSpace(PriceText))
        {
            if (!decimal.TryParse(PriceText.Replace('.', ','), NumberStyles.Number, Sr, out var parsed) || parsed < 0)
            {
                ErrorMessage = "Cena nije ispravan broj.";
                return;
            }

            price = parsed;
        }

        var driver = SelectedDriver;
        IsBusy = true;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await apiClient.PostJsonAsync("api/business/orders", new
            {
                orderNumber = OrderNumber.Trim(),
                customerName = CustomerName.Trim(),
                priority = "Normal",
                cargoDescription = string.IsNullOrWhiteSpace(CargoDescription) ? null : CargoDescription.Trim(),
                driverId = driver.Id,
                transportPrice = price,
                currency = Currency,
                stops = new[] { Stop("Loading", from, Loading.PlannedAt), Stop("Unloading", to, Unloading.PlannedAt) },
            }, timeout.Token).ConfigureAwait(false);

            await notifier.ShowSuccessAsync(driver.Id is null
                ? $"Tura {from.Title} → {to.Title} je napravljena. Vozač se dodeljuje kasnije."
                : $"Tura {from.Title} → {to.Title} je dodeljena: {driver.Label}.").ConfigureAwait(false);

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Reset();
                Saved?.Invoke(this, EventArgs.Empty);
            });
        }
        catch (HttpRequestException ex)
        {
            ErrorMessage = ex.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Prijavite se ponovo.",
                HttpStatusCode.Forbidden => "Ovaj nalog nema pravo da pravi ture (potrebno: nalozi ili dispečing).",
                null => "Nema veze sa serverom. Tura nije poslata; pokušajte ponovo kad bude signala.",
                _ => ServerMessage(ex.Message) ?? "Server nije prihvatio turu.",
            };
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = "Server ne odgovara. Proverite u listi tura da li je tura napravljena pre ponovnog slanja.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static object Stop(string type, GeocodeResult place, DateTimeOffset plannedAt) => new
    {
        type,
        name = place.Title,
        address = place.DisplayName,
        city = place.Title,
        latitude = place.Lat,
        longitude = place.Lon,
        plannedAt,
        serviceMinutes = 0,
    };

    private void Reset()
    {
        CustomerName = string.Empty;
        OrderNumber = string.Empty;
        CargoDescription = string.Empty;
        PriceText = string.Empty;
        Loading.ClearCommand.Execute(null);
        Unloading.ClearCommand.Execute(null);
    }

    // The server answers { code, message } with a Serbian text for the form.
    private static string? ServerMessage(string exceptionMessage)
        => ServerMessagePattern().Match(exceptionMessage) is { Success: true } match ? Regex.Unescape(match.Groups[1].Value) : null;

    [GeneratedRegex("\"message\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"")]
    private static partial Regex ServerMessagePattern();

    private static Guid? Id(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && Guid.TryParse(value.GetString(), out var id) ? id : null;

    private static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
