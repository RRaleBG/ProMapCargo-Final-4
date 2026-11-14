using Microsoft.Maui.Controls.Shapes;

namespace ProMapCargo.Mobile.Services;

public sealed class MobileNotifier : IMobileNotifier
{
    private const uint EnterDurationMs = 220;
    private const uint ExitDurationMs = 180;
    private static readonly TimeSpan VisibleDuration = TimeSpan.FromSeconds(2.6);

    public Task ShowInfoAsync(string message, CancellationToken cancellationToken = default)
        => ShowAsync(message, Color.FromArgb("#38BDF8"), cancellationToken);

    public Task ShowSuccessAsync(string message, CancellationToken cancellationToken = default)
        => ShowAsync(message, Color.FromArgb("#10B981"), cancellationToken);

    public Task ShowWarningAsync(string message, CancellationToken cancellationToken = default)
        => ShowAsync(message, Color.FromArgb("#FBBF24"), cancellationToken);

    public Task ShowErrorAsync(string message, CancellationToken cancellationToken = default)
        => ShowAsync(message, Color.FromArgb("#FB7185"), cancellationToken);

    private static async Task ShowAsync(string message, Color accentColor, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            var page = ResolveActivePage();
            if (page is null)
            {
                return;
            }

            var host = EnsureToastHost(page);

            var toast = BuildToast(message, accentColor);
            toast.Opacity = 0;
            toast.TranslationX = 360;

            host.Children.Add(toast);

            try
            {
                await AnimateToastAsync(
                    toast,
                    targetOpacity: 1,
                    targetTranslationX: 0,
                    EnterDurationMs,
                    Easing.CubicOut,
                    cancellationToken);

                if (VisibleDuration > TimeSpan.Zero)
                {
                    await Task.Delay(VisibleDuration, cancellationToken);
                }

                await AnimateToastAsync(
                    toast,
                    targetOpacity: 0,
                    targetTranslationX: -24,
                    ExitDurationMs,
                    Easing.CubicIn,
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // no-op
            }
            finally
            {
                host.Children.Remove(toast);
            }
        });
    }

    private static async Task AnimateToastAsync(
        VisualElement element,
        double targetOpacity,
        double targetTranslationX,
        uint duration,
        Easing easing,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var completionSource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var animation = new Animation();

        animation.Add(
            0,
            1,
            new Animation(
                callback: value => element.Opacity = value,
                start: element.Opacity,
                end: targetOpacity,
                easing: easing));

        animation.Add(
            0,
            1,
            new Animation(
                callback: value => element.TranslationX = value,
                start: element.TranslationX,
                end: targetTranslationX,
                easing: easing));

        animation.Commit(
            owner: element,
            name: nameof(MobileNotifier),
            rate: 16,
            length: duration,
            easing: easing,
            finished: (_, wasCanceled) =>
            {
                if (wasCanceled)
                {
                    completionSource.TrySetCanceled(cancellationToken);
                    return;
                }

                completionSource.TrySetResult(true);
            });

        await completionSource.Task;
    }

    private static Grid BuildToast(string message, Color accentColor)
    {
        var card = new Border
        {
            BackgroundColor = Color.FromArgb("#E6061F19"),
            Stroke = accentColor,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Padding = new Thickness(12, 10),
            Content = new HorizontalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    new BoxView
                    {
                        WidthRequest = 8,
                        HeightRequest = 8,
                        CornerRadius = 4,
                        Color = accentColor,
                        VerticalOptions = LayoutOptions.Center
                    },
                    new Label
                    {
                        Text = message,
                        FontSize = 13,
                        TextColor = Colors.White,
                        VerticalTextAlignment = TextAlignment.Center,
                        MaxLines = 3,
                        LineBreakMode = LineBreakMode.WordWrap
                    }
                }
            }
        };

        return new Grid
        {
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(14, 12, 14, 0),
            InputTransparent = true,
            Children = { card }
        };
    }

    /// <summary>
    /// The layer the toasts are shown on, above the page's content. A page whose content is a
    /// Grid gets the layer as one more child; any other content is put into a new Grid first.
    /// </summary>
    /// <remarks>
    /// The page's content is taken off the page before it is put into the new Grid, in that
    /// order. The other way round (add to the Grid, then replace the page's content) left the
    /// content without a parent: the page clears the parent of the content it drops, also when
    /// that content already sits in the Grid. Without a parent it lost the page's binding
    /// context, so every binding on the screen went blank after the first toast on it:
    /// all sections visible at once, "Prijavi se" for a signed-in user, buttons without commands.
    /// Nothing gets its own binding context here; it is inherited from the page as usual.
    /// </remarks>
    private static AbsoluteLayout EnsureToastHost(Page page)
    {
        if (page is not ContentPage contentPage)
        {
            throw new InvalidOperationException("Toast host requires a ContentPage.");
        }

        if (contentPage.Content is not Grid grid)
        {
            var content = contentPage.Content;
            grid = new Grid();
            contentPage.Content = grid;
            if (content is not null)
            {
                grid.Children.Add(content);
            }
        }

        var host = grid.OfType<AbsoluteLayout>().FirstOrDefault(layout => layout.StyleId == "PmToastHost");
        if (host is not null)
        {
            return host;
        }

        host = new AbsoluteLayout
        {
            InputTransparent = true,
            StyleId = "PmToastHost",
            HorizontalOptions = LayoutOptions.Fill,
            VerticalOptions = LayoutOptions.Fill,
            ZIndex = 9999,
        };

        // Over every row and column of the page's own grid, not only its first cell.
        if (grid.RowDefinitions.Count > 1) Grid.SetRowSpan(host, grid.RowDefinitions.Count);
        if (grid.ColumnDefinitions.Count > 1) Grid.SetColumnSpan(host, grid.ColumnDefinitions.Count);
        grid.Children.Add(host);
        return host;
    }

    private static Page? ResolveActivePage()
    {
        var window = Application.Current?.Windows.FirstOrDefault(static w => w.Page is not null);
        if (window?.Page is not Page root)
        {
            return null;
        }

        if (root is Shell shell)
        {
            return shell.CurrentPage;
        }

        return root;
    }
}
