using System.Collections.Concurrent;
using Microsoft.Extensions.FileProviders;

namespace ProMapCargo.Api.Infrastructure;

/// <summary>
/// Outside Development, /js/*.js and /css/*.css are answered with the minified copy that
/// scripts/minify-assets.mjs writes next to them (x.min.js, x.min.css). A copy older than its
/// original is ignored, so a forgotten minify step never serves stale code. Pages keep
/// referencing the originals (asp-append-version hashes the original, which is what changes).
/// </summary>
public sealed class MinifiedAssetsMiddleware(RequestDelegate next, IWebHostEnvironment environment)
{
    private readonly ConcurrentDictionary<string, (DateTimeOffset Original, string? Minified)> lookups = new(StringComparer.OrdinalIgnoreCase);

    public Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value;
        if (path is not null &&
            (path.StartsWith("/js/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/css/", StringComparison.OrdinalIgnoreCase)) &&
            (path.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".css", StringComparison.OrdinalIgnoreCase)) &&
            !path.Contains(".min.", StringComparison.OrdinalIgnoreCase) &&
            Minified(path) is { } minified)
        {
            context.Request.Path = minified;
        }

        return next(context);
    }

    private string? Minified(string path)
    {
        var original = environment.WebRootFileProvider.GetFileInfo(path);
        if (!original.Exists)
        {
            return null;
        }

        if (lookups.TryGetValue(path, out var known) && known.Original == original.LastModified)
        {
            return known.Minified;
        }

        var candidate = path[..path.LastIndexOf('.')] + ".min" + path[path.LastIndexOf('.')..];
        IFileInfo copy = environment.WebRootFileProvider.GetFileInfo(candidate);
        var result = copy.Exists && copy.LastModified >= original.LastModified ? candidate : null;
        lookups[path] = (original.LastModified, result);
        return result;
    }
}
