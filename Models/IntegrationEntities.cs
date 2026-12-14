namespace ProMapCargo.Api.Models;

/// <summary>
/// A key a customer's TMS/ERP uses for the public API (X-Api-Key). Only its SHA-256 hash is kept;
/// the key itself is shown once, when it is made. With CustomerId the key sees only that
/// customer's orders, without it every order of the company.
/// </summary>
public sealed class ApiKey
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? CustomerId { get; set; }
    public string Name { get; set; } = "";

    /// <summary>First characters of the key, to recognise it in the list.</summary>
    public string Prefix { get; set; } = "";
    public string KeyHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastUsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

/// <summary>
/// An address that gets "order.updated" when an order's status, stops or proof of delivery
/// change. Every call is signed with HMAC-SHA256 of the body and the endpoint's secret
/// (X-ProMap-Signature), so the receiver can check it came from us.
/// </summary>
public sealed class WebhookEndpoint
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? CustomerId { get; set; }
    public string Name { get; set; } = "";

    /// <summary>https only; private and local addresses are refused when sending.</summary>
    public string Url { get; set; } = "";

    /// <summary>Signing secret, encrypted with Data Protection.</summary>
    public string Secret { get; set; } = "";
    public bool Active { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum WebhookDeliveryStatus
{
    Pending,
    Delivered,
    /// <summary>Gave up after the last retry.</summary>
    Failed,
}

/// <summary>One event for one endpoint, sent and retried until the receiver answers 2xx.</summary>
public sealed class WebhookDelivery
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid EndpointId { get; set; }
    public Guid? TransportOrderId { get; set; }
    public string Event { get; set; } = "";
    public string PayloadJson { get; set; } = "{}";
    public WebhookDeliveryStatus Status { get; set; } = WebhookDeliveryStatus.Pending;
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; } = DateTimeOffset.UtcNow;
    public int? LastStatusCode { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeliveredAt { get; set; }
}

/// <summary>What webhooks last saw of an order (hash of status, stops, proofs): a change raises an event.</summary>
public sealed class WebhookOrderState
{
    public Guid TransportOrderId { get; set; }
    public Guid CompanyId { get; set; }
    public string Hash { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
