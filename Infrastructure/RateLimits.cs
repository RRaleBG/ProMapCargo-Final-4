using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace ProMapCargo.Api.Infrastructure;

/// <summary>
/// Per user (or per IP when signed out) limits for the expensive and the guessable endpoints:
/// a route search can run for seconds, sign-in pages invite password guessing.
/// </summary>
public static class RateLimits
{
    public const string Routing = "routing";
    public const string Search = "search";
    public const string SignIn = "sign-in";
    public const string MobileErrors = "mobile-errors";
    public const string PublicTracking = "public-tracking";

    public static IServiceCollection AddProMapRateLimits(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
                }

                return ValueTask.CompletedTask;
            };

            // A driver reroutes at most every 10 s; dispatch compares a few alternatives.
            options.AddPolicy(Routing, context => Window(context, 30, TimeSpan.FromMinutes(1)));
            options.AddPolicy(Search, context => Window(context, 120, TimeSpan.FromMinutes(1)));
            options.AddPolicy(SignIn, context => Window(context, 20, TimeSpan.FromMinutes(1)));
            // Anonymous error reports from phones: a phone sends a few a day; a flood fills the audit log.
            // Refused reports stay in the phone's queue (it drops only on 400/404/409/422).
            options.AddPolicy(MobileErrors, context => Window(context, 100, TimeSpan.FromDays(1)));
            // The customer's tracking page (no sign-in): a refresh a minute is plenty; guessing codes is not.
            options.AddPolicy(PublicTracking, context => Window(context, 60, TimeSpan.FromMinutes(1)));
        });

        return services;
    }

    private static RateLimitPartition<string> Window(HttpContext context, int permits, TimeSpan window) =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.Identity?.IsAuthenticated == true
                ? "user:" + context.User.Identity.Name
                : "ip:" + context.Connection.RemoteIpAddress,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 });
}
