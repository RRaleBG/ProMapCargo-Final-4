using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Views;

public partial class MessagesPage : ContentPage
{
    private readonly MessagesViewModel viewModel;
    private readonly ChatClient chat;

    public MessagesPage(MessagesViewModel viewModel, ChatClient chat)
    {
        InitializeComponent();
        BindingContext = this.viewModel = viewModel;
        this.chat = chat;
        // A photo of the conversation opens over the screen; back closes it.
        viewModel.ImagePreviewRequested += (_, photo) => SafeUi.Run(() => Navigation.PushModalAsync(new ImagePreviewPage(photo.Path, photo.Title)));
        // Newest at the bottom, like any chat.
        viewModel.Updated += (_, _) => MainThread.BeginInvokeOnMainThread(() =>
        {
            if (viewModel.Messages.Count > 0)
            {
                MessageList.ScrollTo(viewModel.Messages.Count - 1, position: ScrollToPosition.End, animate: false);
            }
        });
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        // While the screen is open the open conversation needs no notification (ChatClient).
        chat.IsChatVisible = true;
        AppLifecycle.Resumed += OnAppResumed;
        SafeUi.Run(() => viewModel.LoadAsync());
    }

    protected override void OnDisappearing()
    {
        chat.IsChatVisible = false;
        AppLifecycle.Resumed -= OnAppResumed;
        base.OnDisappearing();
    }

    // "Nazad" from a conversation or the history goes back to the list of people.
    protected override bool OnBackButtonPressed()
    {
        if (viewModel.CanGoBack)
        {
            viewModel.BackCommand.Execute(null);
            return true;
        }

        return false;
    }

    private static readonly FilePickerFileType Pdf = new(new Dictionary<DevicePlatform, IEnumerable<string>>
    {
        [DevicePlatform.Android] = ["application/pdf"],
    });

    // The paper clip: a photo or video from the gallery or the camera, a PDF, or where I am now.
    private void OnAttachClicked(object? sender, EventArgs e) => SafeUi.Run(async () =>
    {
        const string galleryPhoto = "Fotografija iz galerije";
        const string cameraPhoto = "Snimi fotografiju";
        const string galleryVideo = "Video iz galerije";
        const string cameraVideo = "Snimi video";
        const string pdf = "PDF dokument";
        const string location = "Moja lokacija (Google Maps)";

        var choice = await DisplayActionSheetAsync("Pošalji", "Otkaži", null, galleryPhoto, cameraPhoto, galleryVideo, cameraVideo, pdf, location);
        switch (choice)
        {
            case galleryPhoto:
                await viewModel.SendFileAsync(await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Fotografija", FileTypes = FilePickerFileType.Images }));
                break;
            case galleryVideo:
                await viewModel.SendFileAsync(await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Video", FileTypes = FilePickerFileType.Videos }));
                break;
            case pdf:
                await viewModel.SendFileAsync(await FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "PDF dokument", FileTypes = Pdf }));
                break;
            case cameraPhoto or cameraVideo:
                if (!MediaPicker.Default.IsCaptureSupported)
                {
                    await DisplayAlertAsync("Kamera", "Ovaj uređaj nema kameru. Izaberite fajl iz galerije.", "U redu");
                    return;
                }

                if (await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
                {
                    await DisplayAlertAsync("Kamera", "Dozvolite pristup kameri u podešavanjima telefona.", "U redu");
                    return;
                }

                await viewModel.SendFileAsync(choice == cameraPhoto
                    ? await MediaPicker.Default.CapturePhotoAsync(new MediaPickerOptions { Title = "Fotografija" })
                    : await MediaPicker.Default.CaptureVideoAsync(new MediaPickerOptions { Title = "Video" }));
                break;
            case location:
                if (await Permissions.RequestAsync<Permissions.LocationWhenInUse>() != PermissionStatus.Granted)
                {
                    await DisplayAlertAsync("Lokacija", "Dozvolite pristup lokaciji u podešavanjima telefona.", "U redu");
                    return;
                }

                await viewModel.SendLocationAsync();
                break;
        }
    });

    // Back in the app on this screen: what came meanwhile shows and counts as read.
    private void OnAppResumed(object? sender, EventArgs e)
        => SafeUi.Run(() => viewModel.LoadAsync());
}
