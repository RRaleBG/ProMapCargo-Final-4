namespace ProMapCargo.Api.Infrastructure;

/// <summary>
/// Security headers on every answer (S10). The pages still have inline scripts and onclick
/// attributes, so scripts allow 'unsafe-inline' for now; what the policy does block: scripts,
/// frames and form posts from other sites, plugins, the pages inside a foreign site
/// (frame-ancestors), sniffed content types and the full address in the Referer.
/// MapLibre runs its workers from blob: URLs; SignalR needs ws:/wss:.
/// </summary>
public static class SecurityHeaders
{
    public const string ContentSecurityPolicy =
        "default-src 'self'; " +
        "script-src 'self' 'unsafe-inline'; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob:; " +
        "font-src 'self' data:; " +
        "connect-src 'self' ws: wss:; " +
        "worker-src 'self' blob:; " +
        "child-src 'self' blob:; " +
        "frame-src 'self' blob:; " +
        "media-src 'self' blob:; " +
        "object-src 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'; " +
        "frame-ancestors 'self'";

    public static IApplicationBuilder UseProMapSecurityHeaders(this IApplicationBuilder app)
        => app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers["X-Content-Type-Options"] = "nosniff";
                headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                // Camera and microphone are not used by the web; location only by the navigation page itself.
                headers["Permissions-Policy"] = "camera=(), microphone=(), payment=(), usb=(), geolocation=(self)";
                headers["X-Frame-Options"] = "SAMEORIGIN";
                if (!headers.ContainsKey("Content-Security-Policy"))
                {
                    headers["Content-Security-Policy"] = ContentSecurityPolicy;
                }

                return Task.CompletedTask;
            });

            await next();
        });
}
