using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Infrastructure.Web;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Sent;

/// <summary>
/// Polish SENT without manual work per vehicle: every minute, for each company with SENT switched
/// on, every open notification is filled from its order's trip (truck, trailer, locators, dates)
/// and sent to PUESC as the carrier's supplement (SENT_202 import / SENT_102 export). A change of
/// truck, trailer, locator or dates sends it again; SENT's answer (SENT_211 confirms, SENT_500
/// refuses) is fetched and a refusal raises an alert on Dispečing. Off with Sent:Automation:Enabled=false.
/// </summary>
public sealed class SentAutomationService(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    SentSecretProtector secrets,
    ILogger<SentAutomationService> logger) : BackgroundService
{
    public const string AlertType = "SentRejected";
    private readonly SemaphoreSlim gate = new(1, 1);

    public bool Enabled => configuration.GetValue("Sent:Automation:Enabled", true);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled)
        {
            logger.LogInformation("SENT automation off (Sent:Automation:Enabled=false).");
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(30, configuration.GetValue("Sent:Automation:IntervalSeconds", 60d)));
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(null, stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "SENT automation round failed.");
            }

            await Task.Delay(interval, stoppingToken);
        }
    }

    /// <summary>One round for every company (or just one, from "Pošalji sada" on /sent).</summary>
    public async Task RunOnceAsync(Guid? onlyCompany, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            using var scope = scopes.CreateScope();

            var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
            var client = scope.ServiceProvider.GetRequiredService<PuescClient>();

            var open = await db.SentDeclarations
                .Where(d => onlyCompany == null || d.CompanyId == onlyCompany)
                .Where(d => d.Status != SentDeclarationStatus.Confirmed && d.Status != SentDeclarationStatus.Rejected
                    || d.UpdatedAt > DateTimeOffset.UtcNow.AddDays(-30))
                .ToListAsync(ct);

            if (open.Count == 0)
            {
                return;
            }

            var companyIds = open.Select(d => d.CompanyId).Distinct().ToList();
            var settings = await db.SentSettings.Where(s => companyIds.Contains(s.CompanyId)).ToDictionaryAsync(s => s.CompanyId, ct);
            var orderIds = open.Select(d => d.TransportOrderId).Distinct().ToList();
            var orders = await db.TransportOrders.Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, ct);
            var trips = (await db.Trips.Where(t => orderIds.Contains(t.TransportOrderId) && t.Status != TripStatus.Cancelled).ToListAsync(ct))
                .GroupBy(t => t.TransportOrderId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(t => t.Status == TripStatus.Active).ThenByDescending(t => t.CreatedAt).First());
            var vehicleIds = trips.Values.Where(t => t.VehicleId != null).Select(t => t.VehicleId!.Value).ToList();
            var vehicles = await db.Vehicles.Where(v => vehicleIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
            var trailerIds = vehicles.Values.Where(v => v.TrailerId != null).Select(v => v.TrailerId!.Value).ToList();
            var trailers = await db.Vehicles.Where(v => trailerIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);

            foreach (var d in open)
            {
                if (!orders.TryGetValue(d.TransportOrderId, out var order))
                {
                    continue;
                }

                settings.TryGetValue(d.CompanyId, out var s);
                trips.TryGetValue(d.TransportOrderId, out var trip);
                Vehicle? truck = trip?.VehicleId is { } vid && vehicles.TryGetValue(vid, out var v) ? v : null;
                Vehicle? trailer = truck?.TrailerId is { } tid && trailers.TryGetValue(tid, out var tr) ? tr : null;
                var plan = SentPlanner.Plan(d, s, secrets.Reveal(d.CarrierKey), order, trip, truck, trailer, DateTimeOffset.UtcNow, DisplayFormat.TimeZone);

                try
                {
                    await ApplyAsync(db, client, d, s, plan, order, trip, truck, ct);
                }
                catch (PuescException e)
                {
                    d.Status = SentDeclarationStatus.Failed;
                    d.StatusMessage = Cut($"PUESC ({e.Code}): {e.Message}");
                    d.LastSentAt = DateTimeOffset.UtcNow;
                    d.UpdatedAt = DateTimeOffset.UtcNow;
                    logger.LogWarning("SENT {SentNumber}: PUESC {Code} {Message}", d.SentNumber, e.Code, e.Message);
                }
                catch (HttpRequestException e)
                {
                    d.Status = SentDeclarationStatus.Failed;
                    d.StatusMessage = Cut("PUESC nije dostupan: " + e.Message);
                    d.LastSentAt = DateTimeOffset.UtcNow;
                    d.UpdatedAt = DateTimeOffset.UtcNow;
                }
                catch (TaskCanceledException) when (!ct.IsCancellationRequested)
                {
                    d.Status = SentDeclarationStatus.Failed;
                    d.StatusMessage = "PUESC nije odgovorio na vreme.";
                    d.LastSentAt = DateTimeOffset.UtcNow;
                    d.UpdatedAt = DateTimeOffset.UtcNow;
                }

                await db.SaveChangesAsync(ct);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task ApplyAsync(ProMapCargoDbContext db, PuescClient client, SentDeclaration d, SentSettings? s, SentPlan plan,
        TransportOrder order, Trip? trip, Vehicle? truck, CancellationToken ct)
    {
        switch (plan.Step)
        {
            case SentStep.NeedsData:
                var text = "Nedostaje: " + string.Join(", ", plan.Missing) + ".";
                if (d.Status != SentDeclarationStatus.NeedsData || d.StatusMessage != text)
                {
                    d.Status = SentDeclarationStatus.NeedsData;
                    d.StatusMessage = Cut(text);
                    d.UpdatedAt = DateTimeOffset.UtcNow;
                }

                return;

            case SentStep.Send:
                var password = secrets.Reveal(s!.Password);
                if (password is null)
                {
                    // Encrypted by another API (other key ring): leave it to the one that can read it.
                    return;
                }

                d.Attempts++;
                var supplement = plan.Supplement! with { DocumentId = SentPlanner.DocumentId(d.Id, d.Attempts) };
                var xml = SentXmlBuilder.ToXml(SentXmlBuilder.Build(supplement));
                var file = $"{SentXmlBuilder.MessageName(d.Kind)}_{d.SentNumber}_{d.Attempts}.xml";
                d.SysRef = await client.AcceptDocumentAsync(s.UseTestEnvironment, s.Username!, password, file, xml, ct);
                d.SentDataHash = plan.Hash;
                d.Status = SentDeclarationStatus.Sent;
                d.StatusMessage = $"Poslato ({SentXmlBuilder.MessageName(d.Kind)}{(s.UseTestEnvironment ? ", test okruženje" : "")}), čeka se odgovor SENT-a.";
                d.LastSentAt = DateTimeOffset.UtcNow;
                d.UpdatedAt = DateTimeOffset.UtcNow;
                logger.LogInformation("SENT {SentNumber}: {Message} sent, sysRef {SysRef}.", d.SentNumber, SentXmlBuilder.MessageName(d.Kind), d.SysRef);
                return;

            case SentStep.Poll when d.SysRef is not null && s is not null:
                var pass = secrets.Reveal(s.Password);
                if (pass is null)
                {
                    return;
                }

                var answers = await client.GetAnswersAsync(s.UseTestEnvironment, s.Username!, pass, d.SysRef, ct);
                if (SentAnswers.Interpret(answers) is not { } verdict)
                {
                    return;
                }

                d.Status = verdict.Status;
                d.LastResponseType = verdict.Type;
                d.StatusMessage = Cut(verdict.Message);
                d.UpdatedAt = DateTimeOffset.UtcNow;
                if (verdict.Status == SentDeclarationStatus.Confirmed)
                {
                    d.ConfirmedAt = DateTimeOffset.UtcNow;
                }
                else
                {
                    db.OperationalAlerts.Add(new OperationalAlert
                    {
                        Id = Guid.NewGuid(),
                        CompanyId = d.CompanyId,
                        Type = AlertType,
                        Severity = "Critical",
                        Status = "Open",
                        TripId = trip?.Id,
                        VehicleId = truck?.Id,
                        DriverId = trip?.DriverId,
                        Message = Cut($"SENT {d.SentNumber} (nalog {order.OrderNumber}): {verdict.Message}", 1000),
                        Source = "SENT",
                        CreatedAt = DateTimeOffset.UtcNow,
                    });
                }

                return;
        }
    }

    private static string Cut(string value, int max = 2000) => value.Length > max ? value[..max] : value;
}
