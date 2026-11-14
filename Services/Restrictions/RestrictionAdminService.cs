using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Routing;
using ProMapCargo.Api.Services.Ees;

namespace ProMapCargo.Api.Services.Restrictions;

/// <summary>Administrator's manual road restrictions (api/admin/restrictions).</summary>
public interface IRestrictionAdminService
{
    Task<long> CountAsync(CancellationToken ct);

    Task<RoadRestriction> AddAsync(RoadRestriction restriction, CancellationToken ct);
}

public sealed class RestrictionAdminService(ProMapCargoDbContext db) : IRestrictionAdminService
{
    public Task<long> CountAsync(CancellationToken ct) => db.RoadRestrictions.LongCountAsync(ct);

    public async Task<RoadRestriction> AddAsync(RoadRestriction restriction, CancellationToken ct)
    {
        if (restriction.Geometry is null)
        {
            throw new ValidationException("Geometry je obavezna.");
        }

        restriction.Geometry.SRID = 4326;
        db.RoadRestrictions.Add(restriction);
        await db.SaveChangesAsync(ct);
        return restriction;
    }
}
