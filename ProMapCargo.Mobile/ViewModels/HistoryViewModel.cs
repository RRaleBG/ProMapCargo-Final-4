using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Windows.Input;
using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile.ViewModels;

/// <summary>
/// A finished trip in "Istorija": the row (trip, date, route in short) and, opened, the
/// countries, loading and unloading place, the earning and the average earning of the driver.
/// </summary>
public sealed class HistoryTripItem : ViewModelBase
{
    private static readonly CultureInfo Sr = CultureInfo.GetCultureInfo("sr-Latn-RS");
    private bool isExpanded;

    public HistoryTripItem(DriverTripHistoryItem trip)
    {
        var currency = string.IsNullOrWhiteSpace(trip.Currency) ? "EUR" : trip.Currency;
        var finished = trip.CompletedAt ?? trip.StartedAt;
        var from = string.IsNullOrWhiteSpace(trip.LoadingPlace) ? "—" : trip.LoadingPlace;
        var to = string.IsNullOrWhiteSpace(trip.UnloadingPlace) ? "—" : trip.UnloadingPlace;

        Title = (string.IsNullOrWhiteSpace(trip.TripNumber) ? "Tura" : $"Tura {trip.TripNumber}") + (trip.InProgress ? " · u toku" : string.Empty);
        var day = (trip.InProgress ? trip.StartedAt : finished)?.ToLocalTime().ToString("dd.MM.yyyy.", Sr);
        DateText = day is null ? string.Empty : trip.InProgress ? $"počela {day}" : day;
        Short = $"{from} → {to}";
        CountriesText = trip.Countries is { Count: > 0 } countries ? string.Join(" → ", countries) : "Nije uneto";
        PlacesText = $"{from} – {to}";
        EarningText = trip.Earning is { } earning ? Money(earning, currency) : "Nije uneto";
        EarningShort = trip.Earning is { } shown ? Money(shown, currency) : string.Empty;
        AverageText = trip.AverageEarning is { } average
            ? trip.Earning is { } own && own != average
                ? $"{Money(average, currency)} (ova tura {(own > average ? "+" : "−")}{Money(Math.Abs(own - average), currency)})"
                : Money(average, currency)
            : "Nema podataka";
    }

    public string Title { get; }

    public string DateText { get; }

    /// <summary>"Novi Sad → Geteborg" under the title.</summary>
    public string Short { get; }

    public string EarningShort { get; }

    public string CountriesText { get; }

    public string PlacesText { get; }

    public string EarningText { get; }

    public string AverageText { get; }

    public bool IsExpanded
    {
        get => isExpanded;
        set
        {
            if (SetProperty(ref isExpanded, value))
            {
                RaisePropertyChanged(nameof(Chevron));
            }
        }
    }

    public string Chevron => isExpanded ? "⌃" : "⌄";

    public static string Money(decimal amount, string currency) => $"{amount.ToString("N2", Sr)} {currency}";
}

/// <summary>
/// "Istorija": the finished trips of the driver as a list; a tap opens a trip (country,
/// loading and unloading place, earning, average earning). The last answer is kept on the
/// phone, so the list shows without signal too.
/// </summary>
public sealed class HistoryViewModel : ViewModelBase
{
    private const string CacheKey = "history";
    private readonly ApiClient apiClient;
    private readonly MobileSessionService session;
    private readonly DriverDataCache cache;
    private string summaryText = string.Empty;
    private string statusText = "Učitavanje…";
    private string emptyText = string.Empty;
    private bool isPullRefreshing;
    private bool isBusy;

    public HistoryViewModel(ApiClient apiClient, MobileSessionService session, DriverDataCache cache)
    {
        this.apiClient = apiClient;
        this.session = session;
        this.cache = cache;
        RefreshCommand = new Command(async () =>
        {
            await LoadAsync();
            IsPullRefreshing = false;
        });
        ToggleCommand = new Command<HistoryTripItem>(item =>
        {
            if (item is null)
            {
                return;
            }

            // One trip open at a time.
            var open = !item.IsExpanded;
            foreach (var other in Trips)
            {
                other.IsExpanded = false;
            }

            item.IsExpanded = open;
        });
    }

