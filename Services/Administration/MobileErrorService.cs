using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Routing;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Services.Administration;

/// <summary>Errors reported by the phones, kept in the audit log (Action "Mobile.Error").</summary>
public interface IMobileErrorService
{
    Task<int> RecordAsync(IReadOnlyList<MobileErrorReport> reports, string? ipAddress, CancellationToken ct);
}

public sealed class MobileErrorService(ProMapCargoDbContext db, ICurrentUserContext current) : IMobileErrorService
{
    public const string AuditAction = "Mobile.Error";
    private const int MaxReportsPerRequest = 50;

    public async Task<int> RecordAsync(IReadOnlyList<MobileErrorReport> reports, string? ipAddress, CancellationToken ct)
    {
        if (reports is not { Count: > 0 })
        {
            throw new ValidationException("Nema izveštaja.");
        }

        foreach (var report in reports.Take(MaxReportsPerRequest))
        {
            var clean = report with
            {
                DeviceId = Cut(report.DeviceId, 80) ?? "nepoznat",
                Device = Cut(report.Device, 120),
                OsVersion = Cut(report.OsVersion, 40),
                AppVersion = Cut(report.AppVersion, 40),
                Kind = Cut(report.Kind, 20) ?? "error",
                Screen = Cut(report.Screen, 120),
                Message = Cut(report.Message, 1000) ?? "(bez poruke)",
                Details = Cut(report.Details, 8000),
            };

            db.AuditLogs.Add(new AuditLog
            {
                Id = Guid.NewGuid(),
                CompanyId = current.CompanyId ?? Guid.Empty,
                UserId = current.UserId,
                CreatedAt = clean.OccurredAt is { } at && at < DateTimeOffset.UtcNow.AddMinutes(5) ? at : DateTimeOffset.UtcNow,
                Action = AuditAction,
                EntityType = "MobileDevice",
                EntityId = clean.DeviceId!,
                NewValueJson = JsonSerializer.Serialize(clean),
                IpAddress = ipAddress,
                Source = "Mobile",
            });
        }

        await db.SaveChangesAsync(ct);
        return Math.Min(reports.Count, MaxReportsPerRequest);
    }

    private static string? Cut(string? value, int max)
        => string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value.Trim() : value[..max];
}

/// <summary>One error from a phone.</summary>
public sealed record MobileErrorReport(
    string? DeviceId,
    string? Device,
    string? OsVersion,
    string? AppVersion,
    string? Kind,
    string? Screen,
    string? Message,
    string? Details,
    DateTimeOffset? OccurredAt);
