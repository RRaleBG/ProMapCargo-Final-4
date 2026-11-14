using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;
using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile.ViewModels;

/// <summary>A row on the administration screen; <see cref="Data"/> keeps the server record.</summary>
public sealed record ManageItem(Guid Id, string Title, string Detail, string Badge, bool Warn, JsonElement Data)
{
    public bool HasBadge => !string.IsNullOrEmpty(Badge);
}

/// <summary>
/// "Upravljanje" for the Administrator and dispatch: Flota (driver and trailer per truck),
/// Vozači, Finansije (approve / reject costs) and, for the Administrator only, Korisnici i
/// prava. Every action is checked again by the server (403 without the permission).
/// </summary>
public sealed class ManageViewModel : ViewModelBase, IQueryAttributable
{
    public const string Fleet = "fleet";
    public const string Drivers = "drivers";
    public const string Finance = "finance";
    public const string Users = "users";

    private static readonly string[] VehicleTypes = ["Kamion", "Tegljač", "Prikolica", "Kombi", "Autobus", "Putničko", "Specijalno"];
    private static readonly string[] VehicleStatuses = ["Aktivno", "Neaktivno", "Servis", "Van upotrebe"];
    private static readonly string[] DriverStatuses = ["Aktivan", "Neaktivan", "Odmor", "Suspendovan"];
    private static readonly string[] CostCategories = ["Gorivo", "Putarina", "Granica", "Parking", "Čekanje", "Trajekt", "Vozač", "Održavanje", "Ostalo", "AdBlue", "Hrana", "Smeštaj", "Dnevnica", "Isplata"];
    private static readonly string[] RoleLabels = ["Administrator", "Dispatcher", "Driver", "Moderator"];
    private static readonly CultureInfo Serbian = CultureInfo.GetCultureInfo("sr-Latn-RS");

    private readonly ApiClient apiClient;
    private readonly MobileSessionService session;
    private readonly IMobileNotifier notifier;
    private List<JsonElement> vehicles = [];
    private List<JsonElement> drivers = [];
    private List<string> roles = [];
    private string mode = Fleet;
    private string status = string.Empty;
    private bool isPullRefreshing;

    public ManageViewModel(ApiClient apiClient, MobileSessionService session, IMobileNotifier notifier)
    {
        this.apiClient = apiClient;
        this.session = session;
        this.notifier = notifier;
        RefreshCommand = new Command(async () =>
        {
            await LoadAsync();
            IsPullRefreshing = false;
        });
        OpenItemCommand = new Command<ManageItem>(item => SafeUi.Run(() => OpenAsync(item)));
    }

    public ObservableCollection<ManageItem> Items { get; } = new();

    public ICommand RefreshCommand { get; }

    public ICommand OpenItemCommand { get; }

    public string Title => mode switch
    {
        Drivers => "Vozači",
        Finance => "Finansije",
        Users => "Korisnici i prava",
        _ => "Flota",
    };

    public string Hint => mode switch
    {
        Drivers => "Dodirnite vozača za poziv.",
        Finance => "Troškovi na čekanju: dodirnite za odobravanje ili odbijanje.",
        Users => "Dodirnite nalog: aktiviranje, zaključavanje, role.",
        _ => "Dodirnite vozilo: zamena vozača ili prikolice.",
    };

    public string Status
    {
        get => status;
        private set => SetProperty(ref status, value);
    }

