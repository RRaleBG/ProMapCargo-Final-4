using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Sent;

namespace ProMapCargo.Api.Services.Rmpd;

/// <summary>
/// The carrier's RMPD notifications without filling forms at the border. Every minute:
/// 1. an order whose stops or route are in Poland gets an RMPD notification filled from the order
///    (and a truck on an active trip that comes within Rmpd:AlertDistanceKm of Poland gets one too);
/// 2. every open notification is completed from its trip, sent to PUESC (RMPD_100, at most 9 days
///    before the start), sent again as an update (RMPD_101) when the truck, trailer or dates change,
///    and RMPD's answer (RMPD_110 number and carrier key, RMPD_500 refusal) is fetched;
/// 3. a truck within that distance of Poland without a registered RMPD number raises an alert.
/// Sending uses the company's PUESC account from /sent; off with Rmpd:Automation:Enabled=false.
/// </summary>
public sealed class RmpdAutomationService(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    SentSecretProtector secrets,
    ILogger<RmpdAutomationService> logger) : BackgroundService
{
    public const string RejectedAlert = "RmpdRejected";
    public const string MissingAlert = "RmpdMissing";

    private static readonly TransportOrderStatus[] ActiveOrders =
    [
        TransportOrderStatus.Planned, TransportOrderStatus.Assigned, TransportOrderStatus.Dispatched, TransportOrderStatus.Loading,
        TransportOrderStatus.Loaded, TransportOrderStatus.InTransit, TransportOrderStatus.AtBorder, TransportOrderStatus.Unloading,
    ];

    /// <summary>Marks (LastResponseType) a notification whose last message was the cancellation, until RMPD answers.</summary>
    private const string CancelSent = "RMPD_104 sent";

    private readonly SemaphoreSlim gate = new(1, 1);

    public bool Enabled => configuration.GetValue("Rmpd:Automation:Enabled", true);

    /// <summary>The "20 km before the border" rule of the company: a business rule, not a legal one.</summary>
    public double AlertDistanceKm => Math.Clamp(configuration.GetValue("Rmpd:AlertDistanceKm", 20d), 1, 200);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled)
        {
            logger.LogInformation("RMPD automation off (Rmpd:Automation:Enabled=false).");
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(30, configuration.GetValue("Rmpd:Automation:IntervalSeconds", 60d)));
        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(null, stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "RMPD automation round failed.");
            }

            await Task.Delay(interval, stoppingToken);
        }
    }

    /// <summary>One round for every company (or just one, from "Proveri i pošalji sada" on /sent).</summary>
    public async Task RunOnceAsync(Guid? onlyCompany, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
            var client = scope.ServiceProvider.GetRequiredService<PuescClient>();

            await DetectAsync(db, onlyCompany, ct);
            await ProcessAsync(db, client, onlyCompany, ct);
            await BorderAlertsAsync(db, onlyCompany, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Cancels a notification from /sent: without an RMPD number only here, with one by RMPD_104.
    /// Returns what happened, in Serbian. Throws PuescException / HttpRequestException when PUESC refuses the call.
    /// </summary>
    public async Task<string> CancelAsync(Guid companyId, Guid id, string reason, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
            var client = scope.ServiceProvider.GetRequiredService<PuescClient>();
            var d = await db.RmpdDeclarations.FirstAsync(x => x.Id == id && x.CompanyId == companyId, ct);
            if (d.Status == RmpdDeclarationStatus.Sent)
            {
                return "Prijava je poslata i čeka odgovor RMPD-a; otkažite je kad odgovor stigne.";
            }

            if (d.RmpdNumber is null)
            {
                SetStatus(d, RmpdDeclarationStatus.Cancelled, "Zatvorena bez slanja: " + Cut(reason, 500));
                await db.SaveChangesAsync(ct);
                return "Prijava je zatvorena; u RMPD ništa nije poslato.";
            }

            var s = await db.SentSettings.FirstOrDefaultAsync(x => x.CompanyId == companyId, ct);
            var key = secrets.Reveal(d.CarrierKey);
            var password = secrets.Reveal(s?.Password);
            if (s is not { Enabled: true } || password is null || string.IsNullOrWhiteSpace(s.Username)
                || string.IsNullOrWhiteSpace(s.SignerFirstName) || string.IsNullOrWhiteSpace(s.SignerLastName) || !SentXmlBuilder.IsCarrierKey(key))
            {
                return "Otkazivanje nije poslato: potrebni su uključeno slanje, PUESC nalog, potpisnik i ključ prevoznika. Otkažite prijavu na PUESC portalu.";
            }

            d.Attempts++;
            var xml = RmpdXmlBuilder.ToXml(RmpdXmlBuilder.Cancel(d.RmpdNumber, key!, reason, RmpdPlanner.DocumentId(d.Id, d.Attempts), s.SignerFirstName, s.SignerLastName));
            d.SysRef = await client.AcceptDocumentAsync(s.UseTestEnvironment, s.Username, password, $"RMPD_104_{d.Id:N}_{d.Attempts}.xml", xml, ct);
            d.LastSentAt = DateTimeOffset.UtcNow;
            d.LastResponseType = CancelSent;
            SetStatus(d, RmpdDeclarationStatus.Sent, "Poslato otkazivanje (RMPD_104), čeka se odgovor RMPD-a.");
            await db.SaveChangesAsync(ct);
            return "Otkazivanje je poslato; status stiže sa odgovorom RMPD-a.";
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Opens a notification for the order (from /sent); the existing one when there is one.</summary>
    public static async Task<RmpdDeclaration> OpenForOrderAsync(ProMapCargoDbContext db, Guid companyId, Guid orderId, bool automatic, CancellationToken ct)
    {
        var existing = await db.RmpdDeclarations.FirstOrDefaultAsync(d => d.CompanyId == companyId && d.TransportOrderId == orderId
            && d.Status != RmpdDeclarationStatus.Cancelled && d.Status != RmpdDeclarationStatus.Completed, ct);
        if (existing is not null)
        {
            return existing;
        }

        var order = await db.TransportOrders.FirstAsync(o => o.CompanyId == companyId && o.Id == orderId, ct);
        var d = await PrefillAsync(db, order, ct);
        d.CreatedAutomatically = automatic;
        d.StatusMessage = automatic
            ? "Otvorena automatski: nalog ide u Poljsku, iz nje ili kroz nju. Dopunite podatke koji nedostaju."
            : "Nova prijava; dopunite podatke koji nedostaju.";
        db.RmpdDeclarations.Add(d);
        await db.SaveChangesAsync(ct);
        return d;
    }

    private static async Task<RmpdDeclaration> PrefillAsync(ProMapCargoDbContext db, TransportOrder order, CancellationToken ct)
    {
        var stops = await db.TransportStops.AsNoTracking().Where(s => s.TransportOrderId == order.Id).ToListAsync(ct);
        var route = await RouteAsync(db, order.Id, ct);
        var settings = await db.SentSettings.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == order.CompanyId, ct);
        var permits = await db.TransportPermits.AsNoTracking().Where(p => p.CompanyId == order.CompanyId && p.IsActive).ToListAsync(ct);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, DisplayFormat.TimeZone).DateTime);
        return RmpdDetector.Prefill(order.CompanyId, order, stops, route, settings?.Country ?? "RS", permits, today);
    }

    private static async Task<IReadOnlyList<(double Lon, double Lat)>?> RouteAsync(ProMapCargoDbContext db, Guid orderId, CancellationToken ct)
    {
        var routeId = await db.Trips.AsNoTracking()
            .Where(t => t.TransportOrderId == orderId && t.Status != TripStatus.Cancelled && t.ActiveRouteId != null)
            .OrderByDescending(t => t.CreatedAt).Select(t => t.ActiveRouteId).FirstOrDefaultAsync(ct);
        if (routeId is null)
        {
            return null;
        }

        var json = await db.TripRoutes.AsNoTracking().Where(r => r.Id == routeId).Select(r => r.GeometryJson).FirstOrDefaultAsync(ct);
        return RmpdDetector.RoutePoints(json);
    }

    private async Task DetectAsync(ProMapCargoDbContext db, Guid? onlyCompany, CancellationToken ct)
    {
        var since = DateTimeOffset.UtcNow.AddDays(-60);
        var orders = await db.TransportOrders.AsNoTracking()
            .Where(o => onlyCompany == null || o.CompanyId == onlyCompany)
            .Where(o => ActiveOrders.Contains(o.Status) && o.UpdatedAt > since)
            .Where(o => !db.RmpdDeclarations.Any(d => d.TransportOrderId == o.Id))
            .OrderByDescending(o => o.UpdatedAt).Take(200)
            .ToListAsync(ct);
        if (orders.Count == 0)
        {
            return;
        }

        var ids = orders.Select(o => o.Id).ToList();
        var stops = (await db.TransportStops.AsNoTracking().Where(s => ids.Contains(s.TransportOrderId)).ToListAsync(ct))
            .ToLookup(s => s.TransportOrderId);
        foreach (var order in orders)
        {
            var orderStops = stops[order.Id].ToList();
            var route = await RouteAsync(db, order.Id, ct);
            if (!RmpdDetector.InvolvesPoland(orderStops, route))
            {
                continue;
            }

            var d = await OpenForOrderAsync(db, order.CompanyId, order.Id, automatic: true, ct);
            logger.LogInformation("RMPD: notification {Id} opened for order {Order} (Poland on the route).", d.Id, order.OrderNumber);
        }
    }

    private async Task ProcessAsync(ProMapCargoDbContext db, PuescClient client, Guid? onlyCompany, CancellationToken ct)
    {
        var open = await db.RmpdDeclarations
            .Where(d => onlyCompany == null || d.CompanyId == onlyCompany)
            .Where(d => d.Status != RmpdDeclarationStatus.Cancelled && d.Status != RmpdDeclarationStatus.Completed)
            .ToListAsync(ct);
        if (open.Count == 0)
        {
            return;
        }

        var companyIds = open.Select(d => d.CompanyId).Distinct().ToList();
        var settings = await db.SentSettings.Where(s => companyIds.Contains(s.CompanyId)).ToDictionaryAsync(s => s.CompanyId, ct);
        var orderIds = open.Select(d => d.TransportOrderId).Distinct().ToList();
        var orders = await db.TransportOrders.Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, ct);
        var trips = await LatestTripsAsync(db, orderIds, ct);
        var vehicles = await VehiclesAsync(db, trips.Values, ct);
        var permitIds = open.Where(d => d.PermitId != null).Select(d => d.PermitId!.Value).Distinct().ToList();
        var permits = await db.TransportPermits.Where(p => permitIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

        foreach (var d in open)
        {
            if (!orders.TryGetValue(d.TransportOrderId, out var order))
            {
                continue;
            }

            settings.TryGetValue(d.CompanyId, out var s);
            trips.TryGetValue(d.TransportOrderId, out var trip);
            Vehicle? truck = trip?.VehicleId is { } vid ? vehicles.GetValueOrDefault(vid) : null;
            Vehicle? trailer = truck?.TrailerId is { } tid ? vehicles.GetValueOrDefault(tid) : null;
            TransportPermit? permit = d.PermitId is { } pid ? permits.GetValueOrDefault(pid) : null;
            var plan = RmpdPlanner.Plan(d, s, secrets.Reveal(d.CarrierKey), order, trip, truck, trailer, permit, DateTimeOffset.UtcNow, DisplayFormat.TimeZone);

            try
            {
                await ApplyAsync(db, client, d, s, plan, order, trip, truck, ct);
            }
            catch (PuescException e)
            {
                Fail(d, plan.Step, Cut($"PUESC ({e.Code}): {e.Message}"));
                logger.LogWarning("RMPD {Id}: PUESC {Code} {Message}", d.Id, e.Code, e.Message);
            }
            catch (HttpRequestException e)
            {
                Fail(d, plan.Step, Cut("PUESC nije dostupan: " + e.Message));
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                if (plan.Step == RmpdStep.Poll)
                {
                    continue;
                }

                // PUESC may have taken it: sending again by itself could register the carriage twice.
                d.LastSentAt = DateTimeOffset.UtcNow;
                SetStatus(d, RmpdDeclarationStatus.Rejected,
                    "PUESC nije odgovorio na vreme. Proverite na portalu da li je prijava primljena: ako jeste, upišite RMPD broj; ako nije, pošaljite ponovo.");
            }

            await db.SaveChangesAsync(ct);
        }
    }

    private async Task ApplyAsync(ProMapCargoDbContext db, PuescClient client, RmpdDeclaration d, SentSettings? s, RmpdPlan plan,
        TransportOrder order, Trip? trip, Vehicle? truck, CancellationToken ct)
    {
        switch (plan.Step)
        {
            case RmpdStep.Nothing when d.RmpdNumber is not null && plan.Hash is not null
                && d.Status is (RmpdDeclarationStatus.NeedsData or RmpdDeclarationStatus.Ready):
                SetStatus(d, RmpdDeclarationStatus.Registered, "Registrovano; podaci su isti kao u RMPD-u.");
                return;

            case RmpdStep.NeedsData:
                SetStatus(d, RmpdDeclarationStatus.NeedsData, Cut("Nedostaje: " + string.Join(", ", plan.Missing) + "."));
                return;

            case RmpdStep.Wait:
                SetStatus(d, RmpdDeclarationStatus.Ready, plan.Note);
                return;

            case RmpdStep.Complete:
                SetStatus(d, RmpdDeclarationStatus.Completed, "Prevoz je završen.");
                return;

            case RmpdStep.Register or RmpdStep.Update:
                var password = secrets.Reveal(s!.Password);
                if (password is null)
                {
                    // Encrypted by another API (other key ring): leave it to the one that can read it.
                    return;
                }

                d.Attempts++;
                var notification = plan.Notification! with { DocumentId = RmpdPlanner.DocumentId(d.Id, d.Attempts) };
                var update = plan.Step == RmpdStep.Update;
                var xml = RmpdXmlBuilder.ToXml(RmpdXmlBuilder.Build(notification, update ? d.RmpdNumber : null, update ? secrets.Reveal(d.CarrierKey) : null));
                var message = update ? "RMPD_101" : "RMPD_100";
                // Set before the call: a failed send of the same data waits for the retry delay.
                d.SentDataHash = plan.Hash;
                d.SysRef = await client.AcceptDocumentAsync(s.UseTestEnvironment, s.Username!, password, $"{message}_{d.Id:N}_{d.Attempts}.xml", xml, ct);
                d.LastSentAt = DateTimeOffset.UtcNow;
                SetStatus(d, RmpdDeclarationStatus.Sent,
                    $"Poslato ({message}{(update ? ", izmena" : "")}{(s.UseTestEnvironment ? ", test okruženje" : "")}), čeka se odgovor RMPD-a.");
                logger.LogInformation("RMPD {Id}: {Message} sent, sysRef {SysRef}.", d.Id, message, d.SysRef);
                return;

            case RmpdStep.Poll when d.SysRef is not null && s is not null:
                var pass = secrets.Reveal(s.Password);
                if (pass is null)
                {
                    return;
                }

                var answers = await client.GetAnswersAsync(s.UseTestEnvironment, s.Username!, pass, d.SysRef, ct);
                if (RmpdAnswers.Interpret(answers) is not { } verdict)
                {
                    return;
                }

                if (verdict.Confirmation is { } confirmation)
                {
                    d.ConfirmationXml = secrets.Protect(confirmation.ToString(System.Xml.Linq.SaveOptions.DisableFormatting));
                }

                if (d.LastResponseType == CancelSent)
                {
                    // The answer to RMPD_104: accepted ends the notification, refused (R26: already started) leaves it registered.
                    d.LastResponseType = verdict.Type;
                    var cancelled = verdict.Status == RmpdDeclarationStatus.Registered;
                    SetStatus(d, cancelled ? RmpdDeclarationStatus.Cancelled : RmpdDeclarationStatus.Registered,
                        Cut(cancelled ? "Prijava je otkazana u RMPD-u." : "Otkazivanje nije prihvaćeno, prijava i dalje važi. " + verdict.Message));
                    return;
                }

                d.LastResponseType = verdict.Type;
                if (verdict.Status == RmpdDeclarationStatus.Registered)
                {
                    if (RmpdXmlBuilder.IsRmpdNumber(verdict.RmpdNumber))
                    {
                        d.RmpdNumber = verdict.RmpdNumber!.ToUpperInvariant();
                    }

                    if (SentXmlBuilder.IsCarrierKey(verdict.CarrierKey))
                    {
                        d.CarrierKey = secrets.Protect(verdict.CarrierKey!);
                    }

                    d.RemoteStatus = verdict.RemoteStatus ?? d.RemoteStatus;
                    d.RegisteredAt ??= DateTimeOffset.UtcNow;
                    SetStatus(d, RmpdDeclarationStatus.Registered, Cut(verdict.Message));
                    return;
                }

                SetStatus(d, RmpdDeclarationStatus.Rejected, Cut(verdict.Message));
                db.OperationalAlerts.Add(Alert(d, RejectedAlert, "Critical", trip, truck,
                    $"RMPD prijava (nalog {order.OrderNumber}): {verdict.Message}"));
                return;
        }
    }

    private async Task BorderAlertsAsync(ProMapCargoDbContext db, Guid? onlyCompany, CancellationToken ct)
    {
        var fresh = DateTimeOffset.UtcNow.AddMinutes(-30);
        var active = await db.Trips
            .Where(t => onlyCompany == null || t.CompanyId == onlyCompany)
            .Where(t => t.Status == TripStatus.Active)
            .ToListAsync(ct);
        var vehicleIds = active.Where(t => t.VehicleId != null).Select(t => t.VehicleId!.Value).Distinct().ToList();
        var links = await db.VehicleTelematics.AsNoTracking()
            .Where(v => vehicleIds.Contains(v.VehicleId) && v.FixAt > fresh && v.Latitude != null && v.Longitude != null)
            .ToDictionaryAsync(v => v.VehicleId, ct);
        foreach (var trip in active)
        {
            // The phone writes the trip's position, iTrack the vehicle's: the newer one counts.
            (double Lat, double Lon, DateTimeOffset At)? position =
                trip.LastGpsAt is { } gps && gps > fresh && trip.CurrentLatitude is { } tripLat && trip.CurrentLongitude is { } tripLon ? (tripLat, tripLon, gps) : null;
            if (trip.VehicleId is { } vehicleId && links.TryGetValue(vehicleId, out var link) && (position is null || link.FixAt > position.Value.At))
            {
                position = (link.Latitude!.Value, link.Longitude!.Value, link.FixAt!.Value);
            }

            if (position is null)
            {
                continue;
            }

            var km = PolandGeo.DistanceKm(position.Value.Lat, position.Value.Lon);
            if (km > AlertDistanceKm)
            {
                continue;
            }

            // The newest one; a cancelled one means the dispatcher decided that none is needed.
            var d = await db.RmpdDeclarations.Where(x => x.TransportOrderId == trip.TransportOrderId)
                .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);
            // Nothing on the order says Poland: the truck may only be passing near the border.
            var unexpected = d is null && km > 0;
            d ??= await OpenForOrderAsync(db, trip.CompanyId, trip.TransportOrderId, automatic: true, ct);
            if (d.RmpdNumber is not null || d.BorderAlertAt is not null
                || d.Status is RmpdDeclarationStatus.Cancelled or RmpdDeclarationStatus.Completed)
            {
                continue;
            }

            var order = await db.TransportOrders.AsNoTracking().FirstAsync(o => o.Id == trip.TransportOrderId, ct);
            var where = km == 0 ? "je u Poljskoj" : $"je {km:0} km od Poljske";
            d.BorderAlertAt = DateTimeOffset.UtcNow;
            db.OperationalAlerts.Add(Alert(d, MissingAlert, unexpected ? "Warning" : "Critical", trip, null,
                $"Vozilo naloga {order.OrderNumber} {where}, a RMPD prijava nije registrovana ({StatusText(d.Status)})."
                + (unexpected ? " Ako ne ulazi u Poljsku, na prijavi izaberite da nije potrebna." : "")));
            await db.SaveChangesAsync(ct);
            logger.LogWarning("RMPD {Id}: truck of order {Order} {Where} without an RMPD number.", d.Id, order.OrderNumber, where);
        }
    }

    public static string StatusText(RmpdDeclarationStatus s) => s switch
    {
        RmpdDeclarationStatus.NeedsData => "nedostaju podaci",
        RmpdDeclarationStatus.Ready => "čeka slanje",
        RmpdDeclarationStatus.Sent => "poslato, čeka odgovor",
        RmpdDeclarationStatus.Registered => "registrovano",
        RmpdDeclarationStatus.Rejected => "odbijeno",
        RmpdDeclarationStatus.Failed => "greška slanja",
        RmpdDeclarationStatus.Cancelled => "otkazano",
        RmpdDeclarationStatus.Completed => "završeno",
        _ => s.ToString(),
    };

    public static async Task<Dictionary<Guid, Trip>> LatestTripsAsync(ProMapCargoDbContext db, IReadOnlyCollection<Guid> orderIds, CancellationToken ct)
        => (await db.Trips.Where(t => orderIds.Contains(t.TransportOrderId) && t.Status != TripStatus.Cancelled).ToListAsync(ct))
            .GroupBy(t => t.TransportOrderId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(t => t.Status == TripStatus.Active).ThenByDescending(t => t.CreatedAt).First());

    /// <summary>Trucks of the trips and their trailers.</summary>
    public static async Task<Dictionary<Guid, Vehicle>> VehiclesAsync(ProMapCargoDbContext db, IEnumerable<Trip> trips, CancellationToken ct)
    {
        var ids = trips.Where(t => t.VehicleId != null).Select(t => t.VehicleId!.Value).Distinct().ToList();
        var trucks = await db.Vehicles.Where(v => ids.Contains(v.Id)).ToListAsync(ct);
        var trailerIds = trucks.Where(v => v.TrailerId != null).Select(v => v.TrailerId!.Value).Except(ids).ToList();
        var trailers = await db.Vehicles.Where(v => trailerIds.Contains(v.Id)).ToListAsync(ct);
        return trucks.Concat(trailers).ToDictionary(v => v.Id);
    }

    private static OperationalAlert Alert(RmpdDeclaration d, string type, string severity, Trip? trip, Vehicle? truck, string message) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = d.CompanyId,
        Type = type,
        Severity = severity,
        Status = "Open",
        TripId = trip?.Id,
        VehicleId = truck?.Id ?? trip?.VehicleId,
        DriverId = trip?.DriverId,
        Message = Cut(message, 1000),
        Source = "RMPD",
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private static void SetStatus(RmpdDeclaration d, RmpdDeclarationStatus status, string? message)
    {
        if (d.Status == status && d.StatusMessage == message)
        {
            return;
        }

        d.Status = status;
        d.StatusMessage = message;
        d.UpdatedAt = DateTimeOffset.UtcNow;
    }

    private static void Fail(RmpdDeclaration d, RmpdStep step, string message)
    {
        if (step == RmpdStep.Poll)
        {
            // Only the answer could not be read; the notification itself is at PUESC.
            SetStatus(d, RmpdDeclarationStatus.Sent, Cut("Poslato; odgovor još nije preuzet. " + message));
            return;
        }

        d.LastSentAt = DateTimeOffset.UtcNow;
        SetStatus(d, RmpdDeclarationStatus.Failed, message);
    }

    private static string Cut(string value, int max = 2000) => value.Length > max ? value[..max] : value;
}
