using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Api.Services.Accounts;

public interface IAccountAdminService
{
    Task<AccountAdminDashboard> GetDashboardAsync(AccountAdminQuery query, CancellationToken cancellationToken);
    Task<AccountAdminOperationResult> ToggleActiveAsync(Guid targetUserId, CancellationToken cancellationToken);
    Task<AccountAdminOperationResult> ToggleLockAsync(Guid targetUserId, CancellationToken cancellationToken);
    Task<AccountAdminOperationResult> SetRoleAsync(Guid targetUserId, string roleName, bool assign, CancellationToken cancellationToken);
    Task<AccountAdminOperationResult> TogglePermissionAsync(Guid roleId, string permission, bool grant, CancellationToken cancellationToken);

    /// <summary>Gives one user a permission of the catalog directly (beside what his roles give), or takes it back.</summary>
    Task<AccountAdminOperationResult> ToggleUserPermissionAsync(Guid userId, string permission, bool grant, CancellationToken cancellationToken);
    Task<AccountAdminOperationResult> CreateUserAsync(AccountAdminCreateUserInput input, CancellationToken cancellationToken);
    Task<AccountAdminOperationResult> CreateMailboxAsync(Guid targetUserId, CancellationToken cancellationToken);
    /// <summary>False while the mailcow API is not configured.</summary>
    bool MailboxesAvailable { get; }
    /// <summary>Users of the company that already have a ProMap mailbox.</summary>
    Task<IReadOnlySet<Guid>> UsersWithMailboxAsync(CancellationToken cancellationToken);
    Task<AccountAdminOperationResult> UpdateUserAsync(AccountAdminUpdateUserInput input, CancellationToken cancellationToken);
    Task<AccountAdminOperationResult> UpdateOwnProfileAsync(ApplicationUser user, string displayName, string email, string? phoneNumber, CancellationToken cancellationToken);
}

