using System.Collections.ObjectModel;
using System.Text.Json;
using Microsoft.Maui.Graphics.Platform;
using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile.ViewModels;

/// <summary>One item of the pre-trip check: OK by default, a note when it is not.</summary>
public sealed class VehicleCheckItem(string key, string label) : ViewModelBase
{
    private bool ok = true;
    private string note = string.Empty;

    public string Key { get; } = key;

    public string Label { get; } = label;

    public bool Ok
    {
        get => ok;
        set
        {
            if (SetProperty(ref ok, value))
            {
                RaisePropertyChanged(nameof(HasProblem));
            }
        }
    }

    public bool HasProblem => !Ok;

    public string Note
    {
        get => note;
        set => SetProperty(ref note, value);
    }
}

/// <summary>
/// Provera vozila pre polaska (M2): the items a driver looks at before leaving, damage photos,
/// the odometer and a note. A problem goes to dispatch as a fault of the vehicle. Sent at once
/// or kept on the phone without signal (VehicleCheckQueue).
/// </summary>
public sealed class VehicleCheckViewModel(VehicleCheckQueue queue, IMobileNotifier notifier) : ViewModelBase
{
    public const int MaxPhotos = 8;
    private const float MaxSide = 1600f;
    private string notes = string.Empty;
    private string odometer = string.Empty;
    private bool isSending;

    public ObservableCollection<VehicleCheckItem> Items { get; } =
    [
        new("tyres", "Gume i točkovi (pritisak, oštećenja, matice)"),
        new("lights", "Svetla, migavci, stop svetla"),
        new("brakes", "Kočnice i vazduh (bez curenja)"),
        new("fluids", "Ulje, rashladna tečnost, AdBlue, bez curenja"),
        new("mirrors", "Retrovizori, stakla, brisači"),
        new("coupling", "Sedlo / kuka i spoj sa prikolicom"),
        new("load", "Teret obezbeđen, vrata i cerada zatvoreni"),
        new("documents", "Dokumenta vozila i tereta (CMR, dozvole)"),
        new("tachograph", "Tahograf i kartica vozača"),
        new("safety", "Trougao, prsluk, aparat za gašenje, prva pomoć"),
        new("body", "Karoserija bez novih oštećenja"),
    ];

    public ObservableCollection<ProofPhoto> Photos { get; } = new();

    public string Notes
    {
        get => notes;
        set => SetProperty(ref notes, value);
    }

    public string Odometer
    {
        get => odometer;
        set => SetProperty(ref odometer, value);
    }

    public bool IsSending
    {
        get => isSending;
        private set
        {
            if (SetProperty(ref isSending, value))
            {
                RaisePropertyChanged(nameof(CanSend));
            }
        }
    }

    public bool CanSend => !IsSending;

    public bool CanAddPhoto => Photos.Count < MaxPhotos;

    public string PhotosText => Photos.Count == 0 ? "Slikajte oštećenje ako ga ima" : $"Slika: {Photos.Count} od najviše {MaxPhotos}";

    public event EventHandler? Done;

    public async Task AddPhotoAsync(FileResult? file)
    {
        if (file is null || !CanAddPhoto)
        {
            return;
        }

        try
        {
            byte[] jpeg;
            await using (var stream = await file.OpenReadAsync().ConfigureAwait(false))
            {
                var image = PlatformImage.FromStream(stream);
                var reduced = image.Width > MaxSide || image.Height > MaxSide ? image.Downsize(MaxSide, disposeOriginal: true) : image;
                jpeg = reduced.AsBytes(ImageFormat.Jpeg, 0.8f);
                reduced.Dispose();
            }

            var preview = Path.Combine(FileSystem.CacheDirectory, $"check-{Guid.NewGuid():N}.jpg");
            await File.WriteAllBytesAsync(preview, jpeg).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Photos.Add(new ProofPhoto(jpeg, preview));
                RaisePhotos();
            });
        }
        catch (Exception ex)
        {
            await notifier.ShowErrorAsync($"Slika nije dodata: {ex.Message}").ConfigureAwait(false);
        }
    }

    public void RemovePhoto(ProofPhoto? photo)
    {
        if (photo is not null && Photos.Remove(photo))
        {
            RaisePhotos();
        }
    }

    public async Task SendAsync()
    {
        if (IsSending)
        {
            return;
        }

        var problems = Items.Where(x => !x.Ok).ToList();
        if (problems.Any(x => string.IsNullOrWhiteSpace(x.Note)) && Photos.Count == 0 && string.IsNullOrWhiteSpace(Notes))
        {
            await notifier.ShowWarningAsync("Za stavku koja nije u redu upišite kratko šta je problem ili dodajte sliku.").ConfigureAwait(false);
            return;
        }

        int? km = null;
        if (!string.IsNullOrWhiteSpace(Odometer))
        {
            if (!int.TryParse(Odometer.Replace(".", "").Replace(" ", "").Trim(), out var value) || value <= 0)
            {
                await notifier.ShowWarningAsync("Kilometraža mora biti ceo broj.").ConfigureAwait(false);
                return;
            }

            km = value;
        }

        await MainThread.InvokeOnMainThreadAsync(() => IsSending = true);
        try
        {
            var itemsJson = JsonSerializer.Serialize(Items.Select(x => new { key = x.Key, label = x.Label, ok = x.Ok, note = string.IsNullOrWhiteSpace(x.Note) ? null : x.Note.Trim() }));
            var draft = new VehicleCheckDraft(itemsJson, string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim(), km, Photos.Select(x => x.Jpeg).ToList(), DateTimeOffset.UtcNow);
            using var timeout = new CancellationTokenSource(ApiClient.UploadTimeout);
            var sent = await queue.SubmitAsync(draft, timeout.Token).ConfigureAwait(false);
            var message = problems.Count > 0
                ? $"Provera je poslata; dispečer vidi {problems.Count} {(problems.Count == 1 ? "problem" : "problema")}."
                : "Provera vozila je poslata. Srećan put!";
            if (sent)
            {
                await notifier.ShowSuccessAsync(message).ConfigureAwait(false);
            }
            else
            {
                await notifier.ShowInfoAsync("Nema signala: provera je sačuvana i šalje se kad se veza vrati.").ConfigureAwait(false);
            }

            await MainThread.InvokeOnMainThreadAsync(() => Done?.Invoke(this, EventArgs.Empty));
        }
        catch (Exception ex)
        {
            await notifier.ShowErrorAsync($"Provera nije poslata: {ApiClient.DescribeError(ex)}").ConfigureAwait(false);
        }
        finally
        {
            await MainThread.InvokeOnMainThreadAsync(() => IsSending = false);
        }
    }

    private void RaisePhotos()
    {
        RaisePropertyChanged(nameof(CanAddPhoto));
        RaisePropertyChanged(nameof(PhotosText));
    }
}
