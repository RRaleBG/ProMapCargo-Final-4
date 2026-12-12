using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Views;

/// <summary>Opened with ?mode=new|reply|replyall|forward and, except for new, &amp;id= of the mail.</summary>
public partial class MailComposePage : ContentPage, IQueryAttributable
{
    private readonly MailComposeViewModel viewModel;
    private bool loaded;

    public MailComposePage(MailComposeViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = this.viewModel = viewModel;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (loaded) return;
        loaded = true;
        var mode = query.TryGetValue("mode", out var m) ? m?.ToString() ?? "new" : "new";
        Guid? id = query.TryGetValue("id", out var value) && Guid.TryParse(value?.ToString(), out var parsed) ? parsed : null;
        SafeUi.Run(() => viewModel.LoadAsync(mode, id));
    }

    private void OnBackClicked(object? sender, EventArgs e)
        => SafeUi.Run(async () =>
        {
            if (!string.IsNullOrWhiteSpace(viewModel.Text) && !await DisplayAlertAsync("Mail", "Odbaciti ovaj mail?", "Odbaci", "Nastavi pisanje"))
            {
                return;
            }

            await Shell.Current.GoToAsync("..");
        });

    private void OnSendClicked(object? sender, EventArgs e)
        => SafeUi.Run(async () =>
        {
            if (await viewModel.SendAsync())
            {
                await DisplayAlertAsync("Mail", viewModel.StatusText, "U redu");
                await Shell.Current.GoToAsync("..");
            }
        });

    private void OnAttachClicked(object? sender, EventArgs e)
        => SafeUi.Run(async () =>
        {
            var files = await FilePicker.Default.PickMultipleAsync(new PickOptions { PickerTitle = "Prilozi" });
            if (files is not null) viewModel.AddFiles(files.Where(x => x is not null)!);
        });

    private void OnPhotoClicked(object? sender, EventArgs e)
        => SafeUi.Run(async () =>
        {
            if (!MediaPicker.Default.IsCaptureSupported)
            {
                await DisplayAlertAsync("Mail", "Kamera nije dostupna.", "U redu");
                return;
            }

            if (await MediaPicker.Default.CapturePhotoAsync() is { } photo)
            {
                viewModel.AddFiles([photo]);
            }
        });

    private void OnRemoveFileClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is MailOutgoingFile file)
        {
            viewModel.RemoveFile(file);
        }
    }
}
