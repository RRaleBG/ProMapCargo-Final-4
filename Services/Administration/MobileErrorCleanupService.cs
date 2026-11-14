using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Controllers;
using ProMapCargo.Api.Data;

namespace ProMapCargo.Api.Services.Administration;

/// <summary>
/// Removes phone errors that are fixed (web: Greške sa telefona), every hour:
/// - an error of an older app build, once a newer build is published (app-releases/version.json)
///   and three days passed without the same error coming from the new build;
/// - every error older than 30 days.
/// "Rešeno" on the page removes an error by hand (all reports with the same message).
/// </summary>
public sealed partial class MobileErrorCleanupService(IServiceScopeFactory scopes, IWebHostEnvironment environment, ILogger<MobileErrorCleanupService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    private static readonly TimeSpan GraceAfterRelease = TimeSpan.FromDays(3);
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(30);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Let the start-up (schema, seed) finish first.
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ConfigureAwait(false);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var removed = await CleanAsync(stoppingToken).ConfigureAwait(false);
                if (removed > 0)
                {
                    logger.LogInformation("Removed {Count} fixed or old phone errors.", removed);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Cleaning phone errors failed.");
            }

            await Task.Delay(Interval, stoppingToken).ConfigureAwait(false);
        }
    }

    public async Task<int> CleanAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
        var now = DateTimeOffset.UtcNow;

        var removed = await db.AuditLogs
            .Where(x => x.Action == MobileErrorService.AuditAction && x.CreatedAt < now - MaxAge)
            .ExecuteDeleteAsync(ct)
            .ConfigureAwait(false);

        if (await LatestReleaseAsync(ct).ConfigureAwait(false) is not { } release || now - release.PublishedAt < GraceAfterRelease)
        {
            return removed;
        }

        var errors = await db.AuditLogs.AsNoTracking()
            .Where(x => x.Action == MobileErrorService.AuditAction)
            .Select(x => new { x.Id, x.NewValueJson })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var parsed = errors.Select(x => (x.Id, Report: Parse(x.NewValueJson))).ToList();
        // Messages still reported by the new build are not fixed.
        var stillHappening = parsed
            .Where(x => Build(x.Report?.AppVersion) >= release.VersionCode)
            .Select(x => Signature(x.Report?.Message))
            .ToHashSet(StringComparer.Ordinal);
        var fixedIds = parsed
            .Where(x => x.Report?.Kind != "report" &&
                        Build(x.Report?.AppVersion) is var build && build > 0 && build < release.VersionCode &&
                        !stillHappening.Contains(Signature(x.Report?.Message)))
            .Select(x => x.Id)
            .ToList();

        if (fixedIds.Count > 0)
        {
            removed += await db.AuditLogs.Where(x => fixedIds.Contains(x.Id)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        }

        return removed;
    }

    /// <summary>Removes every report with the same message ("Rešeno" on the page).</summary>
    public static async Task<int> ResolveAsync(ProMapCargoDbContext db, string message, CancellationToken ct)
    {
        var signature = Signature(message);
        var candidates = await db.AuditLogs.AsNoTracking()
            .Where(x => x.Action == MobileErrorService.AuditAction)
            .Select(x => new { x.Id, x.NewValueJson })
            .ToListAsync(ct)
            .ConfigureAwait(false);
        var ids = candidates.Where(x => Signature(Parse(x.NewValueJson)?.Message) == signature).Select(x => x.Id).ToList();
        return ids.Count == 0 ? 0 : await db.AuditLogs.Where(x => ids.Contains(x.Id)).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }

    private async Task<(int VersionCode, DateTimeOffset PublishedAt)?> LatestReleaseAsync(CancellationToken ct)
    {
        var file = Path.Combine(environment.ContentRootPath, "app-releases", "version.json");
        if (!File.Exists(file))
        {
            return null;
        }

        await using var stream = File.OpenRead(file);
        var info = await JsonSerializer.DeserializeAsync<MobileAppVersionFile>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web), ct).ConfigureAwait(false);
        return info is { VersionCode: > 0 } ? (info.VersionCode, info.PublishedAt ?? File.GetLastWriteTimeUtc(file)) : null;
    }

    private static MobileErrorReport? Parse(string? json)
    {
        try
        {
            return json is null ? null : JsonSerializer.Deserialize<MobileErrorReport>(json, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // "1.0 (3)" → 3; 0 when unknown.
    private static int Build(string? appVersion)
        => appVersion is not null && BuildPattern().Match(appVersion) is { Success: true } match &&
           int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var build) ? build : 0;

    // The same error, whatever the numbers in it (ids, times).
    private static string Signature(string? message)
        => DigitsPattern().Replace((message ?? string.Empty).Trim(), "#") is var text && text.Length > 200 ? text[..200] : text;

    [GeneratedRegex(@"\((\d+)\)")]
    private static partial Regex BuildPattern();

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitsPattern();
}
