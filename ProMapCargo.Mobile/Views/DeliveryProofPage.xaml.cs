using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Views;

public partial class DeliveryProofPage : ContentPage, IQueryAttributable
{
    private readonly DeliveryProofViewModel viewModel;

    public DeliveryProofPage(DeliveryProofViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = this.viewModel = viewModel;
        viewModel.Done += (_, _) => SafeUi.Run(() => Shell.Current.GoToAsync(".."));
    }

    // delivery-proof?stopId=…&title=…
    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("stopId", out var id) && Guid.TryParse(Convert.ToString(id), out var stopId))
        {
            var title = query.TryGetValue("title", out var value) ? Uri.UnescapeDataString(Convert.ToString(value) ?? string.Empty) : string.Empty;
            viewModel.Prepare(stopId, title);
            Signature.Clear();
        }
    }

    private void OnBackClicked(object? sender, EventArgs e) => SafeUi.Run(() => Shell.Current.GoToAsync(".."));

    private void OnCameraClicked(object? sender, EventArgs e) => SafeUi.Run(async () =>
    {
        if (!MediaPicker.Default.IsCaptureSupported)
        {
            await DisplayAlertAsync("Kamera", "Ovaj uređaj nema kameru. Izaberite sliku iz galerije.", "U redu");
            return;
        }

        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
        {
            await DisplayAlertAsync("Kamera", "Za sliku dokumenta dozvolite pristup kameri u podešavanjima telefona.", "U redu");
            return;
        }

        await viewModel.AddPhotoAsync(await MediaPicker.Default.CapturePhotoAsync(new MediaPickerOptions { Title = "Dokument" }));
    });

    private void OnGalleryClicked(object? sender, EventArgs e) => SafeUi.Run(async () =>
        await viewModel.AddPhotoAsync(await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Slika dokumenta", FileTypes = FilePickerFileType.Images })));

    private void OnRemovePhotoClicked(object? sender, EventArgs e)
        => viewModel.RemovePhoto((sender as BindableObject)?.BindingContext as ProofPhoto);

    private void OnClearSignatureClicked(object? sender, EventArgs e) => Signature.Clear();

    private void OnSendClicked(object? sender, EventArgs e) => SafeUi.Run(() => viewModel.SendAsync(Signature.ExportPng()));
}
