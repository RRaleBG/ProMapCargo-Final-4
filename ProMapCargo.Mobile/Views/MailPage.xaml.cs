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

    private void OnMailClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is MailRow row)
        {
            SafeUi.Run(() => Shell.Current.GoToAsync($"{AppNavigation.MailRead}?id={row.Id:D}"));
        }
    }
}
