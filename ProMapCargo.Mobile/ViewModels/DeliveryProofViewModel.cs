using System.Collections.ObjectModel;
using Microsoft.Maui.Graphics.Platform;
using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile.ViewModels;

/// <summary>A photo of the proof: the reduced JPEG that is sent, and its preview file.</summary>
public sealed record ProofPhoto(byte[] Jpeg, string PreviewPath);

/// <summary>
/// Dokaz isporuke of one stop: photos of the CMR / delivery note (camera or gallery, reduced to
/// 1600 px so a few photos do not eat the mobile data), the recipient's signature and name, a
/// note. Sent at once, or kept on the phone without signal (DeliveryProofQueue).
/// </summary>
public sealed class DeliveryProofViewModel(DeliveryProofQueue queue, IMobileNotifier notifier) : ViewModelBase
{
    public const int MaxPhotos = 8;
    private const float MaxSide = 1600f;

    private string recipientName = string.Empty;
    private string notes = string.Empty;
    private bool isSending;

    public Guid StopId { get; private set; }

    public string StopTitle { get; private set; } = string.Empty;

    public ObservableCollection<ProofPhoto> Photos { get; } = new();

    public string RecipientName
    {
        get => recipientName;
        set => SetProperty(ref recipientName, value);
    }

    public string Notes
    {
        get => notes;
        set => SetProperty(ref notes, value);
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

    public string PhotosText => Photos.Count == 0 ? "Još nema slika" : $"Slika: {Photos.Count} od najviše {MaxPhotos}";

    /// <summary>Raised when the proof was sent or kept: the page closes.</summary>
    public event EventHandler? Done;

    public void Prepare(Guid stopId, string stopTitle)
    {
        if (StopId == stopId)
        {
            return;
        }

        StopId = stopId;
        StopTitle = stopTitle;
        Photos.Clear();
        RecipientName = string.Empty;
        Notes = string.Empty;
        RaisePropertyChanged(nameof(StopTitle));
        RaisePhotos();
    }

    /// <summary>A photo from the camera or the gallery, reduced and kept for sending.</summary>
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

            var preview = Path.Combine(FileSystem.CacheDirectory, $"proof-{Guid.NewGuid():N}.jpg");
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

    public async Task SendAsync(byte[]? signaturePng)
    {
        if (IsSending)
        {
            return;
        }

        if (Photos.Count == 0 && signaturePng is null && string.IsNullOrWhiteSpace(RecipientName))
        {
            await notifier.ShowWarningAsync("Dodajte sliku dokumenta, potpis ili ime primaoca.").ConfigureAwait(false);
            return;
        }

        await MainThread.InvokeOnMainThreadAsync(() => IsSending = true);
        try
        {
            var draft = new DeliveryProofDraft(StopId, StopTitle, Photos.Select(x => x.Jpeg).ToList(), signaturePng,
                string.IsNullOrWhiteSpace(RecipientName) ? null : RecipientName.Trim(),
                string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim(),
                DateTimeOffset.UtcNow);
            using var timeout = new CancellationTokenSource(ApiClient.UploadTimeout);
            var sent = await queue.SubmitAsync(draft, timeout.Token).ConfigureAwait(false);
            if (sent)
            {
                await notifier.ShowSuccessAsync("Dokaz isporuke je poslat dispečeru.").ConfigureAwait(false);
            }
            else
            {
                await notifier.ShowInfoAsync("Nema signala: dokaz isporuke je sačuvan na telefonu i šalje se kad se veza vrati.").ConfigureAwait(false);
            }

            StopId = Guid.Empty; // the next open starts a new proof
            await MainThread.InvokeOnMainThreadAsync(() => Done?.Invoke(this, EventArgs.Empty));
        }
        catch (Exception ex)
        {
            await notifier.ShowErrorAsync($"Dokaz isporuke nije poslat: {ApiClient.DescribeError(ex)}").ConfigureAwait(false);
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
