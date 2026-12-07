namespace ProMapCargo.Api.Models;

/// <summary>
/// A link the customer opens without signing in to follow one order (W5): /t/{token}.
/// The token is 32 random bytes (base64url); the link expires and can be revoked.
/// </summary>
public sealed class OrderTrackingLink
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid TransportOrderId { get; set; }
    public string Token { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public int Views { get; set; }
    public DateTimeOffset? LastViewedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
}
