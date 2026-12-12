namespace ProMapCargo.Mobile.Views;

/// <summary>
/// The body of a mail. JavaScript is off (MauiProgram mapping) and links open in the phone's
/// browser or mail app, never inside the app. The HTML is already sanitized by the server.
/// </summary>
public sealed class MailBodyView : WebView
{
    public MailBodyView()
    {
        Navigating += OnNavigating;
    }

    private static void OnNavigating(object? sender, WebNavigatingEventArgs e)
    {
        if (Uri.TryCreate(e.Url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto" or "tel")
        {
            e.Cancel = true;
            Services.SafeUi.Run(() => Launcher.Default.OpenAsync(uri));
        }
    }
}
