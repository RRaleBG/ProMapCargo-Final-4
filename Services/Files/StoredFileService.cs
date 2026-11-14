using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Routing;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Services.Files;

/// <summary>Uploaded receipts and documents, only within the user's company.</summary>
public interface IStoredFileService
{
    Task<(StoredFile File, string Path)> FindAsync(Guid id, CancellationToken ct);
}

public sealed class StoredFileService(ProMapCargoDbContext db, ICurrentUserContext current, FileStorageService files) : IStoredFileService
{
    public async Task<(StoredFile File, string Path)> FindAsync(Guid id, CancellationToken ct)
    {
        var c = current.CompanyId ?? throw new UnauthorizedAccessException();
        var file = await db.StoredFiles.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == c && x.Id == id, ct);
        var path = file is null ? null : files.FullPath(file);
        return file is not null && File.Exists(path)
            ? (file, path)
            : throw new NotFoundException("NotFound", "Fajl nije pronađen.");
    }
}
