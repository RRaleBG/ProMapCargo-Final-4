using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Administration;

/// <summary>Counters of /moderation.</summary>
public sealed record ModerationKpi(int Pending, int HighRisk, int ApprovedMonth, int RejectedMonth, int Today, int AverageMinutes);

/// <summary>One change request with its recorded decision (vehicle and trip by their numbers).</summary>
public sealed record ModerationRow(
    Guid Id,
    string Number,
    string Title,
    string? Description,
    string Domain,
    string Risk,
    string Status,
    string? RequestedByName,
    string? ImpactSummary,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt,
    string? DecidedByName,
    string? DecisionNote,
    string? Vehicle,
    string? Trip)
{
    public bool IsPending => Status == "pending";

    /// <summary>Text the live search matches (number, title, description, vehicle, trip, requester).</summary>
    public string Search => string.Join(' ', new[] { Number, Title, Description, Vehicle, Trip, RequestedByName }.Where(x => !string.IsNullOrWhiteSpace(x)));
}

/// <summary>/moderation: the counters and the newest 500 requests (also the JSON of api/moderation).</summary>
public sealed record ModerationBoard(ModerationKpi Kpi, IReadOnlyList<ModerationRow> Requests)
{
    public int CountOf(string status) => status == "all" ? Requests.Count : Requests.Count(x => x.Status == status);
}

/// <summary>Data of /moderation: change requests with their recorded decisions.</summary>
public sealed class ModerationQueries(ProMapCargoDbContext db, ICurrentUserContext current)
{
    /// <summary>Null when the request has no company context.</summary>
    public async Task<ModerationBoard?> ListAsync(CancellationToken ct)
    {
        if (current.CompanyId is not Guid c) return null;

        var requests = await db.ModerationRequests.AsNoTracking().Where(x => x.CompanyId == c).OrderByDescending(x => x.CreatedAt).Take(500).ToListAsync(ct);
        var vehicles = await db.Vehicles.AsNoTracking().Where(x => x.CompanyId == c).ToDictionaryAsync(x => x.Id, x => x.Registration, ct);
        var trips = await db.Trips.AsNoTracking().Where(x => x.CompanyId == c).ToDictionaryAsync(x => x.Id, x => x.TripNumber, ct);

        var monthStart = new DateTimeOffset(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var decided = requests.Where(x => x.DecidedAt != null).ToList();

        var kpi = new ModerationKpi(
            Pending: requests.Count(x => x.Status == "pending"),
            HighRisk: requests.Count(x => x.Status == "pending" && x.Risk == "high"),
            ApprovedMonth: decided.Count(x => x.Status == "approved" && x.DecidedAt >= monthStart),
            RejectedMonth: decided.Count(x => x.Status == "rejected" && x.DecidedAt >= monthStart),
            Today: requests.Count(x => x.CreatedAt.UtcDateTime.Date == DateTime.UtcNow.Date),
            AverageMinutes: decided.Count == 0 ? 0 : (int)Math.Round(decided.Average(x => (x.DecidedAt!.Value - x.CreatedAt).TotalMinutes)));

        var rows = requests.Select(x => new ModerationRow(
                x.Id, x.Number, x.Title, x.Description, x.Domain, x.Risk, x.Status, x.RequestedByName, x.ImpactSummary,
                x.CreatedAt, x.DecidedAt, x.DecidedByName, x.DecisionNote,
                x.VehicleId is { } v && vehicles.TryGetValue(v, out var registration) ? registration : null,
                x.TripId is { } t && trips.TryGetValue(t, out var number) ? number : null))
            .ToList();

        return new ModerationBoard(kpi, rows);
    }
}
