using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Infrastructure;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services;

/// <summary>
/// Live positions from the company's iTrack vehicle tracking, read through its share link
/// (its token). The link's page uses a small JSON API: sign in with the
/// token, list the shared vehicles ("targets"), ask for their current positions. Every
/// Telematics:ITrack:IntervalSeconds (default 15, the iTrack page itself polls about as often):
/// a vehicle is matched to ours by registration (created when missing, with
/// CreateMissingVehicles) and a new fix goes through IGpsTelemetryService (stored, live on
/// Praćenje). It only connects the vehicle: for dispatch and administrators, no driver is
/// paired from it and it counts no EES days.
///
/// Token: Telematics:ITrack:ShareToken (several separated by commas) or ITRACK_SHARE_TOKEN in .env.
/// Company: Telematics:ITrack:CompanyId, else the only company in the database.
/// </summary>
public sealed class ITrackSyncService(
    IServiceScopeFactory scopes,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<ITrackSyncService> logger) : BackgroundService
{
    public const string HttpClientName = "itrack";
    private const string DefaultBaseUrl = "https://share.m.itrack.hu/api/v1.1/";

    private readonly Dictionary<string, string> sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<long, long> lastFixMicros = [];

    public sealed record VehicleState(long TargetId, string Name, string? Description, Guid? VehicleId, DateTimeOffset? FixAt, double? Latitude, double? Longitude, double? SpeedKmh);

    public DateTime? LastRunUtc { get; private set; }

    public string? LastError { get; private set; }

    public IReadOnlyList<VehicleState> Vehicles { get; private set; } = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var tokens = ShareTokens();
        if (tokens.Count == 0 || !configuration.GetValue("Telematics:ITrack:Enabled", true))
        {
            logger.LogInformation("iTrack sync off (no share token).");
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(5, configuration.GetValue("Telematics:ITrack:IntervalSeconds", 15d)));
        await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); // let the app start first
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var states = new List<VehicleState>();
                foreach (var token in tokens)
                {
                    states.AddRange(await SyncShareAsync(token, stoppingToken));
                }

                Vehicles = states;
                LastError = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "iTrack sync failed.");
                LastError = ex.Message;
            }

            LastRunUtc = DateTime.UtcNow;
            await Task.Delay(interval, stoppingToken);
        }
    }

    private List<string> ShareTokens()
    {
        var raw = configuration["Telematics:ITrack:ShareToken"] ?? DotEnvFile.Load().Get("ITRACK_SHARE_TOKEN") ?? "";
        return raw.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct().ToList();
    }

    private async Task<List<VehicleState>> SyncShareAsync(string token, CancellationToken ct)
    {
        var positions = await SendAsync<List<ITrackPosition>>(token, async (client, cookie) =>
        {
            using var targetsRequest = new HttpRequestMessage(HttpMethod.Get, "targets?offset=0&limit=500&order=asc");
            targetsRequest.Headers.Add("Cookie", cookie);
            using var targetsResponse = await client.SendAsync(targetsRequest, ct);
            if (!targetsResponse.IsSuccessStatusCode) return (targetsResponse.StatusCode, null);
            var targets = await targetsResponse.Content.ReadFromJsonAsync<List<ITrackTarget>>(ct) ?? [];
            if (targets.Count == 0) return (HttpStatusCode.OK, []);

            using var positionsRequest = new HttpRequestMessage(HttpMethod.Post, "targets/positions/tracking")
            {
                Content = JsonContent.Create(targets.Select(x => new { targetId = x.Id, fromTimeMicros = -1, asynchronous = false }))
            };
            positionsRequest.Headers.Add("Cookie", cookie);
            using var positionsResponse = await client.SendAsync(positionsRequest, ct);
            if (!positionsResponse.IsSuccessStatusCode) return (positionsResponse.StatusCode, null);
            return (HttpStatusCode.OK, await positionsResponse.Content.ReadFromJsonAsync<List<ITrackPosition>>(ct) ?? []);
        }, ct);

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
        var telemetry = scope.ServiceProvider.GetRequiredService<IGpsTelemetryService>();
        var companyId = await CompanyIdAsync(db, ct);
        if (companyId is null)
        {
            throw new InvalidOperationException("Telematics:ITrack:CompanyId nije podešen, a u bazi nije tačno jedna kompanija.");
        }

        var vehicles = await db.Vehicles.Where(x => x.CompanyId == companyId).ToListAsync(ct);
        var createMissing = configuration.GetValue("Telematics:ITrack:CreateMissingVehicles", true);
        var states = new List<VehicleState>();

        foreach (var item in positions)
        {
            if (item.Target is not { } target || string.IsNullOrWhiteSpace(target.Name)) continue;

            var key = PlateKey(target.Name);
            var vehicle = vehicles.FirstOrDefault(x => PlateKey(x.Registration) == key);
            if (vehicle is null && createMissing)
            {
                vehicle = new Vehicle
                {
                    Id = Guid.NewGuid(),
                    CompanyId = companyId.Value,
                    Registration = target.Name.Trim().ToUpperInvariant(),
                    Name = target.Name.Trim(),
                    Type = target.Category?.ToLowerInvariant() switch
                    {
                        "car" => VehicleType.Car,
                        "van" => VehicleType.Van,
                        "bus" => VehicleType.Bus,
                        "trailer" => VehicleType.Trailer,
                        _ => VehicleType.Truck
                    },
                    Status = VehicleStatus.Active,
                    Notes = $"Uvezeno iz iTrack praćenja (id {target.Id}). {target.Description}".Trim(),
                };
                db.Vehicles.Add(vehicle);
                vehicles.Add(vehicle);
                await db.SaveChangesAsync(ct);
                logger.LogInformation("iTrack: vehicle {Registration} created.", vehicle.Registration);
            }

            var fix = item.CurrentPosition;
            DateTimeOffset? fixAt = fix is null ? null : DateTimeOffset.FromUnixTimeMilliseconds(fix.TimeMicros / 1000);
            states.Add(new VehicleState(target.Id, target.Name, target.Description, vehicle?.Id, fixAt, fix?.Latitude, fix?.Longitude, fix?.Speed));
            if (vehicle is null || fix is null || fix.Latitude is null || fix.Longitude is null) continue;

            if (!lastFixMicros.TryGetValue(target.Id, out var last))
            {
                // After a restart: the newest tracking fix already stored for this vehicle.
                var stored = await db.VehiclePositionEvents.AsNoTracking()
                    .Where(x => x.CompanyId == companyId && x.VehicleId == vehicle.Id && x.Source == PositionSource.Telematics)
                    .MaxAsync(x => (DateTimeOffset?)x.Timestamp, ct);
                last = stored is null ? 0 : stored.Value.ToUnixTimeMilliseconds() * 1000;
            }

            if (fix.TimeMicros / 1000 <= last / 1000) continue;

            var tripId = vehicle.CurrentTripId is Guid currentTripId && await db.Trips.AnyAsync(x => x.Id == currentTripId && x.Status == TripStatus.Active, ct)
                ? currentTripId
                : (Guid?)null;
            await telemetry.RecordTelematicsAsync(companyId.Value, new GpsPositionRequest(
                vehicle.Id, tripId, fix.Latitude.Value, fix.Longitude.Value, null, fix.Speed, ParseBearing(fix.Direction), fixAt), ct);
            lastFixMicros[target.Id] = fix.TimeMicros;
        }

        return states;
    }

    /// <summary>The iTrack session cookie for the token (signs in again once when it has expired).</summary>
    private async Task<T> SendAsync<T>(string token, Func<HttpClient, string, Task<(HttpStatusCode Status, T? Result)>> call, CancellationToken ct)
        where T : class
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        client.BaseAddress ??= new Uri(configuration["Telematics:ITrack:BaseUrl"] ?? DefaultBaseUrl);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (!sessions.TryGetValue(token, out var cookie))
            {
                cookie = await SignInAsync(client, token, ct);
                sessions[token] = cookie;
            }

            var (status, result) = await call(client, cookie);
            if (result is not null) return result;
            if (status is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden))
            {
                throw new HttpRequestException($"iTrack odgovor {(int)status}.");
            }

            sessions.Remove(token);
        }

        throw new HttpRequestException("iTrack link nije važeći ili je istekao.");
    }

    private static async Task<string> SignInAsync(HttpClient client, string token, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent([new("username", "_token_"), new("password", token)]);
        using var response = await client.PostAsync("login", content, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"iTrack prijava nije uspela ({(int)response.StatusCode}).");
        }

        var cookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [];
        var session = cookies.Select(x => x.Split(';', 2)[0]).Where(x => x.Contains('=')).ToList();
        return session.Count > 0 ? string.Join("; ", session) : throw new HttpRequestException("iTrack nije vratio sesiju.");
    }

    private async Task<Guid?> CompanyIdAsync(ProMapCargoDbContext db, CancellationToken ct)
    {
        if (Guid.TryParse(configuration["Telematics:ITrack:CompanyId"], out var configured)) return configured;
        var ids = await db.Companies.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).Take(2).ToListAsync(ct);
        return ids.Count == 1 ? ids[0] : null;
    }

    /// <summary>"PŽ 047-BV", "PZ047BV" and "pž-047-bv" are the same plate.</summary>
    public static string PlateKey(string? value)
    {
        var builder = new StringBuilder();
        foreach (var ch in (value ?? "").Replace("Đ", "D").Replace("đ", "d").Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(ch)) builder.Append(char.ToUpperInvariant(ch));
        }

        return builder.ToString();
    }

    /// <summary>iTrack sends the heading as a number or as the string "NaN" when standing.</summary>
    private static double? ParseBearing(JsonElement direction)
    {
        var value = direction.ValueKind switch
        {
            JsonValueKind.Number => direction.GetDouble(),
            JsonValueKind.String when double.TryParse(direction.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => double.NaN
        };
        return double.IsFinite(value) ? value : null;
    }

    private sealed record ITrackTarget(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("category")] string? Category);

    private sealed record ITrackFix(
        [property: JsonPropertyName("timeMicros")] long TimeMicros,
        [property: JsonPropertyName("latitude")] double? Latitude,
        [property: JsonPropertyName("longitude")] double? Longitude,
        [property: JsonPropertyName("speed")] double? Speed,
        [property: JsonPropertyName("direction")] JsonElement Direction);

    private sealed record ITrackPosition(
        [property: JsonPropertyName("target")] ITrackTarget? Target,
        [property: JsonPropertyName("currentPosition")] ITrackFix? CurrentPosition);
}
