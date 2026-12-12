using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Views;

public partial class MailPage : ContentPage
{
    private readonly MailViewModel viewModel;

    public MailPage(MailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = this.viewModel = viewModel;
    }

    // Every return (after reading, moving or sending) shows the current list.
    protected override void OnAppearing()
    {
        base.OnAppearing();
        SafeUi.Run(() => viewModel.LoadAsync());
    }

    private void OnBackClicked(object? sender, EventArgs e) => SafeUi.Run(() => Shell.Current.GoToAsync(".."));

    private void OnComposeClicked(object? sender, EventArgs e)
        => SafeUi.Run(() => Shell.Current.GoToAsync($"{AppNavigation.MailCompose}?mode=new"));

    private void OnFolderClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is MailFolderChip chip)
        {
            viewModel.SelectFolder(chip.Kind);
        }
    }

    // Several accounts: "Svi nalozi" or one of them.
    private void OnAccountTapped(object? sender, TappedEventArgs e)
        => SafeUi.Run(async () =>
        {
            if (!viewModel.ShowAccountPicker) return;
            var names = viewModel.AccountNames.ToArray();
            var choice = await DisplayActionSheetAsync("Nalog", "Otkaži", null, names);
            var index = Array.IndexOf(names, choice);
            if (index >= 0) viewModel.AccountIndex = index;
        });

    private void OnMailClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is MailRow row)
        {
            SafeUi.Run(() => Shell.Current.GoToAsync($"{AppNavigation.MailRead}?id={row.Id:D}"));
        }
    }
}
