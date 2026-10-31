using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile.ViewModels;

public sealed record EesListItem(string Title, string Detail, Color LevelColor);

/// <summary>
/// EES / Schengen 90-180: a driver sees his own count (days used, days left, how long he can
/// stay, when he can enter again) and adds stays without the phone; dispatch sees every driver.
/// Days come from the phone's GPS on the server, so the count follows the truck by itself.
/// </summary>
public sealed class EesViewModel : ViewModelBase
{
    private static readonly CultureInfo Serbian = CultureInfo.GetCultureInfo("sr-Latn-RS");
    private readonly ApiClient api;
    private readonly MobileSessionService session;
    private EesDriverReport? report;
    private bool isBusy;
    private bool isPullRefreshing;
    private string errorText = string.Empty;
    private DateTime newEnteredOn = DateTime.Today;
    private DateTime newExitedOn = DateTime.Today;
    private bool newStillInside;
    private string newNote = string.Empty;

    public EesViewModel(ApiClient api, MobileSessionService session)
    {
        this.api = api;
        this.session = session;
        RefreshCommand = new Command(async () =>
        {
            await RefreshAsync();
            IsPullRefreshing = false;
        });
        AddStayCommand = new Command(async () => await AddStayAsync(), () => !IsBusy);
    }

    public ICommand RefreshCommand { get; }

    public ICommand AddStayCommand { get; }

    public ObservableCollection<EesListItem> Periods { get; } = [];

    public ObservableCollection<EesListItem> Drivers { get; } = [];

    /// <summary>Dispatch without its own driver profile: the company overview.</summary>
    public bool IsFleetMode => session.IsDispatch && !session.IsDriver;

    public bool IsDriverMode => !IsFleetMode;

    public bool HasReport => report is not null;

    public bool HasNoPeriods => report is not null && report.Status.Periods.Count == 0;

    public bool IsBusy
    {
        get => isBusy;
        private set
        {
            if (SetProperty(ref isBusy, value))
            {
                (AddStayCommand as Command)?.ChangeCanExecute();
            }
        }
    }

    public bool IsPullRefreshing { get => isPullRefreshing; set => SetProperty(ref isPullRefreshing, value); }

    public string ErrorText { get => errorText; private set { SetProperty(ref errorText, value); RaisePropertyChanged(nameof(HasError)); } }

    public bool HasError => !string.IsNullOrEmpty(ErrorText);

    public string UsedText => report is null ? "—" : $"{report.Status.UsedDays}";

    public string RemainingText => report is null ? "—" : $"Preostalo {report.Status.RemainingDays} dana · skor {report.Status.Score}/100";

    public double UsedProgress => report is null ? 0 : Math.Min(1, report.Status.UsedDays / 90.0);

    public string LevelText => report?.Status.Level switch
    {
        "Overstay" => "Prekoračenje",
        "Critical" => "Kritično",
        "Warning" => "Pažnja",
        null => string.Empty,
        _ => "U redu",
    };

    public Color LevelColor => ColorFor(report?.Status.Level);

    public string WhereText => report is null ? string.Empty
        : report.Status.InSchengenNow ? $"Sada u Šengenu ({report.CurrentCountry})" : $"Van Šengena{(report.CurrentCountry is { } c ? $" ({c})" : "")}";

    public string CanStayText => report?.Status.CanStayUntil is { } until
        ? $"Ako je danas u Šengenu, može ostati do {Format(until)}"
        : "Ne sme da uđe u Šengen danas";

    public string NextEntryText => report?.Status.NextEntryPossibleOn is { } next
        ? $"Sledeći ulazak moguć od {Format(next)}"
        : string.Empty;

    public bool HasNextEntry => report?.Status.NextEntryPossibleOn is not null;

    public string WindowText => report is null ? string.Empty
        : $"Računa se period {Format(report.Status.WindowStart)} – {Format(report.Status.Today)}"
          + (report.Countries.Count > 0 ? $" · {string.Join(", ", report.Countries)}" : string.Empty);

    public string FreesUpText => report is null || report.Status.FreesUp.Count == 0
        ? "U narednih 30 dana se ne oslobađa nijedan dan."
        : $"U narednih 30 dana oslobađa se {report.Status.FreesUp.Count} dana (prvi {Format(report.Status.FreesUp[0].Date)}).";

    public DateTime NewEnteredOn { get => newEnteredOn; set => SetProperty(ref newEnteredOn, value); }

    public DateTime NewExitedOn { get => newExitedOn; set => SetProperty(ref newExitedOn, value); }

    public bool NewStillInside { get => newStillInside; set => SetProperty(ref newStillInside, value); }

    public string NewNote { get => newNote; set => SetProperty(ref newNote, value); }

    public DateTime MaxDate => DateTime.Today;

    public DateTime MinDate => DateTime.Today.AddDays(-180);

    public async Task RefreshAsync()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ErrorText = string.Empty;
        try
        {
            if (IsFleetMode)
            {
                var drivers = await api.GetEesDriversAsync(CancellationToken.None);
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    Drivers.Clear();
                    foreach (var d in drivers)
                    {
                        Drivers.Add(new EesListItem(
                            d.DriverName,
                            $"{d.UsedDays}/90 dana · preostalo {d.RemainingDays}" + (d.InSchengenNow ? " · u Šengenu" : string.Empty)
                                + (d.CanStayUntil is { } until ? $" · do {Format(until)}" : string.Empty),
                            ColorFor(d.Level)));
                    }
                });
            }
            else
            {
                report = await api.GetMyEesAsync(CancellationToken.None);
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    Periods.Clear();
                    foreach (var p in report?.Status.Periods.Reverse() ?? [])
                    {
                        Periods.Add(new EesListItem($"{Format(p.From)} – {Format(p.To)}", $"{p.Days} d", ColorFor("Ok")));
                    }
                });
            }
        }
        catch (Exception ex)
        {
            ErrorText = ApiClient.DescribeError(ex);
        }
        finally
        {
            IsBusy = false;
            foreach (var name in new[]
                     {
                         nameof(HasReport), nameof(HasNoPeriods), nameof(UsedText), nameof(RemainingText), nameof(UsedProgress), nameof(LevelText),
                         nameof(LevelColor), nameof(WhereText), nameof(CanStayText), nameof(NextEntryText), nameof(HasNextEntry),
                         nameof(WindowText), nameof(FreesUpText), nameof(IsFleetMode), nameof(IsDriverMode),
                     })
            {
                RaisePropertyChanged(name);
            }
        }
    }

    private async Task AddStayAsync()
    {
        IsBusy = true;
        ErrorText = string.Empty;
        try
        {
            var exited = NewStillInside ? (DateOnly?)null : DateOnly.FromDateTime(NewExitedOn);
            await api.AddMyEesStayAsync(DateOnly.FromDateTime(NewEnteredOn), exited, NewNote, CancellationToken.None);
            NewNote = string.Empty;
        }
        catch (Exception ex)
        {
            ErrorText = ApiClient.DescribeError(ex);
        }
        finally
        {
            IsBusy = false;
        }

        if (!HasError)
        {
            await RefreshAsync();
        }
    }

    private static string Format(DateOnly date) => date.ToString("d. M. yyyy.", Serbian);

    private static Color ColorFor(string? level)
    {
        var key = level switch
        {
            "Overstay" or "Critical" => "StatusDanger",
            "Warning" => "StatusWarning",
            _ => "StatusSuccess",
        };
        return Application.Current?.Resources.TryGetValue(key, out var value) == true && value is Color color ? color : Colors.Gray;
    }
}
