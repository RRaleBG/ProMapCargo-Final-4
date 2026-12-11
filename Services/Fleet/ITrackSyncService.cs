using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Fleet;

/// <summary>
/// Live vehicle data from the company's iTrack share links (telematics_links, added on
/// /vehicles/itrack). The link's page uses a small JSON API: sign in with the token, list the
/// shared vehicles ("targets"), ask for their positions and sensors. Every
/// Telematics:ITrack:IntervalSeconds (default 15, as often as the iTrack page itself):
/// - a vehicle is matched to ours by registration, or created (a vehicle comes from a link or
///   from the "Novo vozilo" form);
/// - the driver named in the link's description ("/AB490PZ, Ime Prezime - Posao") is created
///   when missing and put on the vehicle;
/// - the latest state goes to vehicle_telematics (address, coordinates, speed, time, odometer,
///   battery, fuel tanks), the odometer also to the vehicle, and every new point of the path to
///   vehicle_position_events through IGpsTelemetryService (live on Dispatch and Praćenje);
/// - the fuel level to vehicle_fuel_samples (FuelAnalysis), and fuel gone while the vehicle
///   stands raises a "FuelDrop" alert.
/// </summary>
public sealed class ITrackSyncService(
    IServiceScopeFactory scopes,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    TelematicsTokenProtector tokens,
    ILogger<ITrackSyncService> logger) : BackgroundService
{
    public const string HttpClientName = "itrack";
    public const string Provider = "iTrack";
    private const string DefaultBaseUrl = "https://share.m.itrack.hu/api/v1.1/";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Shared by the 15-s sync loop and "Proveri" on /vehicles/itrack (requests): thread-safe.
    private readonly ConcurrentDictionary<string, string> sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<long, long> lastFixMicros = [];
    private readonly Dictionary<long, (string Key, string? Address)> addresses = [];
    private readonly Dictionary<Guid, (DateTimeOffset At, decimal Liters)> lastFuelSamples = [];
    private readonly Dictionary<long, DateTimeOffset> lastDiagnostics = [];
    private readonly Dictionary<long, (double Lat, double Lon, DateTimeOffset At)> lastStored = [];

    private static double Meters(double lat1, double lon1, double lat2, double lon2)
    {
        static double Rad(double d) => d * Math.PI / 180;
        var a = Math.Pow(Math.Sin(Rad(lat2 - lat1) / 2), 2) + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Pow(Math.Sin(Rad(lon2 - lon1) / 2), 2);
        return 6_371_000 * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
    private readonly SemaphoreSlim gate = new(1, 1);

    public sealed record Measure(string Name, string Value, DateTimeOffset? At);

    public sealed record LinkCheck(bool Ok, int Vehicles, IReadOnlyList<string> Names, string? Error);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled)
        {
            logger.LogInformation("iTrack sync off here (Telematics:ITrack:Enabled=false, or not running in the Docker container).");
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(5, configuration.GetValue("Telematics:ITrack:IntervalSeconds", 15d)));
        await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); // let the app start first
        while (!stoppingToken.IsCancellationRequested)
        {
            await SyncAllAsync(stoppingToken);
            await Task.Delay(interval, stoppingToken);
        }
    }

    /// <summary>
    /// One API reads the links: the one in Docker. A Visual Studio / dotnet run next to it would
    /// read every link twice and encrypt the old plain tokens with its own keys, which the Docker
    /// API cannot read. Telematics:ITrack:Enabled=true turns it on elsewhere.
    /// </summary>
    public bool Enabled => configuration.GetValue("Telematics:ITrack:Enabled",
        string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads every active link once (also right after a link is added); nothing where the sync is off.</summary>
    public async Task SyncAllAsync(CancellationToken ct)
    {
        if (!Enabled)
        {
            return;
        }

        await gate.WaitAsync(ct);
        try
        {
            List<TelematicsLink> links;
            await using (var scope = scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
                links = await db.TelematicsLinks.AsNoTracking().Where(x => x.IsActive && x.Provider == Provider).ToListAsync(ct);
            }

            foreach (var link in links)
            {
                if (tokens.Reveal(link.Token) is not { } token)
                {
                    // Encrypted by another API's keys (a development run next to Docker): that one reads it.
                    logger.LogWarning("iTrack link {LinkId}: the token was encrypted by another server's keys; skipped here.", link.Id);
                    continue;
                }

                string? error = null;
                var count = 0;
                try
                {
                    count = await SyncLinkAsync(link, token, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "iTrack link {LinkId} failed.", link.Id);
                    error = ex.Message;
                }

                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
                var stored = await db.TelematicsLinks.SingleOrDefaultAsync(x => x.Id == link.Id, ct);
                if (stored is null) continue;
                stored.LastSyncAt = DateTimeOffset.UtcNow;
                stored.LastError = error;
                if (!TelematicsTokenProtector.IsProtected(stored.Token))
                {
                    // A link saved before 2026-12-06: encrypted now.
                    stored.Token = tokens.Protect(token);
                    stored.TokenHash = TelematicsTokenProtector.Hash(token);
                    stored.TokenTail = TelematicsTokenProtector.Tail(token);
                }

                if (error is null) stored.VehicleCount = count;
                await db.SaveChangesAsync(ct);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Signs in with the token and lists the shared vehicles (for the "add link" form).</summary>
    public async Task<LinkCheck> CheckAsync(string token, CancellationToken ct)
    {
        try
        {
            var targets = await SendAsync<List<ITrackTarget>>(token, async (client, cookie) =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "targets?offset=0&limit=500&order=asc");
                request.Headers.Add("Cookie", cookie);
                using var response = await client.SendAsync(request, ct);
                return response.IsSuccessStatusCode
                    ? (HttpStatusCode.OK, await response.Content.ReadFromJsonAsync<List<ITrackTarget>>(ct) ?? [])
                    : (response.StatusCode, null);
            }, ct);
            return new LinkCheck(true, targets.Count, targets.Select(x => x.Name ?? "").Where(x => x.Length > 0).ToList(), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new LinkCheck(false, 0, [], ex.Message);
        }
    }

    /// <summary>The token of a share link ("...tracking?t=TOKEN&amp;l=sr") or the token itself.</summary>
    public static string? TokenFromLink(string? link)
    {
        var value = link?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
            value = query.TryGetValue("t", out var token) ? token.ToString() : null;
        }

        return value is { Length: >= 20 and <= 512 } && value.All(char.IsLetterOrDigit) ? value : null;
    }

    private async Task<int> SyncLinkAsync(TelematicsLink link, string token, CancellationToken ct)
    {
        // Ask for the path driven since the last stored fix, so no point between two polls is lost.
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
                Content = JsonContent.Create(targets.Select(x => new
                {
                    targetId = x.Id,
                    fromTimeMicros = lastFixMicros.TryGetValue(x.Id, out var from) ? from : -1,
                    asynchronous = false
                }))
            };
            positionsRequest.Headers.Add("Cookie", cookie);
            using var positionsResponse = await client.SendAsync(positionsRequest, ct);
            if (!positionsResponse.IsSuccessStatusCode) return (positionsResponse.StatusCode, null);
            return (HttpStatusCode.OK, await positionsResponse.Content.ReadFromJsonAsync<List<ITrackPosition>>(ct) ?? []);
        }, ct);

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
        var telemetry = scope.ServiceProvider.GetRequiredService<IGpsTelemetryService>();
        var geocoder = scope.ServiceProvider.GetRequiredService<IGeocodingService>();
        var vehicles = await db.Vehicles.Where(x => x.CompanyId == link.CompanyId).ToListAsync(ct);
        var count = 0;

        foreach (var item in positions)
        {
            if (item.Target is not { } target || string.IsNullOrWhiteSpace(target.Name)) continue;
            count++;

            var vehicle = await MatchOrCreateVehicleAsync(db, vehicles, link.CompanyId, target, ct);
            var driverName = DriverNameFrom(target.Description);
            if (driverName is not null)
            {
                await PutDriverOnVehicleAsync(db, link.CompanyId, vehicle, driverName, ct);
            }

            // The sensors of the current position and of every point of the path since the last
            // poll: per sensor the newest reading (iTrack may send newer ones on path points).
            var measures = (item.TrackedPath ?? []).Append(item.CurrentPosition).OfType<ITrackFix>()
                .SelectMany(fix => fix.Measures ?? [])
                .Where(x => !string.IsNullOrWhiteSpace(x.Name))
                .GroupBy(x => PlainText(x.Name)!)
                .Select(g => g.OrderByDescending(x => x.TimestampMicros).First())
                .Select(x => new Measure(PlainText(x.Name)!, PlainText(x.Value) ?? "", x.TimestampMicros > 0 ? FromMicros(x.TimestampMicros) : null))
                .ToList();
            LogDiagnostics(target, item);
            await SaveStateAsync(db, geocoder, link, vehicle, target, driverName, item.CurrentPosition, measures, ct);
            await StorePathAsync(db, telemetry, link.CompanyId, vehicle, target.Id, item, ct);
        }

        return count;
    }

    private async Task<Vehicle> MatchOrCreateVehicleAsync(ProMapCargoDbContext db, List<Vehicle> vehicles, Guid companyId, ITrackTarget target, CancellationToken ct)
    {
        var key = PlateKey(target.Name);
        var vehicle = vehicles.FirstOrDefault(x => PlateKey(x.Registration) == key);
        if (vehicle is not null) return vehicle;

        vehicle = new Vehicle
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Registration = target.Name!.Trim().ToUpperInvariant(),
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
            Notes = $"Dodato iz iTrack linka. {target.Description}".Trim(),
        };
        db.Vehicles.Add(vehicle);
        vehicles.Add(vehicle);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("iTrack: vehicle {Registration} created.", vehicle.Registration);
        return vehicle;
    }

    /// <summary>
    /// The link names who drives the vehicle: that driver profile (created when missing) is on
    /// the vehicle, and whoever had the vehicle before is taken off it.
    /// </summary>
    private async Task PutDriverOnVehicleAsync(ProMapCargoDbContext db, Guid companyId, Vehicle vehicle, string driverName, CancellationToken ct)
    {
        var key = NameKey(driverName);
        var drivers = await db.Drivers.Where(x => x.CompanyId == companyId).ToListAsync(ct);
        // Same person when the names match, or one holds every word of the other
        // ("Rados Rajcic" = "Rados Rale Rajcic").
        var driver = drivers.FirstOrDefault(x => NameKey(x.FullName) == key)
                     ?? drivers.FirstOrDefault(x => SameWords(NameKey(x.FullName), key));
        // A name the company does not know, on a vehicle a dispatcher already gave a driver:
        // the dispatcher's choice stays (no second profile of the same driver under the
        // name typed into iTrack).
        if (driver is null && vehicle.CurrentDriverId is Guid assigned && drivers.FirstOrDefault(x => x.Id == assigned) is { } current)
        {
            driver = current;
        }

        if (driver is null)
        {
            driver = new Driver
            {
                Id = Guid.NewGuid(),
                CompanyId = companyId,
                FullName = driverName,
                Status = DriverStatus.Active,
                Notes = "Dodat iz iTrack linka.",
            };
            db.Drivers.Add(driver);
            drivers.Add(driver);
            logger.LogInformation("iTrack: driver {Driver} created.", driverName);
        }

        if (vehicle.CurrentDriverId != driver.Id || driver.CurrentVehicleId != vehicle.Id)
        {
            foreach (var previous in drivers.Where(x => x.Id != driver.Id && x.CurrentVehicleId == vehicle.Id))
            {
                previous.CurrentVehicleId = null;
            }

            foreach (var other in await db.Vehicles.Where(x => x.CompanyId == companyId && x.Id != vehicle.Id && x.CurrentDriverId == driver.Id).ToListAsync(ct))
            {
                other.CurrentDriverId = null;
            }

            vehicle.CurrentDriverId = driver.Id;
            driver.CurrentVehicleId = vehicle.Id;
            logger.LogInformation("iTrack: driver {Driver} put on {Registration}.", driver.FullName, vehicle.Registration);
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task SaveStateAsync(ProMapCargoDbContext db, IGeocodingService geocoder, TelematicsLink link, Vehicle vehicle, ITrackTarget target,
        string? driverName, ITrackFix? fix, List<Measure> measures, CancellationToken ct)
    {
        var state = await db.VehicleTelematics.SingleOrDefaultAsync(x => x.VehicleId == vehicle.Id, ct);
        if (state is null)
        {
            state = new VehicleTelematics { VehicleId = vehicle.Id };
            db.VehicleTelematics.Add(state);
        }

        state.CompanyId = link.CompanyId;
        state.LinkId = link.Id;
        state.ExternalId = target.Id;
        state.ExternalName = target.Name!.Trim();
        state.Description = Clean(target.Description);
        state.DriverName = driverName;
        if (fix is { Latitude: not null, Longitude: not null })
        {
            state.FixAt = FromMicros(fix.TimeMicros);
            state.Latitude = fix.Latitude;
            state.Longitude = fix.Longitude;
            state.SpeedKmh = fix.Speed;
            state.Bearing = ParseBearing(fix.Direction);
            state.Address = Clean(fix.Poi) ?? Clean(fix.GeocodedAddress) ?? await AddressAsync(geocoder, target.Id, fix.Latitude.Value, fix.Longitude.Value, ct);
        }

        // The sensors are named per device: fuel, odometer, battery and engine temperature by name.
        state.OdometerKm = Number(measures, @"index\s*km|odometar|odometer|kilometra") ?? state.OdometerKm;
        state.BatteryVoltage = Number(measures, @"napon\s*akumulatora|battery|akumulator") ?? state.BatteryVoltage;
        state.Fuel1Liters = Number(measures, @"nivo\s*goriva\s*1|fuel\s*level\s*1|tank\s*1") ?? state.Fuel1Liters;
        state.Fuel2Liters = Number(measures, @"nivo\s*goriva\s*2|fuel\s*level\s*2|tank\s*2") ?? state.Fuel2Liters;
        state.FuelTotalLiters = Number(measures, @"total\s*nivo\s*goriva|ukupn\w*\s*nivo\s*goriva|total\s*fuel\s*level|fuel\s*level\s*total") ?? state.FuelTotalLiters;
        state.EngineTemperatureC = Number(measures, @"temperatura\s*motora|engine\s*temp|coolant") ?? state.EngineTemperatureC;
        state.MeasuresJson = measures.Count > 0 ? JsonSerializer.Serialize(measures, JsonOptions) : state.MeasuresJson;
        state.UpdatedAt = DateTimeOffset.UtcNow;

        // The FMS odometer is the vehicle's current mileage.
        if (state.OdometerKm is decimal odometer && odometer > 0)
        {
            vehicle.OdometerKm = (int)Math.Round(odometer);
        }

        await StoreFuelAsync(db, link.CompanyId, vehicle, state, measures, ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// A fuel sample every 5 minutes, or sooner when the level changed by 3 L (a fill-up or a
    /// drop is then seen in detail); while the vehicle stands, the last 2 hours are checked for
    /// fuel gone (one alert per vehicle in 6 hours).
    /// </summary>
    private async Task StoreFuelAsync(ProMapCargoDbContext db, Guid companyId, Vehicle vehicle, VehicleTelematics state, List<Measure> measures, CancellationToken ct)
    {
        var liters = state.FuelTotalLiters ?? (state.Fuel1Liters is { } one ? one + (state.Fuel2Liters ?? 0) : null);
        if (liters is not { } level || level <= 0)
        {
            return;
        }

        // The time of the tank reading itself: with the ignition off the device still sends its
        // position but no sensors, and the last reading must not be stored again as a new one.
        var now = measures.Where(x => x.At is not null && Regex.IsMatch(x.Name, "goriv|fuel|tank", RegexOptions.IgnoreCase))
            .Select(x => x.At!.Value).DefaultIfEmpty(DateTimeOffset.UtcNow).Max();
        if (!lastFuelSamples.TryGetValue(vehicle.Id, out var last))
        {
            var stored = await db.VehicleFuelSamples.Where(x => x.VehicleId == vehicle.Id).OrderByDescending(x => x.At)
                .Select(x => new { x.At, x.FuelLiters }).FirstOrDefaultAsync(ct);
            last = stored is { FuelLiters: { } l } ? (stored.At, l) : (DateTimeOffset.MinValue, 0m);
        }

        // No newer reading, or a small change soon after the last sample.
        if (now <= last.At || now - last.At < TimeSpan.FromMinutes(5) && Math.Abs(level - last.Liters) < 3m)
        {
            return;
        }

        db.VehicleFuelSamples.Add(new VehicleFuelSample
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            VehicleId = vehicle.Id,
            At = now,
            FuelLiters = level,
            OdometerKm = state.OdometerKm,
            SpeedKmh = state.SpeedKmh,
        });
        lastFuelSamples[vehicle.Id] = (now, level);

        if (state.SpeedKmh is not < 3)
        {
            return;
        }

        var since = now.AddHours(-2);
        var recent = await db.VehicleFuelSamples.Where(x => x.VehicleId == vehicle.Id && x.At >= since)
            .Select(x => new FuelPoint(x.At, x.FuelLiters, x.OdometerKm, x.SpeedKmh)).ToListAsync(ct);
        recent.Add(new FuelPoint(now, level, state.OdometerKm, state.SpeedKmh));
        if (FuelAnalysis.Analyze(recent).Drops.LastOrDefault() is not { } drop || drop.At < now.AddMinutes(-30))
        {
            return;
        }

        var quiet = now.AddHours(-6);
        if (await db.OperationalAlerts.AnyAsync(x => x.VehicleId == vehicle.Id && x.Type == "FuelDrop" && x.CreatedAt >= quiet, ct))
        {
            return;
        }

        db.OperationalAlerts.Add(new OperationalAlert
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            Type = "FuelDrop",
            Severity = "Critical",
            Status = "Open",
            VehicleId = vehicle.Id,
            DriverId = vehicle.CurrentDriverId,
            Message = $"{vehicle.Registration}: nivo goriva pao za {drop.Liters:0} L dok vozilo stoji ({state.Address ?? "nepoznata lokacija"}).",
            CreatedAt = DateTimeOffset.UtcNow,
            Source = "Telematics",
            MetadataJson = JsonSerializer.Serialize(new { liters = drop.Liters, level, odometerKm = state.OdometerKm }),
        });
        logger.LogWarning("iTrack: fuel drop of {Liters} L on {Registration}.", drop.Liters, vehicle.Registration);
    }

    // Once an hour per vehicle: what iTrack sent (fixes, newest sensor time on the current
    // position and on the path), to see in the log whether the device still reports its sensors.
    private void LogDiagnostics(ITrackTarget target, ITrackPosition item)
    {
        var now = DateTimeOffset.UtcNow;
        if (lastDiagnostics.TryGetValue(target.Id, out var at) && now - at < TimeSpan.FromHours(1)) return;
        lastDiagnostics[target.Id] = now;

        static string Newest(IEnumerable<ITrackMeasure>? measures)
            => measures?.Where(x => x.TimestampMicros > 0).Select(x => x.TimestampMicros).DefaultIfEmpty().Max() is > 0 and var micros
                ? FromMicros(micros).ToString("u")
                : "-";
        var path = item.TrackedPath ?? [];
        logger.LogInformation(
            "iTrack {Target}: fix {FixAt}, path points {Points} ({PathWithMeasures} with sensors), sensors on the current position {Current} (newest {CurrentAt}), newest on the path {PathAt}.",
            target.Name,
            item.CurrentPosition is { } fix ? FromMicros(fix.TimeMicros).ToString("u") : "-",
            path.Count,
            path.Count(x => x.Measures is { Count: > 0 }),
            item.CurrentPosition?.Measures?.Count ?? 0,
            Newest(item.CurrentPosition?.Measures),
            Newest(path.SelectMany(x => x.Measures ?? [])));
    }

    private async Task StorePathAsync(ProMapCargoDbContext db, IGpsTelemetryService telemetry, Guid companyId, Vehicle vehicle, long targetId, ITrackPosition item, CancellationToken ct)
    {
        if (!lastFixMicros.TryGetValue(targetId, out var last))
        {
            // After a restart: the newest tracking fix already stored for this vehicle.
            var stored = await db.VehiclePositionEvents.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.VehicleId == vehicle.Id && x.Source == PositionSource.Telematics)
                .MaxAsync(x => (DateTimeOffset?)x.Timestamp, ct);
            last = stored is null ? 0 : stored.Value.ToUnixTimeMilliseconds() * 1000;
        }

        // The path driven since the last poll, then the current position; each new point once.
        var points = (item.TrackedPath ?? []).Append(item.CurrentPosition)
            .OfType<ITrackFix>()
            .Where(x => x.Latitude is not null && x.Longitude is not null && x.TimeMicros / 1000 > last / 1000)
            .DistinctBy(x => x.TimeMicros / 1000)
            .OrderBy(x => x.TimeMicros)
            .ToList();
        lastFixMicros[targetId] = last;
        if (points.Count == 0) return;

        var tripId = vehicle.CurrentTripId is Guid currentTripId && await db.Trips.AnyAsync(x => x.Id == currentTripId && x.Status == TripStatus.Active, ct)
            ? currentTripId
            : (Guid?)null;
        foreach (var point in points)
        {
            // A parked truck's device still reports every minute or so: while it stands on the
            // same spot (under 3 km/h, within 30 m) one point in 10 minutes is enough.
            var pointAt = FromMicros(point.TimeMicros);
            if (lastStored.TryGetValue(targetId, out var previous) && point.Speed is null or < 3 &&
                pointAt - previous.At < TimeSpan.FromMinutes(10) &&
                Meters(previous.Lat, previous.Lon, point.Latitude!.Value, point.Longitude!.Value) < 30)
            {
                continue;
            }

            lastStored[targetId] = (point.Latitude!.Value, point.Longitude!.Value, pointAt);
            await telemetry.RecordTelematicsAsync(companyId, new GpsPositionRequest(
                vehicle.Id, tripId, point.Latitude!.Value, point.Longitude!.Value, null, point.Speed, ParseBearing(point.Direction), FromMicros(point.TimeMicros)), ct);
        }

        lastFixMicros[targetId] = points[^1].TimeMicros;
    }

    /// <summary>
    /// The share link does not send the address. The street is the road OSRM snaps the point to
    /// (within 100 m), the settlement comes from our offline place index; once per spot.
    /// </summary>
    private async Task<string?> AddressAsync(IGeocodingService geocoder, long targetId, double lat, double lon, CancellationToken ct)
    {
        var key = string.Create(CultureInfo.InvariantCulture, $"{lat:F4},{lon:F4}");
        if (addresses.TryGetValue(targetId, out var cached) && cached.Key == key) return cached.Address;

        // The address is extra: when the place index cannot be loaded (e.g. out of memory)
        // the positions are still stored and the link stays healthy, only without a settlement.
        string? indexStreet = null, place = null;
        try
        {
            (indexStreet, place) = await geocoder.ReverseAsync(lat, lon, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("iTrack: address lookup unavailable ({Error}).", ex.Message);
        }

        var street = await OsrmStreetAsync(lat, lon, ct) ?? indexStreet;
        var address = string.Join(", ", new[] { street, place }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct());
        addresses[targetId] = (key, address.Length > 0 ? address : null);
        return addresses[targetId].Address;
    }

    private async Task<string?> OsrmStreetAsync(double lat, double lon, CancellationToken ct)
    {
        var baseUrl = configuration["Routing:OsrmBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) return null;
        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            var url = string.Create(CultureInfo.InvariantCulture, $"{baseUrl.TrimEnd('/')}/nearest/v1/driving/{lon},{lat}?number=1");
            using var response = await client.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var waypoint = json.RootElement.GetProperty("waypoints")[0];
            var name = waypoint.GetProperty("name").GetString();
            return !string.IsNullOrWhiteSpace(name) && waypoint.GetProperty("distance").GetDouble() <= 100
                ? ProMapCargo.OfflineRouting.TextNormalizer.ToSerbianLatin(name)
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or IndexOutOfRangeException or TaskCanceledException)
        {
            return null;
        }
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

            sessions.TryRemove(token, out _);
        }

        throw new HttpRequestException("iTrack link nije važeći ili je istekao.");
    }

    private static async Task<string> SignInAsync(HttpClient client, string token, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent([new("username", "_token_"), new("password", token)]);
        using var response = await client.PostAsync("login", content, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                ? "iTrack link nije važeći ili je istekao."
                : $"iTrack prijava nije uspela ({(int)response.StatusCode}).");
        }

        var cookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [];
        var session = cookies.Select(x => x.Split(';', 2)[0]).Where(x => x.Contains('=')).ToList();
        return session.Count > 0 ? string.Join("; ", session) : throw new HttpRequestException("iTrack nije vratio sesiju.");
    }

    /// <summary>"/AB490PZ, Rados Rajcic - Programer" → "Rados Rajcic" (between the comma and the dash).</summary>
    public static string? DriverNameFrom(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        var comma = description.IndexOf(',');
        var name = comma >= 0 ? description[(comma + 1)..] : description;
        name = name.Split(" - ", 2)[0].Trim().TrimStart('/').Trim();
        // A name has at least two words and no digits; a lone plate ("/AB490PZ") is not one.
        return name.Length >= 3 && name.Contains(' ') && !name.Any(char.IsDigit) ? name : null;
    }

    /// <summary>"PŽ 047-BV", "PZ047BV" and "pž-047-bv" are the same plate.</summary>
    public static string PlateKey(string? value) => new(Fold(value).Where(char.IsLetterOrDigit).ToArray());

    private static bool SameWords(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return false;
        var shorter = a.Length <= b.Length ? a : b;
        var longer = ReferenceEquals(shorter, a) ? b : a;
        var words = longer.Split(' ');
        var needed = shorter.Split(' ');
        return needed.Length >= 2 && needed.All(word => words.Contains(word));
    }
    private static string NameKey(string? value) =>
        string.Join(' ', new string(Fold(value).Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Upper case, without diacritics ("Rajčić" = "RAJCIC").</summary>
    private static string Fold(string? value)
    {
        var builder = new StringBuilder();
        foreach (var ch in (value ?? "").Replace("Đ", "D").Replace("đ", "d").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) builder.Append(char.ToUpperInvariant(ch));
        }

        return builder.ToString();
    }

    /// <summary>"1,038,981.72" or "22.86 V" → the number (iTrack writes thousands with a comma).</summary>
    private static decimal? Number(List<Measure> measures, string namePattern)
    {
        var measure = measures.FirstOrDefault(x => Regex.IsMatch(x.Name, namePattern, RegexOptions.IgnoreCase));
        var match = measure is null ? null : Regex.Match(measure.Value, @"-?\d[\d,]*(\.\d+)?");
        return match is { Success: true } && decimal.TryParse(match.Value.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static DateTimeOffset FromMicros(long micros) => DateTimeOffset.FromUnixTimeMilliseconds(micros / 1000);

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>iTrack sends sensor values as small HTML snippets; keep the text only.</summary>
    private static string? PlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var text = WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]*>", " "));
        return Clean(Regex.Replace(text, @"\s+", " "));
    }

    /// <summary>iTrack sends the heading in radians, or the string "NaN" when standing.</summary>
    private static double? ParseBearing(JsonElement direction)
    {
        var value = direction.ValueKind switch
        {
            JsonValueKind.Number => direction.GetDouble(),
            JsonValueKind.String when double.TryParse(direction.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => double.NaN
        };
        // Radians: the iTrack page itself turns them into degrees (value * 180 / PI).
        return double.IsFinite(value) ? (value * 180 / Math.PI % 360 + 360) % 360 : null;
    }

    private sealed record ITrackTarget(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("category")] string? Category);

    private sealed record ITrackMeasure(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("value")] string? Value,
        [property: JsonPropertyName("timestampMicros")] long TimestampMicros);

    private sealed record ITrackFix(
        [property: JsonPropertyName("timeMicros")] long TimeMicros,
        [property: JsonPropertyName("latitude")] double? Latitude,
        [property: JsonPropertyName("longitude")] double? Longitude,
        [property: JsonPropertyName("speed")] double? Speed,
        [property: JsonPropertyName("direction")] JsonElement Direction,
        [property: JsonPropertyName("geocodedAddress")] string? GeocodedAddress,
        [property: JsonPropertyName("poi")] string? Poi,
        [property: JsonPropertyName("measures")] List<ITrackMeasure>? Measures);

    private sealed record ITrackPosition(
        [property: JsonPropertyName("target")] ITrackTarget? Target,
        [property: JsonPropertyName("currentPosition")] ITrackFix? CurrentPosition,
        [property: JsonPropertyName("trackedPath")] List<ITrackFix>? TrackedPath);
}
