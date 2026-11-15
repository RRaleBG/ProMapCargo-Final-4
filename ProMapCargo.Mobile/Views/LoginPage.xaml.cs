using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Views;

public partial class LoginPage : ContentPage
{
    private readonly LoginViewModel viewModel;

    public LoginPage(LoginViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
        this.viewModel = viewModel;
        EmailEntry.Completed += (_, _) => PasswordEntry.Focus();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        viewModel.Refresh();
        viewModel.LoginSucceeded += HandleLoginSucceeded;
    }

    protected override void OnDisappearing()
    {
        viewModel.LoginSucceeded -= HandleLoginSucceeded;
        base.OnDisappearing();
    }

    // Five taps on the logo within a few seconds: the server address (Podešavanja). Not shown
    // on the screen, but a phone set to a wrong address could otherwise never sign in.
    private int logoTaps;
    private DateTime firstLogoTapUtc;

    private void OnLogoTapped(object? sender, TappedEventArgs e)
    {
        var now = DateTime.UtcNow;
        if (now - firstLogoTapUtc > TimeSpan.FromSeconds(4))
        {
            firstLogoTapUtc = now;
            logoTaps = 0;
        }

        if (++logoTaps >= 5)
        {
            logoTaps = 0;
            viewModel.OpenSettingsCommand.Execute(null);
        }
    }

    private void HandleLoginSucceeded(object? sender, EventArgs e)
        => SafeUi.Run(() => AppNavigation.GoToAsync(AppNavigation.Dashboard));
}
