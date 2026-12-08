using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Routing;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Services.Administration;

/// <summary>Decisions on change requests (/moderation); nothing is applied to routes or roads.</summary>
public interface IModerationService
{
    Task<object> DecideAsync(Guid id, string status, string? note, string? decidedByName, CancellationToken ct);
}

public sealed class ModerationService(ProMapCargoDbContext db, ICurrentUserContext current, AuditWriter audit) : IModerationService
{
    public async Task<object> DecideAsync(Guid id, string status, string? note, string? decidedByName, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        if (status is not ("approved" or "rejected" or "changes"))
            throw new ValidationException("Odluka mora biti odobreno, odbijeno ili traži izmene.");
        if (status is "rejected" or "changes" && string.IsNullOrWhiteSpace(note))
            throw new ValidationException("Unesite obrazloženje odluke.");

        var item = await db.ModerationRequests.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == id, ct)
                   ?? throw new NotFoundException("NotFound", "Zahtev nije pronađen.");
        if (item.Status != "pending")
            throw new ConflictException("Conflict", "O zahtevu je već odlučeno.");
        if (status == "approved" && item.Risk == "high" && string.IsNullOrWhiteSpace(note))
            throw new ValidationException("Za odobrenje zahteva visokog rizika unesite obrazloženje.");

        item.Status = status;
        item.DecidedAt = DateTimeOffset.UtcNow;
        item.DecidedByUserId = current.UserId;
        item.DecidedByName = decidedByName;
        item.DecisionNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        audit.Add(status switch { "approved" => "Moderation.Approve", "rejected" => "Moderation.Reject", _ => "Moderation.RequestChanges" }, "ModerationRequest", item.Id, new { item.Number, item.Status, item.DecisionNote });
        await db.SaveChangesAsync(ct);
        return new { item.Id, item.Status };
    }
}
