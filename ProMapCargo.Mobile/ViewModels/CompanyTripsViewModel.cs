using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows.Input;
using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile.ViewModels;

/// <summary>A trip of the company in the administrator's / dispatcher's list on the phone.</summary>
public sealed record CompanyTripItem(Guid Id, string Title, string Status, string Detail, double Progress)
{
    public string ProgressText => $"{Math.Round(Progress)} %";
    public double ProgressValue => Math.Clamp(Progress / 100d, 0, 1);
}

/// <summary>
/// "Tura" for an administrator or dispatcher (no driver profile): all trips of the company,
/// a tap shows what the web "Detalji ture" shows (driver, vehicle, stops, price, earning,
/// advance, costs).
/// </summary>
public sealed class CompanyTripsViewModel : ViewModelBase
{
    private static readonly string[] TripStatuses = ["Planirana", "Aktivna", "Pauzirana", "Završena", "Otkazana"];
    private static readonly CultureInfo Serbian = CultureInfo.GetCultureInfo("sr-Latn-RS");

    private readonly ApiClient apiClient;
    private readonly IMobileNotifier notifier;
    private string detailTitle = string.Empty;
    private string detailText = string.Empty;
    private string status = string.Empty;

    public CompanyTripsViewModel(ApiClient apiClient, IMobileNotifier notifier)
    {
        this.apiClient = apiClient;
        this.notifier = notifier;
        OpenTripCommand = new Command<CompanyTripItem>(trip => SafeUi.Run(() => OpenAsync(trip)));
        CloseDetailCommand = new Command(() => { DetailTitle = string.Empty; DetailText = string.Empty; });
    }

    public ObservableCollection<CompanyTripItem> Trips { get; } = new();

    public ICommand OpenTripCommand { get; }

    public ICommand CloseDetailCommand { get; }

    public string Status
    {
        get => status;
        private set => SetProperty(ref status, value);
    }

    public string DetailTitle
    {
        get => detailTitle;
        private set
        {
            if (SetProperty(ref detailTitle, value))
            {
                RaisePropertyChanged(nameof(HasDetail));
            }
        }
    }

    public string DetailText
    {
        get => detailText;
        private set => SetProperty(ref detailText, value);
    }

    public bool HasDetail => !string.IsNullOrEmpty(DetailTitle);

    public async Task LoadAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var tripsTask = apiClient.GetJsonListAsync("api/business/trips", timeout.Token);
            var driversTask = apiClient.GetJsonListAsync("api/business/drivers", timeout.Token);
            var vehiclesTask = apiClient.GetJsonListAsync("api/business/vehicles", timeout.Token);
            var ordersTask = apiClient.GetJsonListAsync("api/business/orders", timeout.Token);
            await Task.WhenAll(tripsTask, driversTask, vehiclesTask, ordersTask).ConfigureAwait(false);

            var drivers = ById(driversTask.Result, "fullName");
            var vehicles = ById(vehiclesTask.Result, "registration");
            var orders = ById(ordersTask.Result, "orderNumber");