public sealed class AccountAdminService(
    UserManager<ApplicationUser> userManager,
    RoleManager<ApplicationRole> roleManager,
    ProMapCargoDbContext db,
    ICurrentUserContext currentUser,
    UserPresenceTracker presenceTracker,
    IIPAddressLocationService ipAddressLocationService,
    IHttpContextAccessor httpContextAccessor,
    FileStorageService files,
    MailboxProvisioner mailboxes,
    ISystemMailSender systemMail,
    MailSyncService mailSync,
    ILogger<AccountAdminService> logger) : IAccountAdminService
{
    public static readonly IReadOnlyList<string> PermissionCatalog =
    [
        "users.read",
        "users.manage",
        "roles.manage",
        "permissions.manage",
        "dispatch.manage",
        "trips.manage",
        "drivers.manage",
        "vehicles.manage",
        "orders.manage",
        "navigation.live",
        "alerts.manage",
        "compliance.manage",
        "finance.manage",
        "audit.read",
        "settings.manage",
        "mail.use"
    ];

    /// <summary>Claim type of a permission, from a role (RolePermission) or given to the user directly.</summary>
    public const string PermissionClaim = "permission";

    private const string DriverRole = "Driver";
    private const string DispatcherRole = "Dispatcher";
    private const string AdministratorRole = "Administrator";

    public async Task<AccountAdminDashboard> GetDashboardAsync(AccountAdminQuery query, CancellationToken cancellationToken)
    {
        var normalizedQuery = query with
        {
            Search = query.Search?.Trim(),
            Status = string.IsNullOrWhiteSpace(query.Status) ? "all" : query.Status.Trim().ToLowerInvariant(),
            Role = string.IsNullOrWhiteSpace(query.Role) ? "all" : query.Role.Trim(),
            Page = query.Page <= 0 ? 1 : query.Page,
            PageSize = query.PageSize is < 5 or > 100 ? 20 : query.PageSize
        };

        // Only the signed-in administrator's company: users of other firms are not listed.
        var users = await CompanyUsers()
            .OrderBy(x => x.Email)
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var drivers = await db.Drivers
            .AsNoTracking()
            .Where(x => x.CompanyId == currentUser.CompanyId)
            .OrderBy(x => x.FullName)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var dispatchers = await DispatcherOptionsAsync(cancellationToken).ConfigureAwait(false);
        var assignedDispatcherIds = drivers.Where(x => x.DispatcherUserId is not null).Select(x => x.DispatcherUserId!.Value).Distinct().ToList();
        var dispatcherNames = assignedDispatcherIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking()
                .Where(x => x.CompanyId == currentUser.CompanyId && assignedDispatcherIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.DisplayName, cancellationToken).ConfigureAwait(false);

        var roles = await roleManager.Roles
            .OrderBy(x => x.Name)
            .Select(x => new AccountAdminRoleRow(x.Id, x.Name ?? string.Empty))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var rolePermissions = await db.RolePermissions
            .AsNoTracking()
            .GroupBy(x => x.RoleId)
            .ToDictionaryAsync(
                x => x.Key,
                x => x.Select(v => v.Permission).ToHashSet(StringComparer.OrdinalIgnoreCase),
                cancellationToken)
            .ConfigureAwait(false);

        var presenceLogs = await db.AuditLogs
            .AsNoTracking()
            .Where(x => x.EntityType == "ApplicationUser" && x.Action.StartsWith("Presence."))
            .Select(x => new { x.EntityId, x.Action, x.CreatedAt, x.IpAddress })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var presenceByUser = presenceLogs
            .GroupBy(x => x.EntityId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var lastConnected = g
                        .Where(x => x.Action == "Presence.Connected")
                        .OrderByDescending(x => x.CreatedAt)
                        .FirstOrDefault();

                    var lastDisconnected = g
                        .Where(x => x.Action == "Presence.Disconnected")
                        .OrderByDescending(x => x.CreatedAt)
                        .FirstOrDefault();

                    var lastEvent = g.OrderByDescending(x => x.CreatedAt).FirstOrDefault();

                    return new
                    {
                        LastSeenAt = lastEvent?.CreatedAt,
                        LastConnectedAt = lastConnected?.CreatedAt,
                        LastDisconnectedAt = lastDisconnected?.CreatedAt,
                        LastIpAddress = !string.IsNullOrWhiteSpace(lastConnected?.IpAddress)
                            ? lastConnected!.IpAddress
                            : lastEvent?.IpAddress
                    };
                },
                StringComparer.OrdinalIgnoreCase);

        var userRows = new List<AccountAdminUserRow>(users.Count);

        foreach (var user in users)
        {
            var userRoles = await userManager.GetRolesAsync(user).ConfigureAwait(false);
            var isLocked = user.LockoutEnd.HasValue && user.LockoutEnd > DateTimeOffset.UtcNow;
            presenceByUser.TryGetValue(user.Id.ToString(), out var presence);

            var location = await ipAddressLocationService
                .ResolveAsync(presence?.LastIpAddress, cancellationToken)
                .ConfigureAwait(false);

            var linkedDriver = drivers.FirstOrDefault(x => x.UserId == user.Id);
            userRows.Add(new AccountAdminUserRow
            {
                Id = user.Id,
                DisplayName = string.IsNullOrWhiteSpace(user.DisplayName) ? (user.UserName ?? user.Email ?? user.Id.ToString()) : user.DisplayName,
                Email = user.Email ?? user.UserName ?? string.Empty,
                PhoneNumber = user.PhoneNumber,
                ProfileImageUrl = user.ProfileImageUrl,
                DriverId = linkedDriver?.Id,
                DriverName = linkedDriver?.FullName,
                DispatcherUserId = linkedDriver?.DispatcherUserId,
                DispatcherName = linkedDriver?.DispatcherUserId is Guid dispatcherId ? dispatcherNames.GetValueOrDefault(dispatcherId) : null,
                IsActive = user.IsActive,
                IsLocked = isLocked,
                IsOnline = presenceTracker.IsOnline(user.Id),
                TwoFactorEnabled = user.TwoFactorEnabled,
                LastSeenAt = presence?.LastSeenAt,
                LastConnectedAt = presence?.LastConnectedAt,
                LastDisconnectedAt = presence?.LastDisconnectedAt,
                LastIpAddress = presence?.LastIpAddress,
                LastLocation = FormatLocation(location),
                Roles = userRoles.OrderBy(x => x).ToList(),
                IsPending = userRoles.Count == 0,
                CreatedAt = user.CreatedAt
            });
        }

        IEnumerable<AccountAdminUserRow> filtered = userRows;

        if (!string.IsNullOrWhiteSpace(normalizedQuery.Search))
        {
            var term = normalizedQuery.Search;
            filtered = filtered.Where(u =>
                u.DisplayName.Contains(term!, StringComparison.OrdinalIgnoreCase) ||
                u.Email.Contains(term!, StringComparison.OrdinalIgnoreCase));
        }

        filtered = normalizedQuery.Status switch
        {
            "active" => filtered.Where(x => x.IsActive),
            "inactive" => filtered.Where(x => !x.IsActive),
            "locked" => filtered.Where(x => x.IsLocked),
            "online" => filtered.Where(x => x.IsOnline),
            "pending" => filtered.Where(x => x.IsPending),
            _ => filtered
        };

        if (!string.Equals(normalizedQuery.Role, "all", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(x => x.Roles.Contains(normalizedQuery.Role, StringComparer.OrdinalIgnoreCase));
        }

        var filteredList = filtered.ToList();
        var totalFiltered = filteredList.Count;
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalFiltered / (double)normalizedQuery.PageSize));
        var page = Math.Min(normalizedQuery.Page, totalPages);

        var pageUsers = filteredList
            .Skip((page - 1) * normalizedQuery.PageSize)
            .Take(normalizedQuery.PageSize)
            .ToList();

        // Audit of accounts, roles and permissions is limited to this company.
        var auditQuery = db.AuditLogs
            .AsNoTracking()
            .Where(x => x.CompanyId == currentUser.CompanyId)
            .Where(x => x.Action.StartsWith("User.") || x.Action.StartsWith("Role."));
        if (normalizedQuery.AuditUserId is Guid auditUser && userRows.Any(x => x.Id == auditUser))
        {
            var auditUserKey = auditUser.ToString();
            auditQuery = auditQuery.Where(x => x.UserId == auditUser || (x.EntityType == "ApplicationUser" && x.EntityId == auditUserKey));
        }

        var auditLogs = await auditQuery
            .OrderByDescending(x => x.CreatedAt)
            .Take(normalizedQuery.AuditUserId is null ? 30 : 100)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var auditCities = new Dictionary<Guid, string>();
        if (normalizedQuery.IncludeAuditLocations)
        {
            var auditCityByIp = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var auditIps = auditLogs
                .Select(x => x.IpAddress)
                .Where(ip => !string.IsNullOrWhiteSpace(ip))
                .Select(ip => ip!)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var ipBatch in auditIps.Chunk(4))
            {
                var locations = await Task.WhenAll(ipBatch.Select(async ip =>
                    (Ip: ip, Location: await ipAddressLocationService.ResolveAsync(ip, cancellationToken).ConfigureAwait(false))))
                    .ConfigureAwait(false);
                foreach (var (ip, location) in locations)
                {
                    if (!string.IsNullOrWhiteSpace(location?.City))
                    {
                        auditCityByIp[ip] = location.City.Trim();
                    }
                }
            }

            auditCities = auditLogs
                .Where(log => !string.IsNullOrWhiteSpace(log.IpAddress) && auditCityByIp.ContainsKey(log.IpAddress))
                .ToDictionary(log => log.Id, log => auditCityByIp[log.IpAddress!]);
        }

        // Permissions each user has: through his roles, and given to him directly.
        var userIds = userRows.Select(x => x.Id).ToList();
        var directPermissions = (await db.UserClaims.AsNoTracking()
                .Where(x => userIds.Contains(x.UserId) && x.ClaimType == PermissionClaim && x.ClaimValue != null)
                .Select(x => new { x.UserId, x.ClaimValue })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
            .ToLookup(x => x.UserId, x => x.ClaimValue!);
        var roleIdsByName = roles.ToDictionary(x => x.Name, x => x.Id, StringComparer.OrdinalIgnoreCase);
        var userPermissions = userRows
            .OrderBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Select(row => new AccountAdminUserPermissions
            {
                UserId = row.Id,
                DisplayName = row.DisplayName,
                Email = row.Email,
                Roles = row.Roles,
                HasAllPermissions = row.Roles.Contains(AppRoles.Administrator, StringComparer.OrdinalIgnoreCase) || row.Roles.Contains(AppRoles.Master, StringComparer.OrdinalIgnoreCase),
                FromRoles = row.Roles
                    .Where(roleIdsByName.ContainsKey)
                    .SelectMany(role => rolePermissions.TryGetValue(roleIdsByName[role], out var granted)
                        ? granted.Select(permission => new { permission, role })
                        : [])
                    .GroupBy(x => x.permission, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => AppRoles.Label(x.role)).Distinct()), StringComparer.OrdinalIgnoreCase),
                Direct = directPermissions[row.Id].ToHashSet(StringComparer.OrdinalIgnoreCase),
            })
            .ToList();

        return new AccountAdminDashboard
        {
            Summary = new AccountAdminSummary
            {
                TotalUsers = userRows.Count,
                ActiveUsers = userRows.Count(x => x.IsActive),
                OnlineUsers = userRows.Count(x => x.IsOnline),
                RolesCount = roles.Count,
                PendingUsers = userRows.Count(x => x.IsPending)
            },
            PendingUsers = userRows.Where(x => x.IsPending).OrderBy(x => x.CreatedAt).ToList(),
            Users = pageUsers,
            AvailableRoles = roles,
            Dispatchers = dispatchers,
            RolePermissions = roles
                .Select(role => new AccountAdminRolePermissionRow
                {
                    RoleId = role.Id,
                    RoleName = role.Name,
                    AssignedPermissions = rolePermissions.TryGetValue(role.Id, out var assigned)
                        ? assigned.ToList()
                        : [],
                    AllPermissions = PermissionCatalog
                })
                .ToList(),
            RecentAuditLogs = auditLogs,
            AuditCities = auditCities,
            UserPermissions = userPermissions,
            UserNames = userRows.ToDictionary(x => x.Id, x => x.DisplayName),
            Pager = new AccountAdminPager
            {
                Page = page,
                PageSize = normalizedQuery.PageSize,
                TotalItems = totalFiltered,
                TotalPages = totalPages
            }
        };
    }

    public async Task<AccountAdminOperationResult> ToggleActiveAsync(Guid targetUserId, CancellationToken cancellationToken)
    {
        var user = await CompanyUsers().SingleOrDefaultAsync(x => x.Id == targetUserId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return AccountAdminOperationResult.Fail("Korisnik nije pronađen.");
        }

        if (await ProtectedAccountProblemAsync(user).ConfigureAwait(false) is { } protectedProblem)
        {
            return AccountAdminOperationResult.Fail(protectedProblem);
        }

        if (currentUser.UserId == user.Id && user.IsActive)
        {
            return AccountAdminOperationResult.Fail("Ne možete deaktivirati sopstveni nalog.");
        }

        user.IsActive = !user.IsActive;
        var result = await userManager.UpdateAsync(user).ConfigureAwait(false);
        // New stamp: the user's open web sessions end at the next check (one minute).
        if (result.Succeeded && !user.IsActive)
        {
            result = await userManager.UpdateSecurityStampAsync(user).ConfigureAwait(false);
        }
        if (!result.Succeeded)
        {
            return AccountAdminOperationResult.Fail(string.Join("; ", result.Errors.Select(x => x.Description)));
        }

        await WriteAuditAsync("User.ToggleActive", "ApplicationUser", user.Id.ToString(), new { user.IsActive }, cancellationToken).ConfigureAwait(false);
        var notSwitched = await mailboxes.SetUserActiveAsync(user.Id, user.IsActive, cancellationToken).ConfigureAwait(false);
        var done = user.IsActive ? "Korisnik je aktiviran." : "Korisnik je deaktiviran.";
        return AccountAdminOperationResult.Ok(notSwitched.Count == 0
            ? done
            : $"{done} ProMap mail server nije dostupan, sanduče {string.Join(", ", notSwitched)} nije {(user.IsActive ? "uključeno" : "isključeno")} na serveru; ponovite kasnije.");
    }

    public async Task<AccountAdminOperationResult> ToggleLockAsync(Guid targetUserId, CancellationToken cancellationToken)
    {
        var user = await CompanyUsers().SingleOrDefaultAsync(x => x.Id == targetUserId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return AccountAdminOperationResult.Fail("Korisnik nije pronađen.");
        }

        if (await ProtectedAccountProblemAsync(user).ConfigureAwait(false) is { } protectedProblem)
        {
            return AccountAdminOperationResult.Fail(protectedProblem);
        }

        if (currentUser.UserId == user.Id)
        {
            return AccountAdminOperationResult.Fail("Ne možete zaključati sopstveni nalog.");
        }

        var currentlyLocked = user.LockoutEnd.HasValue && user.LockoutEnd > DateTimeOffset.UtcNow;
        var lockResult = await userManager.SetLockoutEndDateAsync(
            user,
            currentlyLocked ? (DateTimeOffset?)null : DateTimeOffset.UtcNow.AddYears(10)).ConfigureAwait(false);

        if (!lockResult.Succeeded)
        {
            return AccountAdminOperationResult.Fail(string.Join("; ", lockResult.Errors.Select(x => x.Description)));
        }

        if (!currentlyLocked)
        {
            // Locked: the open web sessions end at the next check (one minute).
            await userManager.UpdateSecurityStampAsync(user).ConfigureAwait(false);
        }

        await WriteAuditAsync("User.ToggleLock", "ApplicationUser", user.Id.ToString(), new { Locked = !currentlyLocked }, cancellationToken).ConfigureAwait(false);
        return AccountAdminOperationResult.Ok(currentlyLocked ? "Korisnik je otključan." : "Korisnik je zaključan.");
    }

    public async Task<AccountAdminOperationResult> SetRoleAsync(Guid targetUserId, string roleName, bool assign, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(roleName))
        {
            return AccountAdminOperationResult.Fail("Rola nije validna.");
        }

        var user = await CompanyUsers().SingleOrDefaultAsync(x => x.Id == targetUserId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return AccountAdminOperationResult.Fail("Korisnik nije pronađen.");
        }

        if (!await roleManager.RoleExistsAsync(roleName).ConfigureAwait(false))
        {
            return AccountAdminOperationResult.Fail("Rola ne postoji.");
        }

        if (RoleChangeProblem(assign ? [roleName] : [], assign ? [] : [roleName]) is { } roleProblem)
        {
            return AccountAdminOperationResult.Fail(roleProblem);
        }

        if (await ProtectedAccountProblemAsync(user).ConfigureAwait(false) is { } protectedProblem)
        {
            return AccountAdminOperationResult.Fail(protectedProblem);
        }

        if (currentUser.UserId == user.Id && !assign &&
            (string.Equals(roleName, AppRoles.Administrator, StringComparison.OrdinalIgnoreCase) || string.Equals(roleName, AppRoles.Master, StringComparison.OrdinalIgnoreCase)))
        {
            return AccountAdminOperationResult.Fail("Ne možete ukloniti sopstvenu ulogu Administrator ili Master.");
        }

        var approving = assign && user.CompanyId is null;
        if (approving)
        {
            Adopt(user);
            var adopted = await userManager.UpdateAsync(user).ConfigureAwait(false);
            if (!adopted.Succeeded)
            {
                return AccountAdminOperationResult.Fail(string.Join("; ", adopted.Errors.Select(x => x.Description)));
            }
        }

        var result = assign
            ? await userManager.AddToRoleAsync(user, roleName).ConfigureAwait(false)
            : await userManager.RemoveFromRoleAsync(user, roleName).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            return AccountAdminOperationResult.Fail(string.Join("; ", result.Errors.Select(x => x.Description)));
        }

        // The new role (or its loss) reaches an open web session within a minute.
        await userManager.UpdateSecurityStampAsync(user).ConfigureAwait(false);
        await WriteAuditAsync(approving ? "User.Approve" : "User.SetRole", "ApplicationUser", user.Id.ToString(), new { roleName, assign }, cancellationToken).ConfigureAwait(false);
        return AccountAdminOperationResult.Ok(approving
            ? $"Nalog je odobren sa ulogom {AppRoles.Label(roleName)}."
            : assign ? "Uloga je dodeljena." : "Uloga je uklonjena.");
    }

    public async Task<AccountAdminOperationResult> CreateUserAsync(AccountAdminCreateUserInput input, CancellationToken cancellationToken)
    {
        if (currentUser.CompanyId is not Guid companyId)
        {
            return AccountAdminOperationResult.Fail("Kompnija nije određena za trenutnog administratora.");
        }

        var ownEmail = string.IsNullOrWhiteSpace(input.Email) ? null : input.Email.Trim();
        var displayName = input.DisplayName?.Trim();
        var createMailbox = input.CreateMailbox && mailboxes.IsAvailable;
        if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(input.Password) || (ownEmail is null && !createMailbox))
        {
            return AccountAdminOperationResult.Fail(input.CreateMailbox && !mailboxes.IsAvailable && ownEmail is null
                ? "ProMap mail nije podešen na serveru: unesite email korisnika."
                : "Ime, email i lozinka su obavezni.");
        }

        var roleNames = NormalizeRoles(input.RoleNames);
        if (RoleChangeProblem(roleNames, []) is { } roleProblem)
        {
            return AccountAdminOperationResult.Fail(roleProblem);
        }

        var isDriver = roleNames.Contains(DriverRole, StringComparer.OrdinalIgnoreCase);
        if (!isDriver && input.DispatcherUserId is not null)
        {
            return AccountAdminOperationResult.Fail("Dispečer se može dodeliti samo nalogu sa ulogom Vozač.");
        }
        if (input.DispatcherUserId is Guid dispatcherId && !await IsCompanyDispatcherAsync(dispatcherId, companyId, cancellationToken).ConfigureAwait(false))
        {
            return AccountAdminOperationResult.Fail("Izabrani dispečer nije aktivan korisnik vaše kompanije sa ulogom Dispečer.");
        }

        if (ownEmail is not null && await userManager.FindByEmailAsync(ownEmail).ConfigureAwait(false) is not null)
        {
            return AccountAdminOperationResult.Fail("Korisnik sa tim email-om već postoji.");
        }

        // The ProMap address is chosen first: without an own address it becomes the login.
        string? mailboxAddress = null;
        if (createMailbox)
        {
            try
            {
                mailboxAddress = await mailboxes.FreeAddressAsync(displayName, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is MailcowException or HttpRequestException)
            {
                logger.LogWarning(ex, "mailcow not reachable while creating a user.");
                if (ownEmail is null)
                {
                    return AccountAdminOperationResult.Fail("ProMap mail server trenutno nije dostupan: unesite email korisnika ili pokušajte ponovo.");
                }
            }
        }

        var email = ownEmail ?? mailboxAddress!;

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            CompanyId = companyId,
            DisplayName = displayName,
            PhoneNumber = Clean(input.PhoneNumber),
            IsActive = true,
            EmailConfirmed = true,
            PhoneNumberConfirmed = !string.IsNullOrWhiteSpace(input.PhoneNumber),
            CreatedAt = DateTimeOffset.UtcNow,
        };

        if (input.ProfileImage is not null)
        {
            var photo = await files.SaveAsync(input.ProfileImage, companyId, cancellationToken).ConfigureAwait(false);
            user.ProfileImageUrl = photo is null ? null : (photo.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                ? $"/api/files/{photo.Id}/inline"
                : $"/api/files/{photo.Id}");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var createResult = await userManager.CreateAsync(user, input.Password).ConfigureAwait(false);
        if (!createResult.Succeeded)
        {
            return AccountAdminOperationResult.Fail(string.Join("; ", createResult.Errors.Select(x => x.Description)));
        }

        foreach (var roleName in roleNames)
        {
            if (await roleManager.RoleExistsAsync(roleName).ConfigureAwait(false))
            {
                var roleResult = await userManager.AddToRoleAsync(user, roleName).ConfigureAwait(false);
                if (!roleResult.Succeeded)
                {
                    return AccountAdminOperationResult.Fail(string.Join("; ", roleResult.Errors.Select(x => x.Description)));
                }
            }
        }

        // The driver may already have a profile without an account (made on "Novi vozač"): that
        // one gets the account, a second profile of the same driver is not made (DriverDuplicates).
        var existingProfile = isDriver
            ? ProMapCargo.Api.Services.Fleet.DriverDuplicates.Find(
                await db.Drivers.Where(x => x.CompanyId == companyId && x.UserId == null).ToListAsync(cancellationToken).ConfigureAwait(false),
                displayName, input.PhoneNumber, null, email)
            : null;
        if (existingProfile is not null)
        {
            var tracked = await db.Drivers.SingleAsync(x => x.Id == existingProfile.Id, cancellationToken).ConfigureAwait(false);
            tracked.UserId = user.Id;
            tracked.Email ??= email.ToLowerInvariant();
            tracked.DispatcherUserId ??= input.DispatcherUserId;
        }
        else if (isDriver)
        {
            db.Drivers.Add(new Driver
            {
                Id = Guid.NewGuid(),
                CompanyId = companyId,
                UserId = user.Id,
                DispatcherUserId = input.DispatcherUserId,
                FullName = displayName,
                Email = email.ToLowerInvariant(),
                Phone = Clean(input.PhoneNumber),
                Status = DriverStatus.Active,
                CreatedAt = DateTimeOffset.UtcNow,
            });
        }

        await WriteAuditAsync("User.Create", nameof(ApplicationUser), user.Id.ToString(), new { user.Email, user.DisplayName, isDriver, input.DispatcherUserId }, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        var message = existingProfile is not null
            ? $"Korisnik je kreiran i povezan sa postojećim profilom vozača „{existingProfile.FullName}“."
            : isDriver ? "Korisnik i profil vozača su kreirani." : "Korisnik je kreiran.";

        // After the commit: mailcow is outside the database transaction; a failure leaves the
        // user without a mailbox, and "Napravi ProMap mail" on the user retries it.
        if (mailboxAddress is not null)
        {
            var mailboxProblem = await ProvisionAsync(user, mailboxAddress, cancellationToken).ConfigureAwait(false);
            message += mailboxProblem is null ? $" ProMap mail: {mailboxAddress}." : " " + mailboxProblem;
        }

        if (ownEmail is not null)
        {
            message += await SendWelcomeAsync(user, mailboxAddress, cancellationToken).ConfigureAwait(false)
                ? " Mail dobrodošlice je poslat na " + ownEmail + "."
                : "";
            return AccountAdminOperationResult.Ok(message);
        }

        // No own address: the administrator hands over the sign-in data once.
        return AccountAdminOperationResult.Ok(message) with { SignIn = new AccountAdminSignInCard(user.DisplayName ?? displayName, email, mailboxAddress) };
    }

    public bool MailboxesAvailable => mailboxes.IsAvailable;

    public async Task<IReadOnlySet<Guid>> UsersWithMailboxAsync(CancellationToken cancellationToken)
    {
        if (currentUser.CompanyId is not Guid companyId)
        {
            return new HashSet<Guid>();
        }

        var ids = await db.MailAccounts.Where(x => x.CompanyId == companyId && x.IsProMapBox).Select(x => x.UserId).ToListAsync(cancellationToken).ConfigureAwait(false);
        return ids.ToHashSet();
    }

    public async Task<AccountAdminOperationResult> CreateMailboxAsync(Guid targetUserId, CancellationToken cancellationToken)
    {
        if (!mailboxes.IsAvailable)
        {
            return AccountAdminOperationResult.Fail("ProMap mail nije podešen na serveru.");
        }

        var user = await CompanyUsers().SingleOrDefaultAsync(x => x.Id == targetUserId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return AccountAdminOperationResult.Fail("Korisnik nije pronađen.");
        }

        string address;
        string? existing;
        try
        {
            // The mailbox may already exist (made from the other environment, dev or live): connect it.
            existing = await mailboxes.ExistingBoxForUserAsync(user, cancellationToken).ConfigureAwait(false);
            address = existing ?? await mailboxes.AddressForUserAsync(user, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is MailcowException or HttpRequestException)
        {
            logger.LogWarning(ex, "mailcow not reachable.");
            return AccountAdminOperationResult.Fail("ProMap mail server trenutno nije dostupan.");
        }

        if (existing is not null)
        {
            try
            {
                var linked = await mailboxes.LinkExistingAsync(user, existing, cancellationToken).ConfigureAwait(false);
                mailSync.RequestSync(linked.Id);
                await WriteAuditAsync("Mail.MailboxLinked", nameof(ApplicationUser), user.Id.ToString(), new { address = existing }, cancellationToken).ConfigureAwait(false);
                return AccountAdminOperationResult.Ok($"ProMap mail je povezan: {existing} (sanduče već postoji).");
            }
            catch (Exception ex) when (ex is MailcowException or HttpRequestException)
            {
                logger.LogWarning(ex, "Existing ProMap mailbox of user {UserId} not connected.", user.Id);
                return AccountAdminOperationResult.Fail("ProMap mail nije povezan (" + ex.Message + ").");
            }
        }

        if (await ProvisionAsync(user, address, cancellationToken).ConfigureAwait(false) is { } problem)
        {
            return AccountAdminOperationResult.Fail(problem);
        }

        if (!string.IsNullOrWhiteSpace(user.Email) && !user.Email.Equals(address, StringComparison.OrdinalIgnoreCase))
        {
            await SendWelcomeAsync(user, address, cancellationToken).ConfigureAwait(false);
        }

        return AccountAdminOperationResult.Ok($"ProMap mail je napravljen: {address}.");
    }

    /// <summary>Null when the mailbox was made, else the message for the administrator.</summary>
    private async Task<string?> ProvisionAsync(ApplicationUser user, string address, CancellationToken cancellationToken)
    {
        try
        {
            var account = await mailboxes.CreateForUserAsync(user, address, cancellationToken).ConfigureAwait(false);
            mailSync.RequestSync(account.Id);
            await WriteAuditAsync("Mail.MailboxCreated", nameof(ApplicationUser), user.Id.ToString(), new { address }, cancellationToken).ConfigureAwait(false);
            return null;
        }
        catch (Exception ex) when (ex is MailcowException or HttpRequestException)
        {
            logger.LogWarning(ex, "ProMap mailbox for user {UserId} not created.", user.Id);
            return "ProMap mail nije napravljen (" + ex.Message + "); pokušajte ponovo sa „Napravi ProMap mail“.";
        }
    }

    /// <summary>"Dobrodošli" mail to the user's own address with a link to set their own password.</summary>
    private async Task<bool> SendWelcomeAsync(ApplicationUser user, string? mailboxAddress, CancellationToken cancellationToken)
    {
        if (!systemMail.CanSend || string.IsNullOrWhiteSpace(user.Email) || httpContextAccessor.HttpContext?.Request is not { } request)
        {
            return false;
        }

        var token = await userManager.GeneratePasswordResetTokenAsync(user).ConfigureAwait(false);
        var encoded = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(token));
        var link = $"{request.Scheme}://{request.Host}/Account/ResetPassword?email={Uri.EscapeDataString(user.Email)}&token={encoded}";
        var intro = "<p>Za vas je napravljen nalog u ProMap Cargo. Prijava: <strong>" + System.Net.WebUtility.HtmlEncode(user.Email) + "</strong>.</p>"
            + (mailboxAddress is null ? "" : "<p>Vaša ProMap mail adresa je <strong>" + System.Net.WebUtility.HtmlEncode(mailboxAddress) + "</strong>. Mail čitate i šaljete u aplikaciji (Mail), bez posebne lozinke.</p>")
            + "<p>Kliknite na dugme da postavite svoju lozinku.</p>";
        try
        {
            await systemMail.SendAsync(user.Email, user.DisplayName, "Dobrodošli u ProMap Cargo", new MailTemplateContent(
                "Dobrodošli u ProMap Cargo", intro, "Postavi lozinku", link,
                "Ako ne očekujete ovaj nalog, zanemarite mail."), cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Welcome mail for user {UserId} not sent.", user.Id);
            return false;
        }
    }

    public async Task<AccountAdminOperationResult> UpdateUserAsync(AccountAdminUpdateUserInput input, CancellationToken cancellationToken)
    {
        if (currentUser.CompanyId is not Guid companyId)
        {
            return AccountAdminOperationResult.Fail("Kompnija nije određena za trenutnog administratora.");
        }

        var user = await CompanyUsers().SingleOrDefaultAsync(x => x.Id == input.UserId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return AccountAdminOperationResult.Fail("Korisnik nije pronađen.");
        }

        if (await ProtectedAccountProblemAsync(user).ConfigureAwait(false) is { } protectedProblem)
        {
            return AccountAdminOperationResult.Fail(protectedProblem);
        }

        var currentRoles = await userManager.GetRolesAsync(user).ConfigureAwait(false);
        var desiredRoles = NormalizeRoles(input.RoleNames);
        if (desiredRoles.Count > 0)
        {
            Adopt(user);
        }
        if (RoleChangeProblem(
                desiredRoles.Where(role => !currentRoles.Contains(role, StringComparer.OrdinalIgnoreCase)),
                currentRoles.Where(role => !desiredRoles.Contains(role, StringComparer.OrdinalIgnoreCase))) is { } roleProblem)
        {
            return AccountAdminOperationResult.Fail(roleProblem);
        }

        if (currentUser.UserId == user.Id && currentRoles.Contains(AdministratorRole, StringComparer.OrdinalIgnoreCase) &&
            !desiredRoles.Contains(AdministratorRole, StringComparer.OrdinalIgnoreCase))
        {
            return AccountAdminOperationResult.Fail("Ne možete ukloniti Administrator rolu sa sopstvenog naloga.");
        }

        var email = input.Email?.Trim();
        var displayName = input.DisplayName?.Trim();
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(displayName))
        {
            return AccountAdminOperationResult.Fail("Ime i email su obavezni.");
        }

        var existing = await userManager.FindByEmailAsync(email).ConfigureAwait(false);
        if (existing is not null && existing.Id != user.Id)
        {
            return AccountAdminOperationResult.Fail("Email već koristi drugi korisnik.");
        }

        user.Email = email;
        user.UserName = email;
        user.DisplayName = displayName;
        user.PhoneNumber = Clean(input.PhoneNumber);
        user.PhoneNumberConfirmed = !string.IsNullOrWhiteSpace(user.PhoneNumber);

        if (input.ProfileImage is not null)
        {
            var photo = await files.SaveAsync(input.ProfileImage, companyId, cancellationToken).ConfigureAwait(false);
            user.ProfileImageUrl = photo is null ? user.ProfileImageUrl : (photo.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                ? $"/api/files/{photo.Id}/inline"
                : $"/api/files/{photo.Id}");
        }

        var updateResult = await userManager.UpdateAsync(user).ConfigureAwait(false);
        if (!updateResult.Succeeded)
        {
            return AccountAdminOperationResult.Fail(string.Join("; ", updateResult.Errors.Select(x => x.Description)));
        }

        if (!string.IsNullOrWhiteSpace(input.Password))
        {
            var resetToken = await userManager.GeneratePasswordResetTokenAsync(user).ConfigureAwait(false);
            var resetResult = await userManager.ResetPasswordAsync(user, resetToken, input.Password).ConfigureAwait(false);
            if (!resetResult.Succeeded)
            {
                return AccountAdminOperationResult.Fail(string.Join("; ", resetResult.Errors.Select(x => x.Description)));
            }
        }

        await SyncRolesAsync(user, input.RoleNames, cancellationToken).ConfigureAwait(false);
        await SyncLinkedDriverAsync(user, cancellationToken).ConfigureAwait(false);
        await WriteAuditAsync("User.Update", nameof(ApplicationUser), user.Id.ToString(), new { user.Email, user.DisplayName }, cancellationToken).ConfigureAwait(false);
        return AccountAdminOperationResult.Ok("Korisnik je ažuriran.");
    }

    /// <summary>The signed-in user's own name, e-mail (also the user name) and phone; roles stay as they are.</summary>
    public async Task<AccountAdminOperationResult> UpdateOwnProfileAsync(ApplicationUser user, string displayName, string email, string? phoneNumber, CancellationToken cancellationToken)
    {
        displayName = displayName.Trim();
        email = email.Trim();
        if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(email))
        {
            return AccountAdminOperationResult.Fail("Ime i email su obavezni.");
        }

        var existing = await userManager.FindByEmailAsync(email).ConfigureAwait(false);
        if (existing is not null && existing.Id != user.Id)
        {
            return AccountAdminOperationResult.Fail("Email već koristi drugi korisnik.");
        }

        var phone = Clean(phoneNumber);
        if (!string.Equals(user.PhoneNumber, phone, StringComparison.Ordinal))
        {
            user.PhoneNumber = phone;
            user.PhoneNumberConfirmed = false;
        }

        user.DisplayName = displayName;
        user.Email = email;
        user.UserName = email;

        var result = await userManager.UpdateAsync(user).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return AccountAdminOperationResult.Fail(string.Join("; ", result.Errors.Select(x => x.Description)));
        }

        await SyncLinkedDriverAsync(user, cancellationToken).ConfigureAwait(false);
        await WriteAuditAsync("User.UpdateOwnProfile", nameof(ApplicationUser), user.Id.ToString(), new { user.Email, user.DisplayName, user.PhoneNumber }, cancellationToken).ConfigureAwait(false);
        return AccountAdminOperationResult.Ok("Profil je sačuvan.");
    }

    /// <summary>
    /// A permission for one user, beside his roles: stored as the user's own "permission" claim
    /// (AspNetUserClaims), which the web cookie and the phone token carry like a role's
    /// permission. What a role already gives cannot be taken away here, only at the role.
    /// </summary>
    public async Task<AccountAdminOperationResult> ToggleUserPermissionAsync(Guid userId, string permission, bool grant, CancellationToken cancellationToken)
    {
        if (!PermissionCatalog.Contains(permission, StringComparer.OrdinalIgnoreCase))
        {
            return AccountAdminOperationResult.Fail("Dozvola ne postoji u spisku dozvola.");
        }

        permission = PermissionCatalog.First(x => string.Equals(x, permission, StringComparison.OrdinalIgnoreCase));
        var user = await CompanyUsers().SingleOrDefaultAsync(x => x.Id == userId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return AccountAdminOperationResult.Fail("Korisnik nije pronađen.");
        }

        if (await ProtectedAccountProblemAsync(user).ConfigureAwait(false) is { } protectedProblem)
        {
            return AccountAdminOperationResult.Fail(protectedProblem);
        }

        // Rights over accounts, roles and permissions themselves are given only by an administrator.
        if (!currentUser.IsAdministrator && permission is "users.manage" or "roles.manage" or "permissions.manage")
        {
            return AccountAdminOperationResult.Fail("Ovu dozvolu dodeljuje samo Administrator ili Master.");
        }

        if ((await userManager.GetRolesAsync(user).ConfigureAwait(false)).Count == 0)
        {
            return AccountAdminOperationResult.Fail("Nalog još nema ulogu. Prvo ga odobrite dodelom uloge.");
        }

        var existing = (await userManager.GetClaimsAsync(user).ConfigureAwait(false))
            .Where(x => x.Type == PermissionClaim && string.Equals(x.Value, permission, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (grant == (existing.Count > 0))
        {
            return AccountAdminOperationResult.Ok(grant ? "Korisnik već ima ovu dozvolu." : "Korisnik nema ovu dozvolu kao ličnu.");
        }

        var result = grant
            ? await userManager.AddClaimAsync(user, new System.Security.Claims.Claim(PermissionClaim, permission)).ConfigureAwait(false)
            : await userManager.RemoveClaimsAsync(user, existing).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return AccountAdminOperationResult.Fail(string.Join("; ", result.Errors.Select(x => x.Description)));
        }

        // An open web session takes the change within a minute.
        await userManager.UpdateSecurityStampAsync(user).ConfigureAwait(false);
        await WriteAuditAsync("User.TogglePermission", "ApplicationUser", user.Id.ToString(), new { permission, grant }, cancellationToken).ConfigureAwait(false);
        return AccountAdminOperationResult.Ok(grant ? $"Dozvola {permission} je dodeljena korisniku." : $"Dozvola {permission} je uklonjena korisniku.");
    }

    public async Task<AccountAdminOperationResult> TogglePermissionAsync(Guid roleId, string permission, bool grant, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(permission))
        {
            return AccountAdminOperationResult.Fail("Dozvola nije validna.");
        }

        // Roles and their permissions are shared by every company: only an Administrator changes them.
        if (!currentUser.IsAdministrator)
        {
            return AccountAdminOperationResult.Fail("Dozvole rola menja samo Administrator.");
        }

        var role = await roleManager.Roles.SingleOrDefaultAsync(x => x.Id == roleId, cancellationToken).ConfigureAwait(false);
        if (role is null)
        {
            return AccountAdminOperationResult.Fail("Rola nije pronađena.");
        }

        var existing = await db.RolePermissions.SingleOrDefaultAsync(
            x => x.RoleId == roleId && x.Permission == permission,
            cancellationToken).ConfigureAwait(false);

        if (grant && existing is null)
        {
            db.RolePermissions.Add(new RolePermission { RoleId = roleId, Permission = permission });
        }

        if (!grant && existing is not null)
        {
            db.RolePermissions.Remove(existing);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await WriteAuditAsync("Role.TogglePermission", "ApplicationRole", roleId.ToString(), new { permission, grant }, cancellationToken).ConfigureAwait(false);

        return AccountAdminOperationResult.Ok(grant ? "Dozvola je dodeljena roli." : "Dozvola je uklonjena sa role.");
    }

    private async Task SyncRolesAsync(ApplicationUser user, IEnumerable<string>? desiredRoles, CancellationToken cancellationToken)
    {
        var normalized = NormalizeRoles(desiredRoles).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var currentRoles = await userManager.GetRolesAsync(user).ConfigureAwait(false);
        var toRemove = currentRoles.Where(role => !normalized.Contains(role)).ToList();
        if (toRemove.Count > 0)
        {
            var removeResult = await userManager.RemoveFromRolesAsync(user, toRemove).ConfigureAwait(false);
            if (!removeResult.Succeeded)
            {
                throw new InvalidOperationException(string.Join("; ", removeResult.Errors.Select(x => x.Description)));
            }
        }

        var toAdd = normalized.Where(role => !currentRoles.Contains(role, StringComparer.OrdinalIgnoreCase)).ToList();
        if (toAdd.Count > 0)
        {
            var addResult = await userManager.AddToRolesAsync(user, toAdd).ConfigureAwait(false);
            if (!addResult.Succeeded)
            {
                throw new InvalidOperationException(string.Join("; ", addResult.Errors.Select(x => x.Description)));
            }
        }
    }

    /// <summary>
    /// The account is the source of the driver's name and e-mail: the linked driver profile
    /// follows it. Profiles are created from an account on /drivers/new, not linked here.
    /// </summary>
    private async Task<IReadOnlyList<AccountAdminDispatcherOption>> DispatcherOptionsAsync(CancellationToken cancellationToken)
    {
        if (currentUser.CompanyId is not Guid companyId) return [];
        var roleIds = db.Roles.Where(x => x.NormalizedName == "DISPATCHER").Select(x => x.Id);
        var userIds = db.UserRoles.Where(x => roleIds.Contains(x.RoleId)).Select(x => x.UserId);
        return await db.Users.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.IsActive && userIds.Contains(x.Id))
            .OrderBy(x => x.DisplayName)
            .Select(x => new AccountAdminDispatcherOption(x.Id, x.DisplayName))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    private Task<bool> IsCompanyDispatcherAsync(Guid userId, Guid companyId, CancellationToken cancellationToken)
    {
        var roleIds = db.Roles.Where(x => x.NormalizedName == "DISPATCHER").Select(x => x.Id);
        return db.Users.AnyAsync(x => x.Id == userId && x.CompanyId == companyId && x.IsActive &&
            db.UserRoles.Any(ur => ur.UserId == x.Id && roleIds.Contains(ur.RoleId)), cancellationToken);
    }

    private async Task SyncLinkedDriverAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        if (user.CompanyId is not Guid companyId)
        {
            return;
        }

        var linked = await db.Drivers.Where(x => x.CompanyId == companyId && x.UserId == user.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var driver in linked)
        {
            driver.FullName = user.DisplayName;
            driver.Email = user.Email?.ToLowerInvariant();
            driver.Phone = string.IsNullOrWhiteSpace(user.PhoneNumber) ? driver.Phone : user.PhoneNumber;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Users of the signed-in administrator's company, and registrations that wait for approval
    /// (no company and no role yet): giving such an account a role takes it into the company.
    /// </summary>
    private IQueryable<ApplicationUser> CompanyUsers()
        => userManager.Users.Where(x =>
            (x.CompanyId != null && x.CompanyId == currentUser.CompanyId) ||
            (x.CompanyId == null && !db.UserRoles.Any(role => role.UserId == x.Id)));

    /// <summary>A registration that got its first role joins the administrator's company.</summary>
    private void Adopt(ApplicationUser user)
    {
        if (user.CompanyId is null && currentUser.CompanyId is Guid companyId)
        {
            user.CompanyId = companyId;
        }
    }

    /// <summary>Why the signed-in user may not change this account at all, or null: a Master is changed only by a Master.</summary>
    private async Task<string?> ProtectedAccountProblemAsync(ApplicationUser user)
        => !currentUser.IsInRole(AppRoles.Master) && await userManager.IsInRoleAsync(user, AppRoles.Master).ConfigureAwait(false)
            ? "Nalog sa ulogom Master menja samo Master."
            : null;

    /// <summary>
    /// Why the signed-in user may not make this role change, or null. Managing users
    /// (users.manage) only covers the Driver role; other roles need roles.manage, and the
    /// Administrator role only an Administrator can give or take.
    /// </summary>
    private string? RoleChangeProblem(IEnumerable<string> added, IEnumerable<string> removed)
    {
        var changed = added.Concat(removed).ToList();
        if (changed.Contains(AppRoles.Master, StringComparer.OrdinalIgnoreCase) && !currentUser.IsInRole(AppRoles.Master))
        {
            return "Ulogu Master dodeljuje i uklanja samo Master.";
        }

        if (changed.Count == 0 || currentUser.IsAdministrator)
        {
            return null;
        }

        if (changed.Contains(AdministratorRole, StringComparer.OrdinalIgnoreCase))
        {
            return "Administrator rolu dodeljuje i uklanja samo Administrator.";
        }

        if (!currentUser.HasPermission("roles.manage") &&
            changed.Any(role => !string.Equals(role, DriverRole, StringComparison.OrdinalIgnoreCase)))
        {
            return "Za dodelu rola potrebna je dozvola roles.manage.";
        }

        return null;
    }

    private static IReadOnlyList<string> NormalizeRoles(IEnumerable<string>? roles)
    {
        if (roles is null)
        {
            return [];
        }

        return roles
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string? Clean(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? FormatLocation(IpAddressLocation? location)
    {
        if (location is null)
        {
            return null;
        }

        var parts = new[] { location.City, location.Region, location.Country }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return parts.Length == 0 ? null : string.Join(", ", parts);
    }

    private async Task WriteAuditAsync(string action, string entityType, string entityId, object payload, CancellationToken cancellationToken)
    {
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            CompanyId = currentUser.CompanyId ?? Guid.Empty,
            UserId = currentUser.UserId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            NewValueJson = JsonSerializer.Serialize(payload),
            IpAddress = httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString(),
            Source = "Web"
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex)
        {
            logger.LogError(ex, "Audit write failed for {Action} {EntityType} {EntityId}", action, entityType, entityId);
            throw;
        }
    }
}

public sealed record AccountAdminQuery(string? Search, string Status, string Role, int Page, int PageSize, Guid? AuditUserId = null, bool IncludeAuditLocations = false);

public sealed class AccountAdminUserPermissions
{
    public Guid UserId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public IReadOnlyList<string> Roles { get; set; } = [];

    /// <summary>Administrator or Master: every permission, nothing to give.</summary>
    public bool HasAllPermissions { get; set; }

    /// <summary>Permission -> the roles of the user that give it ("Dispečer").</summary>
    public IReadOnlyDictionary<string, string> FromRoles { get; set; } = new Dictionary<string, string>();

    /// <summary>Permissions given to the user himself.</summary>
    public IReadOnlySet<string> Direct { get; set; } = new HashSet<string>();
}

public sealed class AccountAdminDashboard
{
    public AccountAdminSummary Summary { get; set; } = new();
    public IReadOnlyList<AccountAdminUserRow> Users { get; set; } = [];
    public IReadOnlyList<AccountAdminDispatcherOption> Dispatchers { get; set; } = [];

    /// <summary>Registered accounts without a role, oldest first: they see nothing until approved.</summary>
    public IReadOnlyList<AccountAdminUserRow> PendingUsers { get; set; } = [];
    public IReadOnlyList<AccountAdminRoleRow> AvailableRoles { get; set; } = [];
    public IReadOnlyList<AccountAdminRolePermissionRow> RolePermissions { get; set; } = [];
    public IReadOnlyList<AuditLog> RecentAuditLogs { get; set; } = [];
    public IReadOnlyDictionary<Guid, string> AuditCities { get; set; } = new Dictionary<Guid, string>();

    /// <summary>Every listed user with the permissions his roles give and those given to him directly.</summary>
    public IReadOnlyList<AccountAdminUserPermissions> UserPermissions { get; set; } = [];

    /// <summary>Names for the ids in the audit rows.</summary>
    public IReadOnlyDictionary<Guid, string> UserNames { get; set; } = new Dictionary<Guid, string>();
    public AccountAdminPager Pager { get; set; } = new();
}

public sealed class AccountAdminSummary
{
    public int TotalUsers { get; set; }
    public int ActiveUsers { get; set; }
    public int OnlineUsers { get; set; }
    public int RolesCount { get; set; }
    public int PendingUsers { get; set; }
}

public sealed class AccountAdminUserRow
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string? ProfileImageUrl { get; set; }
    public Guid? DriverId { get; set; }
    public string? DriverName { get; set; }
    public Guid? DispatcherUserId { get; set; }
    public string? DispatcherName { get; set; }
    public bool IsActive { get; set; }
    public bool IsLocked { get; set; }
    public bool IsOnline { get; set; }
    /// <summary>Two-step sign-in (authenticator app) is on.</summary>
    public bool TwoFactorEnabled { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public DateTimeOffset? LastConnectedAt { get; set; }
    public DateTimeOffset? LastDisconnectedAt { get; set; }
    public string? LastIpAddress { get; set; }
    public string? LastLocation { get; set; }
    public List<string> Roles { get; set; } = [];

    /// <summary>No role: registered and not approved yet, or every role was taken away. Sees nothing of the system.</summary>
    public bool IsPending { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed record AccountAdminCreateUserInput(
    string? DisplayName,
    string? Email,
    string? Password,
    string? PhoneNumber,
    IReadOnlyList<string>? RoleNames,
    IFormFile? ProfileImage,
    Guid? DispatcherUserId,
    bool CreateMailbox = false);

public sealed record AccountAdminUpdateUserInput(
    Guid UserId,
    string? DisplayName,
    string? Email,
    string? Password,
    string? PhoneNumber,
    IReadOnlyList<string>? RoleNames,
    IFormFile? ProfileImage);

public sealed record AccountAdminRoleRow(Guid Id, string Name);

public sealed class AccountAdminRolePermissionRow
{
    public Guid RoleId { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public IReadOnlyList<string> AssignedPermissions { get; set; } = [];
    public IReadOnlyList<string> AllPermissions { get; set; } = [];
}

public sealed record AccountAdminDispatcherOption(Guid Id, string DisplayName);

public sealed class AccountAdminPager
{
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalItems { get; set; }
    public int TotalPages { get; set; }
}

/// <summary>Sign-in data shown once to the administrator when the user has no own address.</summary>
public sealed record AccountAdminSignInCard(string DisplayName, string Login, string? MailboxAddress);

public sealed record AccountAdminOperationResult(bool Success, string Message)
{
    public AccountAdminSignInCard? SignIn { get; init; }

    public static AccountAdminOperationResult Ok(string message) => new(true, message);
    public static AccountAdminOperationResult Fail(string message) => new(false, message);
}
