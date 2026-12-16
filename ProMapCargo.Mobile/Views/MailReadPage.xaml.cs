using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Views;

/// <summary>Opened with ?id= from the mail list.</summary>
public partial class MailReadPage : ContentPage, IQueryAttributable
{
    private readonly MailReadViewModel viewModel;
    private Guid id;
    private bool busy;

    public MailReadPage(MailReadViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = this.viewModel = viewModel;
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("id", out var value) && Guid.TryParse(value?.ToString(), out var parsed) && parsed != id)
        {
            id = parsed;
            SafeUi.Run(() => viewModel.LoadAsync(id));
        }
    }

    private void OnBackClicked(object? sender, EventArgs e) => SafeUi.Run(() => Shell.Current.GoToAsync(".."));

    private void Compose(string mode)
    {
        if (viewModel.Message is { } message)
        {
            SafeUi.Run(() => Shell.Current.GoToAsync($"{AppNavigation.MailCompose}?mode={mode}&id={message.Id:D}"));
        }
    }

    private void OnReplyClicked(object? sender, EventArgs e) => Compose("reply");
    private void OnReplyAllClicked(object? sender, EventArgs e) => Compose("replyall");
    private void OnForwardClicked(object? sender, EventArgs e) => Compose("forward");

    private void OnShowImagesClicked(object? sender, EventArgs e) => Run(viewModel.ShowImagesAsync, null);
    private void OnFlagClicked(object? sender, EventArgs e) => Run(viewModel.ToggleFlagAsync, null);
    private void OnUnreadClicked(object? sender, EventArgs e) => Run(viewModel.MarkUnreadAsync, back: true);
    private void OnArchiveClicked(object? sender, EventArgs e) => Run(() => viewModel.MoveAsync("archive"), back: true);

    private void OnDeleteClicked(object? sender, EventArgs e)
        => SafeUi.Run(async () =>
        {
            if (await DisplayAlertAsync("Obriši mail", "Mail ide u Otpad.", "Obriši", "Otkaži"))
            {
                await RunAsync(() => viewModel.MoveAsync("trash"), back: true);
            }
        });

    private void OnAttachmentClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is MailAttachmentInfo attachment)
        {
            Run(() => viewModel.OpenAttachmentAsync(attachment), null);
        }
    }

    private void Run(Func<Task> action, bool? back) => SafeUi.Run(() => RunAsync(action, back == true));

    // One action at a time; a server refusal is shown, not thrown.
    private async Task RunAsync(Func<Task> action, bool back)
    {
        if (busy) return;
        busy = true;
        try
        {
            await action();
            if (back) await Shell.Current.GoToAsync("..");
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Mail", ApiClient.DescribeError(ex), "U redu");
        }
        finally
        {
            busy = false;
        }
    }
}
