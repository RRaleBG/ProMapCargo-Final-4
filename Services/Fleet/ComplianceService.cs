using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Fleet;

/// <summary>Changes on /compliance: documents, service / repair / fault log, trailer changes (reads: ComplianceQueries).</summary>
public interface IComplianceService
{
    Task<Guid> AddDocumentAsync(Guid vehicleId, DocumentForm form, CancellationToken ct);

    Task<Guid> UpdateDocumentAsync(Guid vehicleId, Guid documentId, DocumentForm form, CancellationToken ct);

    Task<Guid> AddLogAsync(Guid vehicleId, LogEntryRequest request, string? createdByName, CancellationToken ct);

    Task<Guid> UpdateLogAsync(Guid vehicleId, Guid entryId, LogEntryRequest request, CancellationToken ct);

    Task<Guid> ResolveAsync(Guid entryId, CancellationToken ct);

    Task ChangeTrailerAsync(Guid vehicleId, TrailerRequest request, CancellationToken ct);
}

public sealed class ComplianceService(ProMapCargoDbContext db, ICurrentUserContext current, AuditWriter audit, FileStorageService files) : IComplianceService
{
    public async Task<Guid> AddDocumentAsync(Guid vehicleId, DocumentForm form, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        if (!await db.Vehicles.AnyAsync(x => x.CompanyId == c && x.Id == vehicleId, ct)) throw new NotFoundException("NotFound", "Vozilo nije pronađeno.");
        if (form.DocumentType is null || !ComplianceQueries.DocumentTypes.ContainsKey(form.DocumentType))
            throw new ValidationException("Izaberite tip dokumenta.");
        if (form.ExpiryDate is null)
            throw new ValidationException("Unesite datum važenja dokumenta.");
        if (form.IssueDate is { } issued && issued > form.ExpiryDate)
            throw new ValidationException("Datum izdavanja ne može biti posle datuma važenja.");

        StoredFile? file;
        try
        {
            file = await files.SaveAsync(form.File, c, ct);
        }
        catch (ArgumentException ex) when (ex is not ValidationException)
        {
            throw new ValidationException(ex.Message);
        }

        var document = new ComplianceDocument
        {
            Id = Guid.NewGuid(),
            CompanyId = c,
            VehicleId = vehicleId,
            DocumentType = form.DocumentType,
            Number = Clean(form.Number),
            IssueDate = form.IssueDate,
            ExpiryDate = form.ExpiryDate.Value,
            Issuer = Clean(form.Issuer),
            Note = Clean(form.Note),
            FileId = file?.Id,
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedByUserId = current.UserId,
        };
        db.ComplianceDocuments.Add(document);
        audit.Add("Compliance.Document", nameof(Vehicle), vehicleId, new { document.DocumentType, document.Number, document.ExpiryDate });
        await db.SaveChangesAsync(ct);
        return document.Id;
    }

    public async Task<Guid> UpdateDocumentAsync(Guid vehicleId, Guid documentId, DocumentForm form, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var document = await db.ComplianceDocuments.SingleOrDefaultAsync(
            x => x.CompanyId == c && x.VehicleId == vehicleId && x.Id == documentId, ct)
            ?? throw new NotFoundException("NotFound", "Dokument nije pronađen.");

        if (form.DocumentType is null || !ComplianceQueries.DocumentTypes.ContainsKey(form.DocumentType))
            throw new ValidationException("Izaberite tip dokumenta.");
        if (form.ExpiryDate is null)
            throw new ValidationException("Unesite datum važenja dokumenta.");
        if (form.IssueDate is { } issued && issued > form.ExpiryDate)
            throw new ValidationException("Datum izdavanja ne može biti posle datuma važenja.");

        StoredFile? file;
        try
        {
            file = await files.SaveAsync(form.File, c, ct);
        }
        catch (ArgumentException ex) when (ex is not ValidationException)
        {
            throw new ValidationException(ex.Message);
        }

        var old = new { document.DocumentType, document.Number, document.IssueDate, document.ExpiryDate, document.Issuer, document.Note };
        document.DocumentType = form.DocumentType;
        document.Number = Clean(form.Number);
        document.IssueDate = form.IssueDate;
        document.ExpiryDate = form.ExpiryDate.Value;
        document.Issuer = Clean(form.Issuer);
        document.Note = Clean(form.Note);
        if (file is not null) document.FileId = file.Id;

        audit.Add("Compliance.Document.Update", nameof(Vehicle), vehicleId,
            new { document.DocumentType, document.Number, document.IssueDate, document.ExpiryDate, document.Issuer, document.Note }, old);
        await db.SaveChangesAsync(ct);
        return document.Id;
    }

