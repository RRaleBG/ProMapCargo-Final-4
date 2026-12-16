using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Services;
using ProMapCargo.Api.Services.Administration;

namespace ProMapCargo.Api.Pages.Settings;

/// <summary>
/// /settings: the administration centre. One tile per area with what needs attention now
/// (users without two-step sign-in, phone errors of the last day, iTrack links without sensors,
/// truck bans waiting for a decision, offline packages and maps) and a link to it. Everyone
/// sees their own account; the tiles only for the rights they have.
/// </summary>
public sealed class IndexModel(ProMapCargoDbContext db, ICurrentUserContext current, IWebHostEnvironment environment) : PageModel
{
    public bool IsAdministrator { get; private set; }

    public bool CanUsers { get; private set; }

    public bool CanFleet { get; private set; }

    public bool CanFinance { get; private set; }

    public int Users { get; private set; }

    public int UsersWithout2Fa { get; private set; }

    public int PendingUsers { get; private set; }

    public int PhoneErrors24h { get; private set; }

    public int TelematicsLinks { get; private set; }

    public int TelematicsErrors { get; private set; }

    public DateTimeOffset? TelematicsLastSync { get; private set; }

    public int Packages { get; private set; }

    public DateTime? PackagesBuilt { get; private set; }

    public double PackagesGb { get; private set; }

    public string CompanyName { get; private set; } = "";

    public bool CompanyComplete { get; private set; }

    public int OpenAlerts { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        IsAdministrator = User.IsInRole("Administrator") || User.IsInRole("Master");
        CanUsers = IsAdministrator || current.Can("users.manage") || current.Can("users.read");
        CanFleet = IsAdministrator || current.Can("vehicles.manage") || current.Can("dispatch.manage");
        CanFinance = IsAdministrator || current.Can("finance.manage");
        if (current.CompanyId is not Guid companyId)
        {
            return;
        }

        if (CanUsers)
        {
            var users = await db.Users.AsNoTracking().Where(x => x.CompanyId == companyId).Select(x => new { x.Id, x.TwoFactorEnabled, x.IsActive }).ToListAsync(ct);
            var withRole = await db.UserRoles.AsNoTracking().Select(x => x.UserId).Distinct().ToListAsync(ct);
            Users = users.Count;
            UsersWithout2Fa = users.Count(x => x.IsActive && !x.TwoFactorEnabled);
            PendingUsers = users.Count(x => !withRole.Contains(x.Id));
            var since = DateTimeOffset.UtcNow.AddDays(-1);
            PhoneErrors24h = await db.AuditLogs.AsNoTracking().CountAsync(x => x.CompanyId == companyId && x.Action == MobileErrorService.AuditAction && x.CreatedAt >= since, ct);
        }

        if (CanFleet)
        {
            var links = await db.TelematicsLinks.AsNoTracking().Where(x => x.CompanyId == companyId).Select(x => new { x.IsActive, x.LastError, x.LastSyncAt }).ToListAsync(ct);
            TelematicsLinks = links.Count(x => x.IsActive);
            TelematicsErrors = links.Count(x => x.IsActive && x.LastError != null);
            TelematicsLastSync = links.Max(x => x.LastSyncAt);
            OpenAlerts = await db.OperationalAlerts.AsNoTracking().CountAsync(x => x.CompanyId == companyId && x.Status == "Open", ct);

            var bundles = new DirectoryInfo(Path.Combine(environment.WebRootPath, "offline-bundles"));
            var maps = new DirectoryInfo(Path.Combine(environment.WebRootPath, "maps"));
            var packageFiles = bundles.Exists ? bundles.GetFiles("*.graphbundle") : [];
            Packages = packageFiles.Length;
            PackagesBuilt = packageFiles.Length == 0 ? null : packageFiles.Max(x => x.LastWriteTimeUtc);
            PackagesGb = Math.Round(((bundles.Exists ? bundles.GetFiles().Sum(x => x.Length) : 0) + (maps.Exists ? maps.GetFiles("*-nav.pmtiles").Sum(x => x.Length) : 0)) / 1073741824d, 1);
        }

        var company = await db.Companies.AsNoTracking().SingleOrDefaultAsync(x => x.Id == companyId, ct);
        CompanyName = company?.LegalName ?? company?.Name ?? "";
        CompanyComplete = company is { TaxNumber: not null, Address: not null, BankAccount: not null };
    }
}
