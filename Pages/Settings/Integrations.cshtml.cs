using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Integrations;

namespace ProMapCargo.Api.Pages.Settings;

/// <summary>
/// /settings/integrations: API keys and webhook addresses for customers' TMS/ERP. A key and a
/// signing secret are shown once, when made; afterwards only their first characters.
/// Administrators and users with users.manage: a key opens the company's orders to another system.
/// </summary>
public sealed class IntegrationsModel(ProMapCargoDbContext db, ICurrentUserContext current, AuditWriter audit, WebhookService webhooks) : PageModel
{
    public IReadOnlyList<ApiKey> Keys { get; private set; } = [];
    public IReadOnlyList<WebhookEndpoint> Endpoints { get; private set; } = [];
    public IReadOnlyList<WebhookDelivery> Deliveries { get; private set; } = [];
    public IReadOnlyDictionary<Guid, string> Customers { get; private set; } = new Dictionary<Guid, string>();

    /// <summary>The new key or secret, shown once right after it was made.</summary>
    [TempData]
    public string? Revealed { get; set; }

    [TempData]
    public string? RevealedLabel { get; set; }

    private bool Allowed => current.CompanyId is not null && (User.IsInRole("Administrator") || current.Can("users.manage"));

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (!Allowed) return Forbid();
        await LoadAsync(ct);
        return Page();
    }

    public async Task<IActionResult> OnPostKeyAsync(string? name, Guid? customerId, CancellationToken ct)
    {
        if (!Allowed) return Forbid();
        var companyId = current.CompanyId!.Value;
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200)
        {
            TempData["Toast.Error"] = "Unesite naziv ključa (npr. sistem klijenta).";
            return RedirectToPage();
        }

        if (customerId is { } c && !await db.Customers.AnyAsync(x => x.Id == c && x.CompanyId == companyId, ct))
        {
            return NotFound();
        }

        var key = IntegrationRules.NewKey();
        var apiKey = new ApiKey
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            CustomerId = customerId,
            Name = name.Trim(),
            Prefix = IntegrationRules.ShortPrefix(key),
            KeyHash = IntegrationRules.Hash(key),
        };
        db.ApiKeys.Add(apiKey);
        audit.Add("ApiKey.Create", nameof(ApiKey), apiKey.Id, new { apiKey.Name, apiKey.Prefix, apiKey.CustomerId }, null);
        await db.SaveChangesAsync(ct);

        Revealed = key;
        RevealedLabel = $"API ključ „{apiKey.Name}“";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRevokeAsync(Guid id, CancellationToken ct)
    {
        if (!Allowed) return Forbid();
        var key = await db.ApiKeys.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == current.CompanyId, ct);
        if (key is null) return NotFound();

        key.RevokedAt ??= DateTimeOffset.UtcNow;
        audit.Add("ApiKey.Revoke", nameof(ApiKey), key.Id, new { key.Name, key.Prefix }, null);
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = $"Ključ „{key.Name}“ je opozvan; sistem klijenta više ne može da ga koristi.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostEndpointAsync(string? name, string? url, Guid? customerId, CancellationToken ct)
    {
        if (!Allowed) return Forbid();
        var companyId = current.CompanyId!.Value;
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200)
        {
            TempData["Toast.Error"] = "Unesite naziv adrese.";
            return RedirectToPage();
        }

        if (!IntegrationRules.IsAllowedUrl(url, out var error) || url!.Trim().Length > 1000)
        {
            TempData["Toast.Error"] = error.Length > 0 ? error : "Adresa je predugačka.";
            return RedirectToPage();
        }

        if (customerId is { } c && !await db.Customers.AnyAsync(x => x.Id == c && x.CompanyId == companyId, ct))
        {
            return NotFound();
        }

        var secret = IntegrationRules.NewSecret();
        var endpoint = new WebhookEndpoint
        {
            Id = Guid.NewGuid(),
            CompanyId = companyId,
            CustomerId = customerId,
            Name = name.Trim(),
            Url = url.Trim(),
            Secret = webhooks.ProtectSecret(secret),
        };
        db.WebhookEndpoints.Add(endpoint);
        audit.Add("Webhook.Create", nameof(WebhookEndpoint), endpoint.Id, new { endpoint.Name, endpoint.Url, endpoint.CustomerId }, null);
        await db.SaveChangesAsync(ct);

        Revealed = secret;
        RevealedLabel = $"Tajna za potpis adrese „{endpoint.Name}“";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostToggleAsync(Guid id, CancellationToken ct)
    {
        if (!Allowed) return Forbid();
        var endpoint = await db.WebhookEndpoints.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == current.CompanyId, ct);
        if (endpoint is null) return NotFound();

        endpoint.Active = !endpoint.Active;
        audit.Add("Webhook.Toggle", nameof(WebhookEndpoint), endpoint.Id, new { endpoint.Active }, null);
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = endpoint.Active ? $"„{endpoint.Name}“ ponovo prima događaje." : $"„{endpoint.Name}“ je isključena.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteEndpointAsync(Guid id, CancellationToken ct)
    {
        if (!Allowed) return Forbid();
        var endpoint = await db.WebhookEndpoints.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == current.CompanyId, ct);
        if (endpoint is null) return NotFound();

        db.WebhookEndpoints.Remove(endpoint);
        audit.Add("Webhook.Delete", nameof(WebhookEndpoint), endpoint.Id, null, new { endpoint.Name, endpoint.Url });
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = $"Adresa „{endpoint.Name}“ je obrisana.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostPingAsync(Guid id, CancellationToken ct)
    {
        if (!Allowed) return Forbid();
        var endpoint = await db.WebhookEndpoints.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == current.CompanyId, ct);
        if (endpoint is null) return NotFound();

        db.WebhookDeliveries.Add(WebhookService.PingDelivery(endpoint));
        await db.SaveChangesAsync(ct);
        TempData["Toast.Success"] = "Proba je u redu za slanje; ishod se vidi u listi za najviše pola minuta.";
        return RedirectToPage();
    }

    public static string DeliveryLabel(WebhookDeliveryStatus status) => status switch
    {
        WebhookDeliveryStatus.Delivered => "Isporučeno",
        WebhookDeliveryStatus.Failed => "Neuspelo",
        _ => "Čeka",
    };

    private async Task LoadAsync(CancellationToken ct)
    {
        var companyId = current.CompanyId!.Value;
        Keys = await db.ApiKeys.AsNoTracking().Where(x => x.CompanyId == companyId).OrderBy(x => x.RevokedAt != null).ThenByDescending(x => x.CreatedAt).ToListAsync(ct);
        Endpoints = await db.WebhookEndpoints.AsNoTracking().Where(x => x.CompanyId == companyId).OrderBy(x => x.Name).ToListAsync(ct);
        Deliveries = await db.WebhookDeliveries.AsNoTracking().Where(x => x.CompanyId == companyId).OrderByDescending(x => x.CreatedAt).Take(30).ToListAsync(ct);
        Customers = await db.Customers.AsNoTracking().Where(x => x.CompanyId == companyId).OrderBy(x => x.Name).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
    }
}