    public async Task<Guid> AddLogAsync(Guid vehicleId, LogEntryRequest request, string? createdByName, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var vehicle = await db.Vehicles.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == vehicleId, ct);
        if (vehicle is null) throw new NotFoundException("NotFound", "Vozilo nije pronađeno.");
        if (!Enum.TryParse<VehicleLogKind>(request.Kind, true, out var kind) || !Enum.IsDefined(kind))
            throw new ValidationException("Vrsta unosa nije ispravna.");
        if (string.IsNullOrWhiteSpace(request.Title))
            throw new ValidationException("Naslov je obavezan.");
        if (request.Cost is < 0 || request.OdometerKm is < 0)
            throw new ValidationException("Trošak i kilometraža ne mogu biti negativni.");

        // Faults and repairs start open unless reported as done; service and notes are done.
        var open = kind is VehicleLogKind.Fault or VehicleLogKind.Repair && !request.Completed;
        var entry = new VehicleLogEntry
        {
            Id = Guid.NewGuid(),
            CompanyId = c,
            VehicleId = vehicleId,
            Kind = kind,
            Title = request.Title.Trim(),
            Description = Clean(request.Description),
            OccurredAt = request.OccurredAt ?? DateTimeOffset.UtcNow,
            OdometerKm = request.OdometerKm,
            Cost = request.Cost,
            Currency = "EUR",
            Status = open ? VehicleLogStatus.Open : VehicleLogStatus.Completed,
            Severity = kind == VehicleLogKind.Fault ? (request.Severity is "Critical" or "Warning" ? request.Severity : "Warning") : "Info",
            Workshop = Clean(request.Workshop),
            ResolvedAt = open ? null : request.OccurredAt ?? DateTimeOffset.UtcNow,
            CreatedByName = createdByName,
            CreatedByUserId = current.UserId,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.VehicleLogEntries.Add(entry);

        if (request.OdometerKm is { } km && (vehicle.OdometerKm is null || km > vehicle.OdometerKm))
        {
            vehicle.OdometerKm = km;
        }

        // A done service closes the service reminder of the vehicle.
        if (kind is VehicleLogKind.ServiceMinor or VehicleLogKind.ServiceMajor)
        {
            foreach (var reminder in await db.OperationalAlerts.Where(x => x.CompanyId == c && x.VehicleId == vehicleId && x.Type == MaintenanceReminderService.AlertType && x.Status != "Resolved").ToListAsync(ct))
            {
                reminder.Status = "Resolved";
                reminder.ResolvedAt = DateTimeOffset.UtcNow;
            }
        }

        audit.Add($"Compliance.{kind}", nameof(Vehicle), vehicleId, new { entry.Title, entry.Cost, Status = entry.Status.ToString() });
        await db.SaveChangesAsync(ct);
        return entry.Id;
    }

