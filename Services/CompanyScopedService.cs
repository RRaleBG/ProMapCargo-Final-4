using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Services.Accounts;
using ProMapCargo.Api.Services.Administration;

namespace ProMapCargo.Api.Services;

/// <summary>
/// Base of the services that work inside the signed-in user's company (vehicles, drivers,
/// orders, trips, fleet dashboard): company scope, permission checks, audit and the small
/// input clean-ups they share. Each service does one area; callers use its interface.
/// </summary>
public abstract class CompanyScopedService(ProMapCargoDbContext db, ICurrentUserContext current, AuditWriter audit)
{
    protected readonly ProMapCargoDbContext db = db;
    protected readonly ICurrentUserContext current = current;
    protected readonly AuditWriter audit = audit;

    protected Guid GetRequiredCompanyId() => current.CompanyId ?? throw new UnauthorizedAccessException("Company context is required.");

    protected static string NormalizeCurrency(string? value)
        => string.IsNullOrWhiteSpace(value) ? "EUR" : value.Trim().ToUpperInvariant();

    protected static string? Clean(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    protected static string? NormalizeCountryCode(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    /// <summary>Administrator, or a role with one of the permissions; otherwise 403 (PermissionDeniedException).</summary>
    protected void Require(params string[] anyOf)
    {
        if (!anyOf.Any(current.Can))
        {
            throw new PermissionDeniedException();
        }
    }

    /// <summary>
    /// Without a dispatch permission (a driver, or an account without a role) only one's own
    /// trips are visible, and in them only what concerns the driver: price, earning, advance and
    /// costs, but no budget, dispatch notes or other drivers' history.
    /// </summary>
    protected bool IsDriverOnly => !current.Can("trips.manage") && !current.Can("dispatch.manage");

    protected async Task<Guid?> CurrentDriverIdAsync(Guid companyId, CancellationToken ct)
        => current.UserId is Guid userId
            ? await db.Drivers.AsNoTracking().Where(x => x.CompanyId == companyId && x.UserId == userId).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct)
            : null;
}