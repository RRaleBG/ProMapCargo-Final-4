using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using ProMapCargo.Api.Routing;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Infrastructure;

public static class ServiceCollectionExtensions
{
    public const string FrontendCorsPolicy = "Frontend";

    /// <summary>MVC controllers, Razor Pages, SignalR, CORS and proxy headers.</summary>
    public static IServiceCollection AddProMapWeb(this IServiceCollection services, IConfiguration configuration)
    {
        // A missing permission is 403 (PermissionDeniedException), never 401.
        services.AddControllers(options =>
        {
            options.Filters.Add<PermissionDeniedFilter>();
            options.Filters.Add<ServiceExceptionFilter>();
            options.Filters.Add<ApiAntiforgeryFilter>();
        });
        services.AddAntiforgery(options =>
        {
            options.HeaderName = ApiAntiforgeryFilter.HeaderName;
            // Secure over HTTPS (live, behind nginx with X-Forwarded-Proto), still usable on HTTP in dev.
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        });
        // A year of HSTS (the default is 30 days); applies only outside Development.
        services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));
        services.AddRazorPages(options =>
        {
            options.Conventions.AddPageRoute("/Account/Register", "/register");
            options.Conventions.AddPageRoute("/Customers/Index", "/clients");
            options.Conventions.AddPageRoute("/Customers/Edit", "/clients/edit");
            options.Conventions.AddPageRoute("/Customers/Details", "/clients/details/{id:guid}");
        });
        // Pages by role (RolePageFilter): a driver typing a fleet address goes to his portal.
        services.Configure<MvcOptions>(options => options.Filters.Add<RolePageFilter>());
        // Serbian validation messages for every page and controller.
        services.Configure<MvcOptions>(ProMapCargo.Api.Infrastructure.Web.ValidationMessages.Configure);
        services.Configure<ProMapCargo.Api.Services.Mail.MailOptions>(configuration.GetSection("Mail"));
        services.AddProblemDetails();
        services.AddMemoryCache();
        services.AddHttpContextAccessor();
        services.AddSignalR();

        // Data Protection (sign-in cookies, iTrack tokens) derives its keys per application name,
        // which ASP.NET takes from the app folder by default: the same key ring in another folder
        // (the VPS publish folder vs /app/ in Docker) cannot read what the other one protected.
        // DataProtection:ApplicationName pins it; the payloads made so far use "/app/".
        if (configuration["DataProtection:ApplicationName"] is { Length: > 0 } applicationName)
        {
            services.AddDataProtection().SetApplicationName(applicationName);
        }

        // X-Forwarded-* only from a reverse proxy on the local/Docker network (or the ones in
        // ForwardedHeaders:KnownProxies); anyone else could fake the client IP the rate limits use.
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            foreach (var network in new[] { "127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "::1/128" })
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }

            foreach (var proxy in configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
            {
                options.KnownProxies.Add(System.Net.IPAddress.Parse(proxy));
            }
        });

        // HTML, JSON, JS, CSS and the map style shrink 5-10x; map archives and packages are
        // already compressed and served with Range requests, so they stay as they are.
        services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
            options.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
            options.MimeTypes = Microsoft.AspNetCore.ResponseCompression.ResponseCompressionDefaults.MimeTypes
                .Concat(["application/geo+json", "image/svg+xml", "application/problem+json"]);
        });
        services.AddOutputCache();
        services.AddProMapRateLimits();
        services.AddProMapHealthChecks();

        // Blank entries let docker-compose.prod.yml switch off the development origins.
        var configuredOrigins = (configuration.GetSection("Cors:Origins").Get<string[]>() ?? [])
            .Where(origin => !string.IsNullOrWhiteSpace(origin))
            .ToArray();
        string[] corsOrigins = configuredOrigins.Length > 0 ? configuredOrigins : ["http://localhost:3000", "http://localhost:5173"];

        services.AddCors(options => options.AddPolicy(FrontendCorsPolicy, policy => policy
            .WithOrigins(corsOrigins)
            .AllowAnyMethod()
            .AllowAnyHeader()
            .AllowCredentials()));

        return services;
    }

    /// <summary>Fleet business logic, page queries, accounts and background jobs.</summary>
    public static IServiceCollection AddProMapApplication(this IServiceCollection services)
    {
        services.AddScoped<ICurrentUserContext, CurrentUserContext>();
        services.AddSingleton<UserPresenceTracker>();
        services.AddScoped<INotificationFeed, NotificationFeed>();
        services.AddScoped<IVehicleService, VehicleService>();
        services.AddScoped<IDriverService, DriverService>();
        services.AddScoped<IOrderService, OrderService>();
        services.AddScoped<ProMapCargo.Api.Services.Transport.StopOrderService>();
        services.AddScoped<ProMapCargo.Api.Services.Customers.CustomerService>();
        services.AddScoped<ProMapCargo.Api.Services.Invoicing.InvoiceService>();
        services.AddScoped<TripCalculationService>();
        services.AddScoped<OrderTrackingService>();
        services.AddScoped<ProMapCargo.Api.Services.DriverApp.VehicleCheckService>();
        services.AddScoped<ITripService, TripService>();
        services.AddScoped<IFleetDashboardService, FleetDashboardService>();
        // Read side of the web pages: used by the API controllers and by the Razor pages,
        // which embed the first load in the page (see InitialDataPageModel).
        services.AddScoped<DispatchQueries>();
        services.AddScoped<FinanceQueries>();
        services.AddScoped<IFinanceService, FinanceService>();
        services.AddScoped<ModerationQueries>();
        services.AddScoped<DriverReportQueries>();
        services.AddScoped<ComplianceQueries>();
        services.AddScoped<IComplianceService, ComplianceService>();
        services.AddScoped<ReportQueries>();
        services.AddScoped<AlertQueries>();
        services.AddScoped<IAlertService, AlertService>();
        services.AddScoped<AuditQueries>();
        services.AddScoped<DriverPortalQueries>();
        services.AddScoped<IDriverAppService, DriverAppService>();
        services.AddScoped<DriverChatService>();
        services.AddScoped<IChatService, ChatService>();
        services.AddScoped<IUserMessageService, UserMessageService>();
        services.AddScoped<IOperationsService, OperationsService>();
        services.AddScoped<IModerationService, ModerationService>();
        services.AddScoped<IMobileErrorService, MobileErrorService>();
        services.AddScoped<ITripRouteService, TripRouteService>();
        services.AddScoped<IGpsTelemetryService, GpsTelemetryService>();
        services.AddScoped<IStoredFileService, StoredFileService>();
        services.AddScoped<IRestrictionAdminService, RestrictionAdminService>();
        services.AddScoped<AuditWriter>();
        services.AddScoped<FileStorageService>();
        services.AddScoped<MobileTokenService>();
        services.AddScoped<IAccountAdminService, AccountAdminService>();
        services.AddHttpClient<IIPAddressLocationService, IpAddressLocationService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(8);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ProMapCargo/1.0");
        });

        services.AddScoped<IEesRepository, EesRepository>();
        services.AddScoped<IEesService, EesService>();
        services.AddHostedService<EesBackfillService>();

        // Fixed phone errors (older build, not seen in the new one) and errors older than 30 days go by themselves.
        services.AddHostedService<MobileErrorCleanupService>();
        services.AddHostedService<DataRetentionService>();
        services.AddHostedService<MaintenanceReminderService>();
        services.AddHostedService<GeofenceService>();

        return services;
    }

    /// <summary>Place search, truck bans, road restrictions, PostGIS routing and the OSRM fallback.</summary>
    public static IServiceCollection AddProMapRouting(this IServiceCollection services)
    {
        // Place search from the offline place indexes (no external geocoder).
        services.AddSingleton<IGeocodingService, OfflinePlaceGeocodingService>();

        // Truck driving bans: daily read of the truckban.eu calendar, used only after review (/truck-bans).
        services.AddSingleton<TruckBanRepository>();
        services.AddSingleton<TruckBanSchedule>();
        services.AddSingleton<RouteBanCheck>();
        services.AddSingleton<CountryLocator>();
        services.AddSingleton<TruckBanSyncService>();
        services.AddHostedService(sp => sp.GetRequiredService<TruckBanSyncService>());
        // Live vehicle positions from the company's iTrack share link (off without a token).
        services.AddSingleton<TelematicsTokenProtector>();
        services.AddSingleton<ProMapCargo.Api.Services.Mail.MailPasswordProtector>();
        services.AddHttpClient<ProMapCargo.Api.Services.Mail.MailcowClient>(client => client.Timeout = TimeSpan.FromSeconds(20));
        services.AddScoped<ProMapCargo.Api.Services.Mail.MailboxProvisioner>();
        services.AddSingleton<ProMapCargo.Api.Services.Mail.IMailConnector, ProMapCargo.Api.Services.Mail.MailKitConnector>();
        services.AddScoped<ProMapCargo.Api.Services.Mail.MailAccountService>();
        services.AddScoped<ProMapCargo.Api.Services.Mail.MailSyncer>();
        services.AddSingleton<ProMapCargo.Api.Services.Mail.MailSyncService>();
        services.AddHostedService(sp => sp.GetRequiredService<ProMapCargo.Api.Services.Mail.MailSyncService>());
        services.AddSingleton<ProMapCargo.Api.Services.Mail.IMailSyncTrigger>(sp => sp.GetRequiredService<ProMapCargo.Api.Services.Mail.MailSyncService>());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ProMapCargo.Api.Services.Mail.MailSendLimiter>();
        services.AddScoped<ProMapCargo.Api.Services.Mail.MailReadService>();
        services.AddScoped<ProMapCargo.Api.Services.Mail.MailSendService>();
        // Polish SENT: carrier supplements sent to PUESC from the order's trip (/sent).
        services.AddSingleton<ProMapCargo.Api.Services.Sent.SentSecretProtector>();
        // Public API and webhooks for customers' systems (/settings/integrations).
        services.AddScoped<ProMapCargo.Api.Services.Integrations.PublicApiService>();
        services.AddHttpClient(ProMapCargo.Api.Services.Integrations.WebhookService.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ProMapCargo-Webhooks/1.0");
        }).ConfigurePrimaryHttpMessageHandler(ProMapCargo.Api.Services.Integrations.WebhookService.Handler);
        services.AddSingleton<ProMapCargo.Api.Services.Integrations.WebhookService>();
        services.AddHostedService(sp => sp.GetRequiredService<ProMapCargo.Api.Services.Integrations.WebhookService>());
        services.AddHttpClient<ProMapCargo.Api.Services.Sent.PuescClient>(client => client.Timeout = TimeSpan.FromSeconds(60));
        services.AddSingleton<ProMapCargo.Api.Services.Sent.SentAutomationService>();
        services.AddHostedService(sp => sp.GetRequiredService<ProMapCargo.Api.Services.Sent.SentAutomationService>());
        // RMPD: the carrier's own notification of a carriage through Poland (/sent).
        services.AddSingleton<ProMapCargo.Api.Services.Rmpd.RmpdAutomationService>();
        services.AddHostedService(sp => sp.GetRequiredService<ProMapCargo.Api.Services.Rmpd.RmpdAutomationService>());
        services.AddSingleton<ITrackSyncService>();
        services.AddHostedService(sp => sp.GetRequiredService<ITrackSyncService>());
        services.AddHttpClient(ITrackSyncService.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(20);
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false });

        services.AddHttpClient(TruckBanSyncService.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ProMapCargo/1.0 (truck navigation; daily ban calendar)");
        });

        services.AddHttpClient<IRoutingService, OsrmRoutingService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(40);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ProMapCargo/1.0");
        });

        services.AddHttpClient("MapTiles", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ProMapCargo/1.0");
        });

        services.AddScoped<IPostgresRestrictionRepository, PostgresRestrictionRepository>();
        services.AddScoped<IRestrictionEngine, PostgresRestrictionEngine>();

        // Stateless and shared: the repository only wraps the NpgsqlDataSource, the
        // restriction matcher and the graph cache keep process-wide caches per
        // graph_version and therefore must be singletons.
        services.AddSingleton<PostGisRoutingRepository>();
        services.AddSingleton<TurnRestrictionMatcher>();
        services.AddSingleton<RoutingGraphCache>();
        services.AddHostedService<RoutingGraphWarmupService>();
        services.AddScoped<ManeuverBuilder>();
        services.AddScoped<TruckEdgeEvaluator>();
        services.AddScoped<EdgeSnapper>();
        services.AddScoped<PostGisAStarRouter>();
        services.AddScoped<IPostGisRoutingService, PostGisRoutingService>();

        return services;
    }
}
