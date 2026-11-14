namespace ProMapCargo.Api.Models;

// Audit trail, change requests and stored files.

public sealed class AuditLog
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? UserId { get; set; }
    public DateTimeOffset CreatedAt
    { get; set; } = DateTimeOffset.UtcNow;
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string EntityId { get; set; } = "";
    public string? OldValueJson { get; set; }
    public string? NewValueJson { get; set; }
    public string? IpAddress { get; set; }
    public string Source { get; set; } = "Web";
}

public sealed class ModerationRequest
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string Number { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string Domain { get; set; } = "dispatch";
    public string Risk { get; set; } = "medium";
    public string Status { get; set; } = "pending";
    public string? RequestedByName { get; set; }
    public Guid? RequestedByUserId { get; set; }
    public Guid? VehicleId { get; set; }
    public Guid? TripId { get; set; }
    public string? ImpactSummary { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DecidedAt { get; set; }
    public Guid? DecidedByUserId { get; set; }
    public string? DecidedByName { get; set; }
    public string? DecisionNote { get; set; }
}

// ---- Uploaded files (receipts, scanned documents) ----

public sealed class StoredFile
{
    public Guid Id { get; set; }
    public Guid CompanyId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public string StoragePath { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Guid? CreatedByUserId { get; set; }
}