    public ObservableCollection<HistoryTripItem> Trips { get; } = new();

    public ICommand RefreshCommand { get; }

    public ICommand ToggleCommand { get; }

    /// <summary>"12 tura", then per currency "zarada 7.540,00 EUR · prosek 628,33 EUR po turi".</summary>
    public string SummaryText
    {
        get => summaryText;
        private set => SetProperty(ref summaryText, value);
    }

    public string StatusText
    {
        get => statusText;
        private set => SetProperty(ref statusText, value);
    }

    /// <summary>Shown instead of the list: no trips yet, not a driver, not signed in.</summary>
    public string EmptyText
    {
        get => emptyText;
        private set
        {
            if (SetProperty(ref emptyText, value))
            {
                RaisePropertyChanged(nameof(HasEmptyText));
            }
        }
    }

    public bool HasEmptyText => emptyText.Length > 0;

    public bool IsPullRefreshing
    {
        get => isPullRefreshing;
        set => SetProperty(ref isPullRefreshing, value);
    }

    public async Task LoadAsync()
    {
        if (isBusy)
        {
            return;
        }

        isBusy = true;
        try
        {
            await session.RestoreAsync(CancellationToken.None).ConfigureAwait(false);
            if (session.CurrentSession?.User.Id is not { } userId)
            {
                await ApplyAsync(null, "Prijavite se kao vozač da vidite istoriju tura.", string.Empty);
                return;
            }

            if (Trips.Count == 0 && cache.Load<DriverTripHistory>(CacheKey, userId) is { } saved)
            {
                await ApplyAsync(saved.Value, string.Empty, $"Sačuvano {saved.SavedAt.ToLocalTime():dd.MM. HH:mm}");
            }

            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                if (await apiClient.GetDriverHistoryAsync(timeout.Token).ConfigureAwait(false) is { } fresh)
                {
                    cache.Save(CacheKey, fresh, userId);
                    await ApplyAsync(fresh, string.Empty, $"Osveženo {DateTime.Now:HH:mm}");
                }
            }
            catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
            {
                await ApplyAsync(null, "Istorija je za naloge vozača. Sve ture firme su na kartici Tura.", string.Empty);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    if (Trips.Count == 0 && !HasEmptyText)
                    {
                        EmptyText = "Istorija nije učitana: nema veze sa serverom. Povucite nadole za novi pokušaj.";
                    }

                    StatusText = string.IsNullOrEmpty(StatusText) || StatusText == "Učitavanje…" ? "Bez veze sa serverom" : $"{StatusText} · bez veze";
                });
            }
        }
        finally
        {
            isBusy = false;
        }
    }

    private Task ApplyAsync(DriverTripHistory? history, string empty, string status)
        => MainThread.InvokeOnMainThreadAsync(() =>
        {
            Trips.Clear();
            foreach (var item in history?.Items ?? [])
            {
                Trips.Add(new HistoryTripItem(item));
            }

            EmptyText = empty.Length > 0 ? empty
                : history is not null && Trips.Count == 0 ? "Još nema tura. Tura se pojavi ovde kad je počnete."
                : string.Empty;
            StatusText = status;

            if (history is null || Trips.Count == 0)
            {
                SummaryText = string.Empty;
                return;
            }

            if (history.Trips == 0)
            {
                SummaryText = "Još nema završenih tura. Zarada i prosek se računaju kad se tura završi.";
                return;
            }

            var count = history.Trips;
            var few = count % 10 is >= 2 and <= 4 && count % 100 is < 12 or > 14;
            var word = few ? "ture" : "tura";
            var money = (history.Earnings ?? [])
                .Select(e => $"zarada {HistoryTripItem.Money(e.Total, e.Currency)} · prosek {HistoryTripItem.Money(e.Average, e.Currency)} po turi");
            SummaryText = string.Join(Environment.NewLine, new[] { $"{count} završen{(few ? "e" : count % 10 == 1 && count % 100 != 11 ? "a" : "ih")} {word}" }.Concat(money));
        });
}
