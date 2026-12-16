using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Integrations;

/// <summary>
/// Webhooks for customers' systems. Every 30 s: orders of companies with an active webhook or API
/// key are compared with what was seen last (status, stops, proofs); a change sends
/// "order.updated" with the order as the public API shows it to every matching endpoint, signed
/// (X-ProMap-Signature). Failed calls are retried for about a day. Off with Webhooks:Enabled=false.
/// </summary>
public sealed class WebhookService(
    IServiceScopeFactory scopes,
    IHttpClientFactory http,
    IDataProtectionProvider protection,
    IConfiguration configuration,
    ILogger<WebhookService> logger) : BackgroundService
{
    public const string HttpClientName = "webhooks";
    public const string OrderUpdated = "order.updated";
    public const string Ping = "ping";

    private readonly IDataProtector protector = protection.CreateProtector("ProMapCargo.Webhooks.Secret.v1");

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public string ProtectSecret(string secret) => protector.Protect(secret);

    public string? RevealSecret(string stored)
    {
        try
        {
            return protector.Unprotect(stored);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Webhooks:Enabled", true))
        {
            logger.LogInformation("Webhooks off (Webhooks:Enabled=false).");
            return;
        }

        await Task.Delay(TimeSpan.FromSeconds(25), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DetectChangesAsync(stoppingToken);
                await SendDueAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Webhook round failed.");
            }

            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }

    /// <summary>Queues a "ping" to the endpoint (button "Pošalji probu").</summary>
    public static WebhookDelivery PingDelivery(WebhookEndpoint endpoint)
    {
        var id = Guid.NewGuid();
        return new WebhookDelivery
        {
            Id = id,
            CompanyId = endpoint.CompanyId,
            EndpointId = endpoint.Id,
            Event = Ping,
            PayloadJson = Envelope(id, Ping, new { message = "ProMap Cargo webhook proba." }),
        };
    }

    private async Task DetectChangesAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
        var api = scope.ServiceProvider.GetRequiredService<PublicApiService>();

        var endpoints = await db.WebhookEndpoints.AsNoTracking().Where(x => x.Active).ToListAsync(ct);
        var keyCompanies = await db.ApiKeys.AsNoTracking().Where(x => x.RevokedAt == null).Select(x => x.CompanyId).Distinct().ToListAsync(ct);
        var companies = endpoints.Select(x => x.CompanyId).Concat(keyCompanies).Distinct().ToList();
        if (companies.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var recent = now.AddDays(-7);
        var orders = await db.TransportOrders.AsNoTracking()
            .Where(o => companies.Contains(o.CompanyId) && o.Status != TransportOrderStatus.Draft)
            .Where(o => (o.Status != TransportOrderStatus.Closed && o.Status != TransportOrderStatus.Cancelled && o.Status != TransportOrderStatus.Delivered) || o.UpdatedAt > recent)
            .ToListAsync(ct);
        if (orders.Count == 0)
        {
            return;
        }

        var ids = orders.Select(o => o.Id).ToList();
        var stops = (await db.TransportStops.AsNoTracking().Where(s => ids.Contains(s.TransportOrderId))
                .Select(s => new { s.TransportOrderId, s.Sequence, s.Status }).ToListAsync(ct))
            .ToLookup(s => s.TransportOrderId);
        var proofs = (await db.DeliveryConfirmations.AsNoTracking().Where(c => ids.Contains(c.TransportOrderId))
                .Select(c => new { c.TransportOrderId, c.Id }).ToListAsync(ct))
            .ToLookup(c => c.TransportOrderId);
        var states = await db.WebhookOrderStates.Where(s => ids.Contains(s.TransportOrderId)).ToDictionaryAsync(s => s.TransportOrderId, ct);

        foreach (var order in orders)
        {
            var hash = IntegrationRules.OrderHash(order.Status,
                stops[order.Id].Select(s => (s.Sequence, s.Status)),
                proofs[order.Id].Select(p => p.Id));
            states.TryGetValue(order.Id, out var state);
            if (state?.Hash == hash)
            {
                continue;
            }

            // An order seen for the first time is only remembered, unless it is new: turning
            // webhooks on must not send every old order.
            var announce = state is not null || order.CreatedAt > now.AddHours(-1);
            if (state is null)
            {
                state = new WebhookOrderState { TransportOrderId = order.Id, CompanyId = order.CompanyId };
                db.WebhookOrderStates.Add(state);
            }

            state.Hash = hash;
            state.UpdatedAt = now;

            if (!announce)
            {
                continue;
            }

            var targets = endpoints.Where(e => e.CompanyId == order.CompanyId && (e.CustomerId == null || e.CustomerId == order.CustomerId)).ToList();
            if (targets.Count == 0)
            {
                continue;
            }

            var data = await api.ToPublicAsync(order, now, ct);
            foreach (var endpoint in targets)
            {
                var id = Guid.NewGuid();
                db.WebhookDeliveries.Add(new WebhookDelivery
                {
                    Id = id,
                    CompanyId = order.CompanyId,
                    EndpointId = endpoint.Id,
                    TransportOrderId = order.Id,
                    Event = OrderUpdated,
                    PayloadJson = Envelope(id, OrderUpdated, data),
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task SendDueAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
        var now = DateTimeOffset.UtcNow;
        var due = await db.WebhookDeliveries
            .Where(d => d.Status == WebhookDeliveryStatus.Pending && d.NextAttemptAt <= now)
            .OrderBy(d => d.NextAttemptAt)
            .Take(50)
            .ToListAsync(ct);
        if (due.Count == 0)
        {
            return;
        }

        var endpointIds = due.Select(d => d.EndpointId).Distinct().ToList();
        var endpoints = await db.WebhookEndpoints.AsNoTracking().Where(e => endpointIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var client = http.CreateClient(HttpClientName);

        foreach (var delivery in due)
        {
            if (!endpoints.TryGetValue(delivery.EndpointId, out var endpoint) || !endpoint.Active)
            {
                delivery.Status = WebhookDeliveryStatus.Failed;
                delivery.LastError = "Adresa je isključena ili obrisana.";
                continue;
            }

            delivery.Attempts++;
            try
            {
                var secret = RevealSecret(endpoint.Secret) ?? throw new InvalidOperationException("Tajna adrese nije čitljiva na ovom serveru.");
                if (!IntegrationRules.IsAllowedUrl(endpoint.Url, out var urlError))
                {
                    throw new InvalidOperationException(urlError);
                }

                using var request = new HttpRequestMessage(HttpMethod.Post, endpoint.Url)
                {
                    Content = new StringContent(delivery.PayloadJson, Encoding.UTF8, "application/json"),
                };
                request.Headers.Add("X-ProMap-Event", delivery.Event);
                request.Headers.Add("X-ProMap-Delivery", delivery.Id.ToString());
                request.Headers.Add("X-ProMap-Signature", IntegrationRules.Sign(secret, delivery.PayloadJson));

                using var response = await client.SendAsync(request, ct);
                delivery.LastStatusCode = (int)response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    delivery.Status = WebhookDeliveryStatus.Delivered;
                    delivery.DeliveredAt = DateTimeOffset.UtcNow;
                    delivery.LastError = null;
                    continue;
                }

                delivery.LastError = $"HTTP {(int)response.StatusCode}";
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException && !ct.IsCancellationRequested)
            {
                delivery.LastError = e.Message.Length > 900 ? e.Message[..900] : e.Message;
            }

            if (delivery.Attempts >= IntegrationRules.MaxAttempts)
            {
                delivery.Status = WebhookDeliveryStatus.Failed;
            }
            else
            {
                delivery.NextAttemptAt = DateTimeOffset.UtcNow + IntegrationRules.RetryDelay(delivery.Attempts);
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static string Envelope(Guid id, string eventName, object data)
        => JsonSerializer.Serialize(new { id, @event = eventName, createdAt = DateTimeOffset.UtcNow, data }, Json);

    /// <summary>
    /// The handler of the webhook HttpClient: connects only to public addresses, checked on the
    /// resolved IP at connect time (a host name that later resolves to the LAN is refused too),
    /// and never follows redirects.
    /// </summary>
    public static SocketsHttpHandler Handler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        ConnectCallback = async (context, ct) =>
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            var target = addresses.FirstOrDefault(IntegrationRules.IsPublic)
                ?? throw new HttpRequestException("Adresa vodi na lokalnu ili privatnu mrežu.");
            if (addresses.Any(a => !IntegrationRules.IsPublic(a)))
            {
                throw new HttpRequestException("Adresa vodi na lokalnu ili privatnu mrežu.");
            }

            var socket = new Socket(target.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(target, context.DnsEndPoint.Port), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };
}
