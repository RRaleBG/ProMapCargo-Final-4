using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services;

/// <summary>
/// Fleet business logic on the EF Core context, split by area (BusinessService.*.cs); callers
/// depend on the area interfaces (IVehicleService, IDriverService, IOrderService, ITripService,
/// IFleetDashboardService). This part: company scope and permission checks.
/// </summary>
public sealed partial class BusinessService(ProMapCargoDbContext db, ICurrentUserContext current, AuditWriter audit)
    : IVehicleService, IDriverService, IOrderService, ITripService, IFleetDashboardService
{
    private Guid GetRequiredCompanyId() => current.CompanyId ?? throw new UnauthorizedAccessException("Company context is required.");

    private static string NormalizeCurrency(string? value)
        => string.IsNullOrWhiteSpace(value) ? "EUR" : value.Trim().ToUpperInvariant();

    private static string? Clean(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim();
    }

    private static string? NormalizeCountryCode(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? null
            : value.Trim().ToUpperInvariant();
    }

    /// <summary>Administrator, or a role with one of the permissions; otherwise 403 (PermissionDeniedException).</summary>
    private void Require(params string[] anyOf)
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
    private bool IsDriverOnly => !current.Can("trips.manage") && !current.Can("dispatch.manage");

    private async Task<Guid?> CurrentDriverIdAsync(Guid companyId, CancellationToken ct)
        => current.UserId is Guid userId
            ? await db.Drivers.AsNoTracking().Where(x => x.CompanyId == companyId && x.UserId == userId).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct)
            : null;
}
