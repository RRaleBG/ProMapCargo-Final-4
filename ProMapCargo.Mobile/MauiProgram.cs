#if DEBUG
// AddDebug below exists only in Debug: outside the #if a Release "remove unused usings"
// deletes this line and the Debug build breaks.
using Microsoft.Extensions.Logging;
#endif
using Microsoft.Extensions.Options;
using ProMapCargo.Mobile.Models;
using ProMapCargo.Mobile.Services;
using ProMapCargo.Mobile.ViewModels;
using ProMapCargo.Mobile.Views;

namespace ProMapCargo.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        // A connection attempt without signal blocks a pool thread for many seconds
        // (Android HttpURLConnection); a larger minimum keeps the app responsive meanwhile.
        ThreadPool.GetMinThreads(out var workerThreads, out var ioThreads);
        ThreadPool.SetMinThreads(Math.Max(workerThreads, 24), Math.Max(ioThreads, 24));

        // The language before any page is created (pages read their texts in XAML).
        Localization.Loc.Initialize();

        var builder = MauiApp.CreateBuilder();

        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            })
            .ConfigureMauiHandlers(handlers =>
            {
                Maps.NavigationMapView.AddHandlers(handlers);
#if ANDROID
                // Number badge on the Poruke tab (TabBadges).
                handlers.AddHandler(typeof(Shell), typeof(BadgeShellRenderer));
#endif
            });

        builder.Services.Configure<MobileAppOptions>(options =>
        {
            // 10.0.2.2 is the host PC only inside the Android emulator; a real phone or
            // tablet must use the PC's LAN address (changeable in Podešavanja).
            // A build for distribution (Google Play) carries the public server address
            // (-p:DefaultApiBaseUrl=...); the driver can still change it in Podešavanja.
            var builtIn = typeof(MauiProgram).Assembly
                .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
                .OfType<System.Reflection.AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "DefaultApiBaseUrl")?.Value;

            options.ApiBaseUrl = !string.IsNullOrWhiteSpace(builtIn)
                ? (builtIn.EndsWith('/') ? builtIn : builtIn + "/")
                : DeviceInfo.Platform != DevicePlatform.Android
                    ? "http://localhost:8080/"
                    : DeviceInfo.DeviceType == DeviceType.Virtual
                        ? "http://10.0.2.2:8080/"
                        : "http://192.168.1.2:8080/";
        });

        builder.Services.AddSingleton<TokenStore>();
        builder.Services.AddSingleton<MobileServerEndpointService>();
        // Sign-in and token refresh without ApiAuthHandler (the handler refreshes through it).
        builder.Services.AddHttpClient<AuthApiClient>((services, client) =>
        {
            var options = services.GetRequiredService<IOptions<MobileAppOptions>>().Value;
            client.BaseAddress = new Uri(options.ApiBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        // DelegatingHandlers used with AddHttpMessageHandler must be transient: HttpClientFactory
        // builds a new handler chain on every rotation and a reused instance throws.
        builder.Services.AddTransient<ApiAuthHandler>();
        builder.Services.AddSingleton<MobileSessionService>();
        builder.Services.AddSingleton<IMobileNotifier, MobileNotifier>();
        builder.Services.AddHttpClient<ApiClient>((services, client) =>
        {
            var options = services.GetRequiredService<IOptions<MobileAppOptions>>().Value;
            client.BaseAddress = new Uri(options.ApiBaseUrl);
            // Per-request timeouts are enforced by ApiClient (routing may take much longer than 20 s).
            client.Timeout = TimeSpan.FromMinutes(3);
        })
            .AddHttpMessageHandler<ApiAuthHandler>();

        builder.Services.AddHttpClient<OfflineMapService>((services, client) =>
        {
            var options = services.GetRequiredService<IOptions<MobileAppOptions>>().Value;
            client.BaseAddress = new Uri(options.ApiBaseUrl);
            client.Timeout = TimeSpan.FromMinutes(10);
        });

        builder.Services.AddHttpClient<OfflineRoutingBundleService>((services, client) =>
        {
            var options = services.GetRequiredService<IOptions<MobileAppOptions>>().Value;
            client.BaseAddress = new Uri(options.ApiBaseUrl);
            client.Timeout = TimeSpan.FromMinutes(10);
        });

        builder.Services.AddSingleton<OfflineWebCache>();
        builder.Services.AddSingleton<SavedRouteStore>();
        builder.Services.AddSingleton<OfflineRoutingEngine>();
        builder.Services.AddSingleton<DriverPortalStore>();
        builder.Services.AddSingleton<GpsTracker>();
        builder.Services.AddSingleton<GpsTelemetryUploader>();
        builder.Services.AddSingleton<StopArrivalMonitor>();
        builder.Services.AddSingleton<DrivingTimeTracker>();
        builder.Services.AddSingleton<StopActionQueue>();
        builder.Services.AddSingleton<ExpenseQueue>();
        builder.Services.AddSingleton<DeliveryProofQueue>();
        builder.Services.AddSingleton<VehicleCheckQueue>();
        builder.Services.AddSingleton<TruckProfileProvider>();
        builder.Services.AddSingleton<DriverDataCache>();
        builder.Services.AddSingleton<ErrorReporter>();
        builder.Services.AddSingleton<DocumentReminders>();
        builder.Services.AddSingleton<ChatClient>();
        builder.Services.AddSingleton<ProfilePhotoCache>();
        builder.Services.AddSingleton<MessageAttachmentCache>();
        builder.Services.AddSingleton<AppUpdateService>();
        builder.Services.AddSingleton<GpsSetup>();

#if ANDROID
        // Navigation WebView requests go through the offline cache (map from the
        // downloaded file, page and assets from the stored copy when there is no signal).
        Microsoft.Maui.Handlers.WebViewHandler.Mapper.AppendToMapping("WebViewClient", (handler, _) =>
        {
            var cache = handler.MauiContext?.Services.GetService<OfflineWebCache>();
            if (cache is not null && handler is Microsoft.Maui.Handlers.WebViewHandler webViewHandler)
            {
                handler.PlatformView.SetWebViewClient(new OfflineWebViewClient(webViewHandler, cache));
            }
        });
        // Mail screens: fields without the Android underline.
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("PlainEntry", (handler, view) =>
        {
            if (view is PlainEntry)
            {
                handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
            }
        });
        Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping("PlainEditor", (handler, view) =>
        {
            if (view is PlainEditor)
            {
                handler.PlatformView.BackgroundTintList = Android.Content.Res.ColorStateList.ValueOf(Android.Graphics.Color.Transparent);
            }
        });
        // Mail bodies: no JavaScript, no file or content access (the HTML comes from strangers).
        Microsoft.Maui.Handlers.WebViewHandler.Mapper.AppendToMapping("MailNoScript", (handler, view) =>
        {
            if (view is MailBodyView)
            {
                handler.PlatformView.Settings.JavaScriptEnabled = false;
                handler.PlatformView.Settings.AllowFileAccess = false;
                handler.PlatformView.Settings.AllowContentAccess = false;
                handler.PlatformView.Settings.SetSupportMultipleWindows(false);
            }
        });
#endif

        // Transient: a recreated activity gets a new shell (see App.CreateWindow).
        builder.Services.AddTransient<AppShell>();
        builder.Services.AddTransient<MainPage>();
        builder.Services.AddTransient<LoginViewModel>();
        builder.Services.AddTransient<DashboardViewModel>();
        builder.Services.AddTransient<NavigationViewModel>();
        builder.Services.AddTransient<MapInstallViewModel>();
        builder.Services.AddTransient<SettingsViewModel>();
        builder.Services.AddTransient<TripDetailsViewModel>();
        builder.Services.AddTransient<CompanyTripsViewModel>();
        builder.Services.AddTransient<ExpenseViewModel>();
        builder.Services.AddSingleton<DeliveryProofViewModel>();
        builder.Services.AddTransient<VehicleCheckViewModel>();
        builder.Services.AddTransient<ExpensesViewModel>();
        builder.Services.AddTransient<EesViewModel>();
        builder.Services.AddTransient<ManageViewModel>();
        builder.Services.AddTransient<MessagesViewModel>();
        builder.Services.AddTransient<ProfileViewModel>();
        builder.Services.AddSingleton<NotificationSync>();
        builder.Services.AddTransient<NewTripViewModel>();
        builder.Services.AddTransient<HistoryViewModel>();
        builder.Services.AddTransient<MailViewModel>();
        builder.Services.AddTransient<MailReadViewModel>();
        builder.Services.AddTransient<MailComposeViewModel>();
        builder.Services.AddTransient<LoginPage>();
        builder.Services.AddTransient<DashboardPage>();
        builder.Services.AddTransient<MapInstallPage>();
        builder.Services.AddTransient<MobileNavigationPage>();
        builder.Services.AddTransient<SettingsPage>();
        builder.Services.AddTransient<TripDetailsPage>();
        builder.Services.AddTransient<ExpensePage>();
        builder.Services.AddTransient<DeliveryProofPage>();
        builder.Services.AddTransient<VehicleCheckPage>();
        builder.Services.AddTransient<ExpensesPage>();
        builder.Services.AddTransient<EesPage>();
        builder.Services.AddTransient<FleetMapPage>();
        builder.Services.AddTransient<ManagePage>();
        builder.Services.AddTransient<MessagesPage>();
        builder.Services.AddTransient<ProfilePage>();
        builder.Services.AddTransient<NewTripPage>();
        builder.Services.AddTransient<HistoryPage>();
        builder.Services.AddTransient<MailPage>();
        builder.Services.AddTransient<MailReadPage>();
        builder.Services.AddTransient<MailComposePage>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }
}