            var items = tripsTask.Result
                .Select(trip =>
                {
                    var number = Text(trip, "tripNumber")
                                 ?? (Id(trip, "transportOrderId") is { } orderId && orders.TryGetValue(orderId, out var order) ? order : "bez broja");
                    var statusIndex = trip.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetInt32() : -1;
                    var driver = Id(trip, "driverId") is { } d && drivers.TryGetValue(d, out var driverName) ? driverName : "bez vozača";
                    var vehicle = Id(trip, "vehicleId") is { } v && vehicles.TryGetValue(v, out var registration) ? registration : "bez vozila";
                    var progress = trip.TryGetProperty("routeProgressPercent", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : 0;
                    return (StatusIndex: statusIndex, Item: new CompanyTripItem(
                        Id(trip, "id") ?? Guid.Empty,
                        $"Tura {number}",
                        statusIndex is >= 0 and < 5 ? TripStatuses[statusIndex] : "—",
                        $"{driver} · {vehicle}",
                        progress));
                })
                // Active first, then planned, paused, finished.
                .OrderBy(x => x.StatusIndex switch { 1 => 0, 0 => 1, 2 => 2, _ => 3 })
                .Select(x => x.Item)
                .ToList();

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Trips.Clear();
                foreach (var item in items)
                {
                    Trips.Add(item);
                }

                Status = $"{items.Count} tura firme · osveženo {DateTime.Now:HH:mm}";
            });
        }
        catch (Exception ex)
        {
            await MainThread.InvokeOnMainThreadAsync(() => Status = $"Ture nisu učitane: {ApiClient.DescribeError(ex)}");
        }
    }

    private async Task OpenAsync(CompanyTripItem? trip)
    {
        if (trip is null || trip.Id == Guid.Empty)
        {
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            if (await apiClient.GetTripDetailsAsync(trip.Id, timeout.Token).ConfigureAwait(false) is not { } details)
            {
                return;
            }

            var text = Describe(details);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                DetailTitle = trip.Title;
                DetailText = text;
            });
        }
        catch (Exception ex)
        {
            await notifier.ShowErrorAsync($"Detalji ture nisu učitani: {ApiClient.DescribeError(ex)}").ConfigureAwait(false);
        }
    }

    private static string Describe(JsonElement details)
    {
        var text = new StringBuilder();
        var order = Child(details, "order");
        var driver = Child(details, "driver");
        var vehicle = Child(details, "vehicle");
        var financial = Child(details, "financial");
        var currency = Text(financial, "currency") ?? "EUR";

        if (order is { } o)
        {
            text.AppendLine($"Nalog {Text(o, "orderNumber")} · {Text(o, "customerName")}");
            if (Text(o, "cargoDescription") is { } cargo) text.AppendLine($"Teret: {cargo}");
        }

        text.AppendLine($"Vozač: {(driver is { } d ? $"{Text(d, "fullName")} {Text(d, "phone")}".Trim() : "nije dodeljen")}");
        text.AppendLine($"Vozilo: {(vehicle is { } v ? Text(v, "registration") : "nije dodeljeno")}");

        if (order is { } withStops && withStops.TryGetProperty("stops", out var stops) && stops.ValueKind == JsonValueKind.Array)
        {
            text.AppendLine();
            text.AppendLine("Stanice:");
            foreach (var stop in stops.EnumerateArray())
            {
                var kind = Text(stop, "type") switch
                {
                    "Loading" => "Utovar",
                    "Unloading" => "Istovar",
                    "LoadingAndUnloading" => "Utovar + istovar",
                    "Border" => "Granica",
                    _ => "Tačka",
                };
                text.AppendLine($"{Number(stop, "sequence"):0}. {kind}: {Text(stop, "name")} · {Text(stop, "address") ?? Text(stop, "city")}");
            }
        }

        if (financial is { } f)
        {
            text.AppendLine();
            if (Number(f, "transportPrice") is { } price) text.AppendLine($"Cena prevoza: {Money(price, currency)}");
            if (Number(f, "driverEarningAmount") is { } earning) text.AppendLine($"Zarada vozača: {Money(earning, currency)} ({Number(f, "driverEarningPercent"):0.##} %)");
            if (Number(f, "advanceAmount") is { } advance)
            {
                var balance = Number(f, "advanceBalance") ?? 0;
                text.AppendLine($"Akontacija: {Money(advance, currency)} · opravdano {Money(Number(f, "advanceSpentAmount") ?? 0, currency)} · " +
                                (balance > 0 ? $"vozač vraća {Money(balance, currency)}" : balance < 0 ? $"firma duguje {Money(-balance, currency)}" : "izmireno"));
            }

            text.AppendLine($"Troškovi: {Money(Number(f, "spentAmount") ?? 0, currency)} · na čekanju {Money(Number(f, "pendingAmount") ?? 0, currency)}");
        }

        return text.ToString().TrimEnd();
    }

    private static Dictionary<Guid, string> ById(IEnumerable<JsonElement> items, string nameProperty)
        => items
            .Select(item => (Id: Id(item, "id"), Name: Text(item, nameProperty)))
            .Where(x => x.Id is not null && x.Name is not null)
            .GroupBy(x => x.Id!.Value)
            .ToDictionary(g => g.Key, g => g.First().Name!);

    private static JsonElement? Child(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var child) && child.ValueKind == JsonValueKind.Object ? child : null;

    private static string? Text(JsonElement? element, string name)
        => element is { ValueKind: JsonValueKind.Object } e && e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } s ? s : null;

    private static decimal? Number(JsonElement? element, string name)
        => element is { ValueKind: JsonValueKind.Object } e && e.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDecimal() : null;

    private static Guid? Id(JsonElement element, string name)
        => Text(element, name) is { } text && Guid.TryParse(text, out var id) ? id : null;

    private static string Money(decimal amount, string currency) => $"{amount.ToString("N2", Serbian)} {currency}";
}