    public bool IsPullRefreshing
    {
        get => isPullRefreshing;
        set => SetProperty(ref isPullRefreshing, value);
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("mode", out var value) && value is string requested)
        {
            mode = requested;
            RaisePropertyChanged(nameof(Title));
            RaisePropertyChanged(nameof(Hint));
        }
    }

    /// <summary>Whether the signed-in account may open this part (the server checks again).</summary>
    private bool Allowed => mode switch
    {
        Users => session.CanManageUsers,
        Finance => session.CanManageFinance,
        _ => session.CanManageFleet,
    };

    public async Task LoadAsync()
    {
        if (!Allowed)
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Items.Clear();
                Status = "Ovaj nalog nema pravo na ovaj deo.";
            });
            return;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var items = mode switch
            {
                Drivers => await LoadDriversAsync(timeout.Token).ConfigureAwait(false),
                Finance => await LoadCostsAsync(timeout.Token).ConfigureAwait(false),
                Users => await LoadUsersAsync(timeout.Token).ConfigureAwait(false),
                _ => await LoadFleetAsync(timeout.Token).ConfigureAwait(false),
            };

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Items.Clear();
                foreach (var item in items)
                {
                    Items.Add(item);
                }

                Status = items.Count == 0 ? "Nema stavki." : $"{items.Count} · osveženo {DateTime.Now:HH:mm}";
            });
        }
        catch (Exception ex)
        {
            await MainThread.InvokeOnMainThreadAsync(() => Status = $"Nije učitano: {ApiClient.DescribeError(ex)}");
        }
    }

    // ---- Loading ----

    private async Task<List<ManageItem>> LoadFleetAsync(CancellationToken ct)
    {
        await LoadVehiclesAndDriversAsync(ct).ConfigureAwait(false);
        return vehicles
            .Where(v => Int(v, "type") != 2)
            .Select(v =>
            {
                var driver = Name(drivers, IdOf(v, "currentDriverId"), "fullName") ?? "bez vozača";
                var trailer = Name(vehicles, IdOf(v, "trailerId"), "registration") ?? "bez prikolice";
                var statusIndex = Int(v, "status");
                return new ManageItem(
                    IdOf(v, "id") ?? Guid.Empty,
                    $"{Text(v, "registration")} {Text(v, "name")}".Trim(),
                    $"Vozač: {driver} · Prikolica: {trailer}",
                    statusIndex is >= 0 and < 4 ? VehicleStatuses[statusIndex] : string.Empty,
                    statusIndex is > 0,
                    v);
            })
            .OrderBy(x => x.Title)
            .ToList();
    }

    private async Task<List<ManageItem>> LoadDriversAsync(CancellationToken ct)
    {
        await LoadVehiclesAndDriversAsync(ct).ConfigureAwait(false);
        return drivers
            .Select(d =>
            {
                var vehicle = Name(vehicles, IdOf(d, "currentVehicleId"), "registration") ?? "bez vozila";
                var statusIndex = Int(d, "status");
                return new ManageItem(
                    IdOf(d, "id") ?? Guid.Empty,
                    Text(d, "fullName") ?? "Vozač",
                    $"{Text(d, "phone") ?? "bez telefona"} · {vehicle}",
                    statusIndex is >= 0 and < 4 ? DriverStatuses[statusIndex] : string.Empty,
                    statusIndex is > 0,
                    d);
            })
            .OrderBy(x => x.Title)
            .ToList();
    }

    private async Task<List<ManageItem>> LoadCostsAsync(CancellationToken ct)
    {
        await LoadVehiclesAndDriversAsync(ct).ConfigureAwait(false);
        var costs = await apiClient.GetJsonListAsync("api/operations/costs", ct).ConfigureAwait(false);
        return costs
            .Where(c => Int(c, "status") == 0)
            .Select(c =>
            {
                var category = Int(c, "category") is var index and >= 0 && index < CostCategories.Length ? CostCategories[index] : "Trošak";
                var amount = c.TryGetProperty("amount", out var a) && a.ValueKind == JsonValueKind.Number ? a.GetDecimal() : 0;
                var driver = Name(drivers, IdOf(c, "driverId"), "fullName") ?? "bez vozača";
                var at = DateOf(c, "incurredAt") ?? DateOf(c, "createdAt");
                return new ManageItem(
                    IdOf(c, "id") ?? Guid.Empty,
                    $"{category} · {amount.ToString("N2", Serbian)} {Text(c, "currency") ?? "EUR"}",
                    $"{driver}{(at is { } when ? $" · {when.ToLocalTime():dd.MM. HH:mm}" : string.Empty)}{(Text(c, "notes") is { } notes ? $" · {notes}" : string.Empty)}",
                    "Na čekanju",
                    true,
                    c);
            })
            .ToList();
    }

    private async Task<List<ManageItem>> LoadUsersAsync(CancellationToken ct)
    {
        if (await apiClient.GetJsonAsync("api/admin/users", ct).ConfigureAwait(false) is not { } data)
        {
            return [];
        }

        roles = data.TryGetProperty("roles", out var r) && r.ValueKind == JsonValueKind.Array
            ? r.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0).ToList()
            : [.. RoleLabels];

        return data.TryGetProperty("users", out var users) && users.ValueKind == JsonValueKind.Array
            ? users.EnumerateArray().Select(u =>
            {
                var userRoles = UserRoles(u);
                var active = u.TryGetProperty("isActive", out var a) && a.ValueKind == JsonValueKind.True;
                var locked = u.TryGetProperty("isLocked", out var l) && l.ValueKind == JsonValueKind.True;
                return new ManageItem(
                    IdOf(u, "id") ?? Guid.Empty,
                    Text(u, "displayName") ?? Text(u, "email") ?? "Nalog",
                    $"{Text(u, "email")} · {(userRoles.Count == 0 ? "bez role" : string.Join(", ", userRoles.Select(RoleLabel)))}",
                    locked ? "Zaključan" : active ? "Aktivan" : "Neaktivan",
                    locked || !active,
                    u);
            }).ToList()
            : [];
    }

    private async Task LoadVehiclesAndDriversAsync(CancellationToken ct)
    {
        var vehiclesTask = apiClient.GetJsonListAsync("api/business/vehicles", ct);
        var driversTask = apiClient.GetJsonListAsync("api/business/drivers", ct);
        await Task.WhenAll(vehiclesTask, driversTask).ConfigureAwait(false);
        vehicles = [.. vehiclesTask.Result];
        drivers = [.. driversTask.Result];
    }

    // ---- Actions ----

    private async Task OpenAsync(ManageItem? item)
    {
        if (item is null || Shell.Current is not { } shell)
        {
            return;
        }

        switch (mode)
        {
            case Fleet:
                await ChangeAssignmentAsync(shell, item).ConfigureAwait(false);
                break;
            case Drivers:
                if (Text(item.Data, "phone") is { } phone && PhoneDialer.Default.IsSupported)
                {
                    await MainThread.InvokeOnMainThreadAsync(() => PhoneDialer.Default.Open(phone)).ConfigureAwait(false);
                }

                break;
            case Finance:
                await DecideCostAsync(shell, item).ConfigureAwait(false);
                break;
            case Users:
                await ChangeUserAsync(shell, item).ConfigureAwait(false);
                break;
        }
    }

    private async Task ChangeAssignmentAsync(Shell shell, ManageItem vehicle)
    {
        const string driverAction = "Promeni vozača";
        const string trailerAction = "Promeni prikolicu";
        var choice = await Ask(shell, vehicle.Title, driverAction, trailerAction).ConfigureAwait(false);
        var driverId = IdOf(vehicle.Data, "currentDriverId");
        var trailerId = IdOf(vehicle.Data, "trailerId");

        if (choice == driverAction)
        {
            var options = drivers.Select(d => (Id: IdOf(d, "id"), Label: Text(d, "fullName") ?? "Vozač")).Where(x => x.Id is not null).ToList();
            var picked = await Ask(shell, "Vozač za " + vehicle.Title, ["Bez vozača", .. options.Select(x => x.Label)]).ConfigureAwait(false);
            if (picked is null) return;
            driverId = picked == "Bez vozača" ? null : options.First(x => x.Label == picked).Id;
        }
        else if (choice == trailerAction)
        {
            var options = vehicles.Where(v => Int(v, "type") == 2).Select(v => (Id: IdOf(v, "id"), Label: Text(v, "registration") ?? "Prikolica")).Where(x => x.Id is not null).ToList();
            var picked = await Ask(shell, "Prikolica za " + vehicle.Title, ["Bez prikolice", .. options.Select(x => x.Label)]).ConfigureAwait(false);
            if (picked is null) return;
            trailerId = picked == "Bez prikolice" ? null : options.First(x => x.Label == picked).Id;
        }
        else
        {
            return;
        }

        await RunAsync(ct => apiClient.PutJsonAsync($"api/business/vehicles/{vehicle.Id:D}/assignment", new { driverId, trailerId }, ct), "Dodela je sačuvana.").ConfigureAwait(false);
    }

    private async Task DecideCostAsync(Shell shell, ManageItem cost)
    {
        const string approve = "Odobri";
        const string reject = "Odbij";
        const string receipt = "Pogledaj račun";
        var receiptId = IdOf(cost.Data, "receiptFileId");
        // The receipt can be looked at first; a second tap on the cost then decides.
        var choice = await Ask(shell, cost.Title, receiptId is null ? [approve, reject] : [receipt, approve, reject]).ConfigureAwait(false);
        if (choice == receipt && receiptId is { } fileId)
        {
            await apiClient.OpenStoredFileAsync(fileId, "Račun", notifier).ConfigureAwait(false);
            return;
        }

        if (choice is not (approve or reject)) return;

        await RunAsync(
            ct => apiClient.PostJsonAsync($"api/finance/costs/{cost.Id:D}/status", new { status = choice == approve ? "Approved" : "Rejected" }, ct),
            choice == approve ? "Trošak je odobren." : "Trošak je odbijen.").ConfigureAwait(false);
    }

    private async Task ChangeUserAsync(Shell shell, ManageItem user)
    {
        var active = user.Data.TryGetProperty("isActive", out var a) && a.ValueKind == JsonValueKind.True;
        var locked = user.Data.TryGetProperty("isLocked", out var l) && l.ValueKind == JsonValueKind.True;
        var userRoles = UserRoles(user.Data);
        var toggleActive = active ? "Deaktiviraj nalog" : "Aktiviraj nalog";
        var toggleLock = locked ? "Otključaj nalog" : "Zaključaj nalog";
        var roleActions = roles.Select(role => userRoles.Contains(role, StringComparer.OrdinalIgnoreCase) ? $"Ukloni rolu: {RoleLabel(role)}" : $"Dodeli rolu: {RoleLabel(role)}").ToList();

        var choice = await Ask(shell, user.Title, [toggleActive, toggleLock, .. roleActions]).ConfigureAwait(false);
        if (choice is null) return;

        if (choice == toggleActive)
        {
            await RunAsync(ct => apiClient.PostJsonAsync($"api/admin/users/{user.Id:D}/active", null, ct), "Nalog je promenjen.").ConfigureAwait(false);
        }
        else if (choice == toggleLock)
        {
            await RunAsync(ct => apiClient.PostJsonAsync($"api/admin/users/{user.Id:D}/lock", null, ct), "Nalog je promenjen.").ConfigureAwait(false);
        }
        else if (roleActions.IndexOf(choice) is var index and >= 0)
        {
            var role = roles[index];
            var assign = !userRoles.Contains(role, StringComparer.OrdinalIgnoreCase);
            await RunAsync(ct => apiClient.PostJsonAsync($"api/admin/users/{user.Id:D}/roles", new { role, assign }, ct), assign ? "Rola je dodeljena." : "Rola je uklonjena.").ConfigureAwait(false);
        }
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, string success)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await action(timeout.Token).ConfigureAwait(false);
            await notifier.ShowSuccessAsync(success).ConfigureAwait(false);
            await LoadAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await notifier.ShowErrorAsync(ApiClient.DescribeError(ex)).ConfigureAwait(false);
        }
    }

    private static Task<string?> Ask(Shell shell, string title, params string[] options)
        => MainThread.InvokeOnMainThreadAsync(async () =>
        {
            var choice = await shell.DisplayActionSheetAsync(title, "Otkaži", null, options);
            return choice is null or "Otkaži" ? null : choice;
        });

    // ---- JSON helpers ----

    private static List<string> UserRoles(JsonElement user)
        => user.TryGetProperty("roles", out var r) && r.ValueKind == JsonValueKind.Array
            ? r.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(x => x.Length > 0).ToList()
            : [];

    private static string RoleLabel(string role) => role switch
    {
        "Dispatcher" => "Dispečer",
        "Driver" => "Vozač",
        _ => role,
    };

    private static string? Name(IEnumerable<JsonElement> items, Guid? id, string property)
        => id is null ? null : items.Where(x => IdOf(x, "id") == id).Select(x => Text(x, property)).FirstOrDefault();

    private static string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static int Int(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : -1;

    private static Guid? IdOf(JsonElement element, string name)
        => Text(element, name) is { } text && Guid.TryParse(text, out var id) ? id : null;

    private static DateTimeOffset? DateOf(JsonElement element, string name)
        => Text(element, name) is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var at) ? at : null;
}
