using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Identity;

public static class IdentityServiceCollectionExtensions
{
    // Web pages sign in with the Identity cookie, the phone sends "Authorization: Bearer".
    // Endpoints without an explicit scheme ([Authorize], [Authorize(Roles = ...)], none)
    // used only the cookie, so the phone's token was ignored there (empty dashboard,
    // 401 on /api/driver). The policy scheme picks the scheme per request.
    public const string CookieOrBearerScheme = "CookieOrBearer";
    public const string CookieName = "ProMapCargo.Identity";

    /// <summary>ASP.NET Core Identity (web cookie), the phone's JWT bearer and the permission policies.</summary>
    public static IServiceCollection AddProMapIdentity(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services
            .AddIdentity<ApplicationUser, ApplicationRole>(options =>
            {
                // Sign-in is by e-mail: two accounts with one e-mail could not both sign in.
                options.User.RequireUniqueEmail = true;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredLength = 8;
                options.SignIn.RequireConfirmedAccount = false;
            })
            .AddEntityFrameworkStores<ProMapCargoDbContext>()
            .AddDefaultTokenProviders();

        services.AddScoped<IUserClaimsPrincipalFactory<ApplicationUser>, IdentityClaimsFactory>();
        // Real mail once an SMTP server is configured (Mail:System:Host, api.env on the VPS).
        if (!string.IsNullOrWhiteSpace(configuration["Mail:System:Host"]))
        {
            services.AddScoped<ProMapCargo.Api.Services.Mail.SmtpSystemMailSender>();
            services.AddScoped<ProMapCargo.Api.Services.Mail.ISystemMailSender>(sp => sp.GetRequiredService<ProMapCargo.Api.Services.Mail.SmtpSystemMailSender>());
            services.AddScoped<IIdentityEmailSender>(sp => sp.GetRequiredService<ProMapCargo.Api.Services.Mail.SmtpSystemMailSender>());
        }
        else
        {
            services.AddScoped<ProMapCargo.Api.Services.Mail.ISystemMailSender, ProMapCargo.Api.Services.Mail.NullSystemMailSender>();
            services.AddScoped<IIdentityEmailSender, LoggingIdentityEmailSender>();
        }

        // A deactivated or locked account (new security stamp) loses its web session within a
        // minute instead of keeping the 8-hour sliding cookie.
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.FromMinutes(1));

        services.ConfigureApplicationCookie(options =>
        {
            options.LoginPath = "/login";
            options.LogoutPath = "/Account/Logout";
            options.AccessDeniedPath = "/Account/AccessDenied";
            options.ReturnUrlParameter = "returnUrl";
            options.SlidingExpiration = true;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.Cookie.Name = CookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

            // Refused: an API call gets 403 (a redirect to an HTML page is useless to a script);
            // an account that still waits for its role goes to the waiting page; anyone else
            // to "Pristup odbijen".
            options.Events.OnRedirectToAccessDenied = context =>
            {
                if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/hubs"))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                }

                context.Response.Redirect(AppRoles.IsApproved(context.HttpContext.User) ? context.RedirectUri : AppRoles.PendingPath);
                return Task.CompletedTask;
            };
        });

        var mobileAuth = AddMobileAuthOptions(services, configuration, environment);

        services
            .AddAuthentication(options =>
            {
                options.DefaultScheme = CookieOrBearerScheme;
                options.DefaultAuthenticateScheme = CookieOrBearerScheme;
                options.DefaultChallengeScheme = CookieOrBearerScheme;
                options.DefaultForbidScheme = CookieOrBearerScheme;
            })
            .AddPolicyScheme(CookieOrBearerScheme, "Identity cookie or mobile bearer token", options =>
            {
                options.ForwardDefaultSelector = context =>
                    context.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
                    (context.Request.Path.StartsWithSegments("/hubs") && context.Request.Query.ContainsKey("access_token"))
                        ? JwtBearerDefaults.AuthenticationScheme
                        : IdentityConstants.ApplicationScheme;
            })
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = mobileAuth.Issuer,
                    ValidateAudience = true,
                    ValidAudience = mobileAuth.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(mobileAuth.SigningKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromMinutes(2)
                };
                // SignalR from the phone: WebSockets cannot always carry a header, the client
                // then sends the token as ?access_token= (only accepted on the hub).
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        var token = context.Request.Query["access_token"];
                        if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                        {
                            context.Token = token;
                        }

                        return Task.CompletedTask;
                    },
                };
            });

        services.AddAuthorization(options =>
        {
            // Every page and API needs a signed-in user (cookie or phone token) unless it is
            // marked [AllowAnonymous]: login, public home, phone navigation shell, map catalogs.
            //
            // Signed in is not enough: a registered account has no role until an administrator
            // gives it one, and until then it sees nothing. The same rule is the default policy,
            // so a plain [Authorize] cannot let such an account in either.
            var approved = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .RequireAssertion(context => AppRoles.IsApproved(context.User))
                .Build();
            options.FallbackPolicy = approved;
            options.DefaultPolicy = approved;

            options.AddPolicy(AppRoles.SignedInPolicy, policy => policy.RequireAuthenticatedUser());

            options.AddPolicy("MobileBearer", policy =>
            {
                policy.AuthenticationSchemes.Add(JwtBearerDefaults.AuthenticationScheme);
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context => AppRoles.IsApproved(context.User));
            });

            options.AddPolicy("AppOrMobile", policy =>
            {
                policy.AuthenticationSchemes.Add(IdentityConstants.ApplicationScheme);
                policy.AuthenticationSchemes.Add(JwtBearerDefaults.AuthenticationScheme);
                policy.RequireAuthenticatedUser();
                policy.RequireAssertion(context => AppRoles.IsApproved(context.User));
            });

            // One policy per permission of the catalog the admin page assigns to roles.
            foreach (var permission in AccountAdminService.PermissionCatalog)
            {
                options.AddPolicy(permission, policy =>
                    policy.RequireAssertion(context =>
                        context.User.IsInRole("Administrator") ||
                        context.User.HasClaim("permission", permission)));
            }
        });

        return services;
    }

    private static MobileAuthOptions AddMobileAuthOptions(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.Configure<MobileAuthOptions>(configuration.GetSection("MobileAuth"));
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<MobileAuthOptions>>().Value);

        var options = configuration.GetSection("MobileAuth").Get<MobileAuthOptions>() ?? new MobileAuthOptions();

        if (Encoding.UTF8.GetByteCount(options.SigningKey) < 32)
        {
            throw new InvalidOperationException("MobileAuth:SigningKey mora imati najmanje 32 bajta.");
        }

        if (!environment.IsDevelopment() &&
            string.Equals(options.SigningKey, new MobileAuthOptions().SigningKey, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "MobileAuth:SigningKey koristi podrazumevanu razvojnu vrednost. Postavite sopstveni kljuc pre pokretanja van Development okruzenja.");
        }

        return options;
    }
}
