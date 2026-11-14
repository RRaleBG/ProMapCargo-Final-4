using System.Text.Json;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Administration;

/// <summary>Audit trail entry for a change made through a web form (shown on /audit).</summary>
public sealed class AuditWriter(ProMapCargoDbContext db, ICurrentUserContext current, IHttpContextAccessor http)
{
    /// <summary>Adds the entry to the context; it is saved with the change it describes.</summary>
    public void Add(string action, string entityType, Guid entityId, object? newValue = null, object? oldValue = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            CompanyId = current.CompanyId ?? Guid.Empty,
            UserId = current.UserId,
            CreatedAt = DateTimeOffset.UtcNow,
            Action = action,
            EntityType = entityType,
            EntityId = entityId.ToString(),
            OldValueJson = oldValue is null ? null : JsonSerializer.Serialize(oldValue),
            NewValueJson = newValue is null ? null : JsonSerializer.Serialize(newValue),
            IpAddress = http.HttpContext?.Connection.RemoteIpAddress?.ToString(),
            Source = "Web",
        });
    }
}