    public async Task<Guid> UpdateLogAsync(Guid vehicleId, Guid entryId, LogEntryRequest request, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var entry = await db.VehicleLogEntries.SingleOrDefaultAsync(
            x => x.CompanyId == c && x.VehicleId == vehicleId && x.Id == entryId, ct)
            ?? throw new NotFoundException("NotFound", "Unos nije pronađen.");
        var vehicle = await db.Vehicles.SingleAsync(x => x.CompanyId == c && x.Id == vehicleId, ct);
        if (!Enum.TryParse<VehicleLogKind>(request.Kind, true, out var kind) || !Enum.IsDefined(kind))
            throw new ValidationException("Vrsta unosa nije ispravna.");
        if (string.IsNullOrWhiteSpace(request.Title))
            throw new ValidationException("Naslov je obavezan.");
        if (request.Cost is < 0 || request.OdometerKm is < 0)
            throw new ValidationException("Trošak i kilometraža ne mogu biti negativni.");

        var old = new { entry.Kind, entry.Title, entry.Description, entry.OccurredAt, entry.OdometerKm, entry.Cost, Status = entry.Status.ToString(), entry.Severity, entry.Workshop };
        var open = kind is VehicleLogKind.Fault or VehicleLogKind.Repair && !request.Completed;
        entry.Kind = kind;
        entry.Title = request.Title.Trim();
        entry.Description = Clean(request.Description);
        entry.OccurredAt = request.OccurredAt ?? DateTimeOffset.UtcNow;
        entry.OdometerKm = request.OdometerKm;
        entry.Cost = request.Cost;
        entry.Status = open ? VehicleLogStatus.Open : VehicleLogStatus.Completed;
        entry.Severity = kind == VehicleLogKind.Fault ? (request.Severity is "Critical" or "Warning" ? request.Severity : "Warning") : "Info";
        entry.Workshop = Clean(request.Workshop);
        entry.ResolvedAt = open ? null : DateTimeOffset.UtcNow;
        if (request.OdometerKm is { } km && (vehicle.OdometerKm is null || km > vehicle.OdometerKm))
            vehicle.OdometerKm = km;

        audit.Add("Compliance.Log.Update", nameof(Vehicle), vehicleId,
            new { entry.Kind, entry.Title, entry.Description, entry.OccurredAt, entry.OdometerKm, entry.Cost, Status = entry.Status.ToString(), entry.Severity, entry.Workshop }, old);
        await db.SaveChangesAsync(ct);
        return entry.Id;
    }

    public async Task<Guid> ResolveAsync(Guid entryId, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var entry = await db.VehicleLogEntries.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == entryId, ct);
        if (entry is null) throw new NotFoundException("NotFound", "Unos nije pronađen.");

        entry.Status = VehicleLogStatus.Completed;
        entry.ResolvedAt = DateTimeOffset.UtcNow;
        audit.Add("Compliance.Resolve", nameof(Vehicle), entry.VehicleId, new { entry.Title });
        await db.SaveChangesAsync(ct);
        return entry.Id;
    }

    public async Task ChangeTrailerAsync(Guid vehicleId, TrailerRequest request, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var vehicle = await db.Vehicles.SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == vehicleId, ct);
        if (vehicle is null) throw new NotFoundException("NotFound", "Vozilo nije pronađeno.");
        if (request.TrailerId is { } trailerId && !await db.Vehicles.AnyAsync(x => x.CompanyId == c && x.Id == trailerId && x.Type == VehicleType.Trailer, ct))
            throw new ValidationException("Izabrana prikolica ne postoji.");
        if (request.TrailerId is { } taken && await db.Vehicles.AnyAsync(x => x.CompanyId == c && x.Id != vehicleId && x.TrailerId == taken, ct))
            throw new ConflictException("Conflict", "Prikolica je već povezana sa drugim vozilom.");

        var old = vehicle.TrailerId;
        vehicle.TrailerId = request.TrailerId;
        db.TrailerAssignments.Add(new TrailerAssignment
        {
            Id = Guid.NewGuid(), CompanyId = c, VehicleId = vehicleId, TrailerId = request.TrailerId,
            AssignedAt = DateTimeOffset.UtcNow, AssignedByUserId = current.UserId,
        });
        audit.Add("Compliance.Trailer", nameof(Vehicle), vehicleId, new { TrailerId = request.TrailerId }, new { TrailerId = old });
        await db.SaveChangesAsync(ct);
        
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

public sealed class DocumentForm
{
    public string? DocumentType { get; set; }
    public string? Number { get; set; }
    public DateOnly? IssueDate { get; set; }
    public DateOnly? ExpiryDate { get; set; }
    public string? Issuer { get; set; }
    public string? Note { get; set; }
    public IFormFile? File { get; set; }
}

public sealed record LogEntryRequest(
    string? Kind,
    string? Title,
    string? Description,
    DateTimeOffset? OccurredAt,
    int? OdometerKm,
    decimal? Cost,
    string? Severity,
    string? Workshop,
    bool Completed);

public sealed record TrailerRequest(Guid? TrailerId);
