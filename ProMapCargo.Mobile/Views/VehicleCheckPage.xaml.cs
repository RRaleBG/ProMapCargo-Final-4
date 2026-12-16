using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Views;

public partial class VehicleCheckPage : ContentPage
{
    private readonly VehicleCheckViewModel viewModel;

    public VehicleCheckPage(VehicleCheckViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = this.viewModel = viewModel;
        viewModel.Done += (_, _) => SafeUi.Run(() => Shell.Current.GoToAsync(".."));
    }

    private void OnBackClicked(object? sender, EventArgs e) => SafeUi.Run(() => Shell.Current.GoToAsync(".."));

    private void OnCameraClicked(object? sender, EventArgs e) => SafeUi.Run(async () =>
    {
        if (!MediaPicker.Default.IsCaptureSupported)
        {
            await viewModel.AddPhotoAsync(await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Slika", FileTypes = FilePickerFileType.Images }));
            return;
        }

        if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
        {
            await DisplayAlertAsync("Kamera", "Za sliku oštećenja dozvolite pristup kameri u podešavanjima telefona.", "U redu");
            return;
        }

        await viewModel.AddPhotoAsync(await MediaPicker.Default.CapturePhotoAsync(new MediaPickerOptions { Title = "Oštećenje" }));
    });

    private void OnRemovePhotoClicked(object? sender, EventArgs e)
        => viewModel.RemovePhoto((sender as BindableObject)?.BindingContext as ProofPhoto);

    private void OnSendClicked(object? sender, EventArgs e) => SafeUi.Run(viewModel.SendAsync);
}
