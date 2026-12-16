using Microsoft.AspNetCore.StaticFiles;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Infrastructure;

public static class WebApplicationExtensions
{
    /// <summary>Middleware order: proxy headers, errors, static files, CORS, routing, auth, endpoints.</summary>
    public static WebApplication UseProMapPipeline(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseProMapSecurityHeaders();

        if (app.Environment.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }
        else
        {
            app.UseExceptionHandler();
            app.UseHsts();
        }

        app.UseResponseCompression();

        // Minified scripts and styles in production (scripts/minify-assets.mjs).
        if (!app.Environment.IsDevelopment() || app.Configuration.GetValue("Assets:UseMinified", false))
        {
            app.UseMiddleware<MinifiedAssetsMiddleware>();
        }
        app.UseStatusCodePages();

        // PMTiles archives, offline packages and styles are plain static files under wwwroot,
        // including HTTP Range requests (/maps/europe.pmtiles, /offline-bundles/...).
        var contentTypes = new FileExtensionContentTypeProvider();
        contentTypes.Mappings[".pmtiles"] = "application/octet-stream";
        contentTypes.Mappings[".pbf"] = "application/octet-stream";
        contentTypes.Mappings[".graphbundle"] = "application/octet-stream";
        contentTypes.Mappings[".places"] = "application/octet-stream";
        contentTypes.Mappings[".geojson"] = "application/geo+json"; // truck ban country borders
        app.UseStaticFiles(new StaticFileOptions
        {
            ContentTypeProvider = contentTypes,
            OnPrepareResponse = context => context.Context.Response.Headers.CacheControl = CacheControlFor(context.Context.Request),
        });

        app.UseCors(ServiceCollectionExtensions.FrontendCorsPolicy);
        app.UseRouting();
        app.UseAuthentication();

        // Every log line of a request carries its id, the user and the company (E4), so one
        // request or one company can be followed through the JSON logs.
        app.Use(async (context, next) =>
        {
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Request");
            using (logger.BeginScope(new Dictionary<string, object?>
            {
                ["RequestId"] = context.TraceIdentifier,
                ["UserId"] = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
                ["CompanyId"] = context.User.FindFirst("company_id")?.Value,
            }))
            {
                await next();
            }
        });

        // An account without a role is kept on the waiting page: also on pages that are open
        // to everyone (public home, "Pristup odbijen", sign-out confirmation), whose layout
        // would show him the menu of the system. API calls and hubs answer through the policies.
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path;
            if (HttpMethods.IsGet(context.Request.Method) &&
                context.User.Identity?.IsAuthenticated == true && !AppRoles.IsApproved(context.User) &&
                context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.RazorPages.PageActionDescriptor>() is not null &&
                !path.StartsWithSegments(AppRoles.PendingPath))
            {
                context.Response.Redirect(AppRoles.PendingPath);
                return;
            }

            // Administrators without two-step sign-in where it is required: only its setup page.
            if (HttpMethods.IsGet(context.Request.Method) &&
                context.User.Identity?.IsAuthenticated == true &&
                ProMapCargo.Api.Identity.TwoFactor.IsRequiredFor(context.User, context.RequestServices.GetRequiredService<IConfiguration>()) &&
                !ProMapCargo.Api.Identity.TwoFactor.IsOn(context.User) &&
                context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.RazorPages.PageActionDescriptor>() is not null &&
                !path.StartsWithSegments(ProMapCargo.Api.Identity.TwoFactor.SetupPath) &&
                !path.StartsWithSegments("/Account/Logout"))
            {
                context.Response.Redirect(ProMapCargo.Api.Identity.TwoFactor.SetupPath);
                return;
            }

            await next();
        });

        app.UseAuthorization();
        app.UseRateLimiter();
        app.UseOutputCache();

        app.MapHealthChecks("/health").AllowAnonymous().DisableRateLimiting();
        app.MapControllers();
        app.MapRazorPages();
        // Praćenje was merged into Dispečing (old bookmarks).
        app.MapGet("/monitoring", () => Results.Redirect("/dispatch")).AllowAnonymous();
        app.MapHub<NavigationHub>("/hubs/navigation-telemetry");

        return app;
    }

    /// <summary>
    /// Versioned URLs (asp-append-version, ?v= on the style) never change: a year, immutable.
    /// Libraries and fonts change only with a deployment: a week. Maps, packages and the rest
    /// keep their names when rebuilt, so the browser revalidates them (ETag, 304).
    /// </summary>
    private static string CacheControlFor(HttpRequest request)
    {
        if (request.Query.ContainsKey("v"))
        {
            return "public, max-age=31536000, immutable";
        }

        var path = request.Path;
        if (path.StartsWithSegments("/lib") || path.StartsWithSegments("/fonts") || path.StartsWithSegments("/icons"))
        {
            return "public, max-age=604800";
        }

        return "no-cache";
    }
}
