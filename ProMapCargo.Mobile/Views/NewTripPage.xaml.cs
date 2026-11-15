using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;

namespace ProMapCargo.Mobile.Views;

public partial class NewTripPage : ContentPage
{
    private readonly NewTripViewModel viewModel;

    public NewTripPage(NewTripViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = this.viewModel = viewModel;
        viewModel.Saved += (_, _) => SafeUi.Run(() => Shell.Current.GoToAsync(".."));
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        SafeUi.Run(() => viewModel.PrepareAsync());
    }

    private void OnBackClicked(object? sender, EventArgs e) => SafeUi.Run(() => Shell.Current.GoToAsync(".."));

    // A result row: its field (loading or unloading) is the binding context of the block it sits in.
    private void OnPlaceClicked(object? sender, EventArgs e)
    {
        if (sender is not Element { BindingContext: GeocodeResult place } element)
        {
            return;
        }

        for (var parent = element.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent.BindingContext is TripPlaceField field)
            {
                field.PickCommand.Execute(place);
                return;
            }
        }
    }
}
