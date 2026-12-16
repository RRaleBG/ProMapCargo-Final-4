using ProMapCargo.Mobile.Services;

namespace ProMapCargo.Mobile.Views;

/// <summary>
/// A photo of a message over the whole screen (opened over "Poruke"): zoom with two fingers,
/// "Otvori" hands it to the phone's gallery or share sheet, back or the X closes it.
/// </summary>
public sealed class ImagePreviewPage : ContentPage
{
    private readonly string path;
    private readonly string title;
    private readonly Image image;
    private double scale = 1;
    private double startScale = 1;

    public ImagePreviewPage(string path, string title)
    {
        this.path = path;
        this.title = title;
        BackgroundColor = Colors.Black;
        Shell.SetNavBarIsVisible(this, false);

        image = new Image { Source = ImageSource.FromFile(path), Aspect = Aspect.AspectFit };
        var pinch = new PinchGestureRecognizer();
        pinch.PinchUpdated += OnPinch;
        image.GestureRecognizers.Add(pinch);
        // Double tap: back to the whole picture.
        var doubleTap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
        doubleTap.Tapped += (_, _) => Zoom(1);
        image.GestureRecognizers.Add(doubleTap);

        var close = new ImageButton
        {
            Source = "ic_close.svg",
            BackgroundColor = Color.FromArgb("#99000000"),
            CornerRadius = 22,
            HeightRequest = 44,
            WidthRequest = 44,
            Padding = 10,
        };
        SemanticProperties.SetDescription(close, "Zatvori");
        close.Clicked += (_, _) => SafeUi.Run(CloseAsync);

        var open = new Button
        {
            Text = "Otvori",
            BackgroundColor = Color.FromArgb("#99000000"),
            TextColor = Colors.White,
            CornerRadius = 22,
            HeightRequest = 44,
            Padding = new Thickness(18, 0),
        };
        open.Clicked += (_, _) => SafeUi.Run(() => Launcher.Default.OpenAsync(new OpenFileRequest(title, new ReadOnlyFile(path))));

        var name = new Label
        {
            Text = title,
            TextColor = Colors.White,
            FontSize = 15,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 1,
            VerticalOptions = LayoutOptions.Center,
        };

        var bar = new Grid
        {
            Padding = new Thickness(12, 12),
            ColumnSpacing = 12,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            VerticalOptions = LayoutOptions.Start,
            BackgroundColor = Color.FromArgb("#66000000"),
        };
        bar.Add(close, 0);
        bar.Add(name, 1);
        bar.Add(open, 2);

        Content = new Grid { Children = { image, bar } };
    }

    protected override bool OnBackButtonPressed()
    {
        SafeUi.Run(CloseAsync);
        return true;
    }

    private Task CloseAsync() => Navigation.PopModalAsync(animated: true);

    private void OnPinch(object? sender, PinchGestureUpdatedEventArgs e)
    {
        switch (e.Status)
        {
            case GestureStatus.Started:
                startScale = scale;
                break;
            case GestureStatus.Running:
                // e.Scale is the change since the last update, not since the start.
                Zoom(Math.Clamp(scale + (e.Scale - 1) * startScale, 1, 5));
                break;
        }
    }

    private void Zoom(double value)
    {
        scale = value;
        image.Scale = value;
    }
}
