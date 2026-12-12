using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Pages.Account.Admin;

[Authorize(Policy = "users.read")]
public sealed class IndexModel(IAccountAdminService accountAdminService) : PageModel
{
    private bool HasPermission(string permission)
        => User.IsInRole("Administrator") || User.HasClaim("permission", permission);

    private IActionResult ForbidIfMissing(string permission)
        => HasPermission(permission) ? null! : Forbid();

    [BindProperty(SupportsGet = true)]
    public string? Search { get; set; }

    [BindProperty(SupportsGet = true)]
    public string Status { get; set; } = "all";

    [BindProperty(SupportsGet = true)]
    public string Role { get; set; } = "all";

    // Page number of the user list, "?p=2". It must not be called "Page": that is the route
    // value holding the page's own path, so a redirect carrying Page=1 looked for a page named
    // "" and every action on this page (role, activate, lock, edit) ended in an error page
    // after it had already been carried out.
    [BindProperty(SupportsGet = true, Name = "p")]
    public int PageNumber { get; set; } = 1;

    [BindProperty(SupportsGet = true)]
    public int PageSize { get; set; } = 20;

    /// <summary>The tab shown ("users", "roles", "audit"), kept across a post.</summary>
    [BindProperty(SupportsGet = true)]
    public string Tab { get; set; } = "users";

    /// <summary>"Dozvole po korisniku": the chosen user.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? PermUser { get; set; }

    /// <summary>Audit: only what this user did and what was done to him.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? AuditUser { get; set; }

    public IReadOnlyList<AccountAdminUserPermissions> UserPermissions { get; private set; } = [];
    public IReadOnlyDictionary<Guid, string> UserNames { get; private set; } = new Dictionary<Guid, string>();

    public AccountAdminSummary Summary { get; private set; } = new();
    public IReadOnlyList<AccountAdminUserRow> Users { get; private set; } = [];
    public IReadOnlyList<AccountAdminUserRow> PendingUsers { get; private set; } = [];
    public IReadOnlyList<AccountAdminRoleRow> AvailableRoles { get; private set; } = [];
    public IReadOnlyList<AccountAdminDispatcherOption> Dispatchers { get; private set; } = [];
    public IReadOnlyList<AccountAdminRolePermissionRow> RolePermissions { get; private set; } = [];
    public IReadOnlyList<AuditLog> RecentAuditLogs { get; private set; } = [];
    public IReadOnlyDictionary<Guid, string> AuditCities { get; private set; } = new Dictionary<Guid, string>();
    public AccountAdminPager Pager { get; private set; } = new();
    public bool MailboxesAvailable => accountAdminService.MailboxesAvailable;
    public IReadOnlySet<Guid> UsersWithMailbox { get; private set; } = new HashSet<Guid>();
    /// <summary>Sign-in data of a user created without an own address, shown once after the redirect.</summary>
    public AccountAdminSignInCard? SignInCard { get; private set; }
    public string? SignInQrSvg { get; private set; }

    [BindProperty]
    public CreateUserInput CreateUser { get; set; } = new();

    [BindProperty]
    public UpdateUserInput EditUser { get; set; } = new();

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IActionResult> OnPostToggleActiveAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!HasPermission("users.manage"))
        {
            return Forbid();
        }
        var result = await accountAdminService.ToggleActiveAsync(userId, cancellationToken).ConfigureAwait(false);
        TempData[result.Success ? "Toast.Success" : "Toast.Error"] = result.Message;
        return RedirectWithFilters();
    }

    public async Task<IActionResult> OnPostToggleLockAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!HasPermission("users.manage"))
        {
            return Forbid();
        }
        var result = await accountAdminService.ToggleLockAsync(userId, cancellationToken).ConfigureAwait(false);
        TempData[result.Success ? "Toast.Success" : "Toast.Error"] = result.Message;
        return RedirectWithFilters();
    }

    public async Task<IActionResult> OnPostSetRoleAsync(Guid userId, string roleName, bool assign, CancellationToken cancellationToken)
    {
        if (!HasPermission("roles.manage"))
        {
            return Forbid();
        }
        var result = await accountAdminService.SetRoleAsync(userId, roleName, assign, cancellationToken).ConfigureAwait(false);
        TempData[result.Success ? "Toast.Success" : "Toast.Error"] = result.Message;
        return RedirectWithFilters();
    }

    public async Task<IActionResult> OnPostToggleUserPermissionAsync(Guid userId, string permission, bool grant, CancellationToken cancellationToken)
    {
        if (!HasPermission("permissions.manage"))
        {
            return Forbid();
        }

        var result = await accountAdminService.ToggleUserPermissionAsync(userId, permission, grant, cancellationToken).ConfigureAwait(false);
        TempData[result.Success ? "Toast.Success" : "Toast.Error"] = result.Message;
        Tab = "roles";
        PermUser = userId;
        return RedirectWithFilters();
    }

    public async Task<IActionResult> OnPostTogglePermissionAsync(Guid roleId, string permission, bool grant, CancellationToken cancellationToken)
    {
        if (!HasPermission("permissions.manage"))
        {
            return Forbid();
        }
        Tab = "roles";
        var result = await accountAdminService.TogglePermissionAsync(roleId, permission, grant, cancellationToken).ConfigureAwait(false);
        TempData[result.Success ? "Toast.Success" : "Toast.Error"] = result.Message;
        return RedirectWithFilters();
    }

    public async Task<IActionResult> OnPostCreateUserAsync(CancellationToken cancellationToken)
    {
        if (!HasPermission("users.manage"))
        {
            return Forbid();
        }
        var result = await accountAdminService.CreateUserAsync(new AccountAdminCreateUserInput(
            CreateUser.DisplayName,
            CreateUser.Email,
            CreateUser.Password,
            CreateUser.PhoneNumber,
            CreateUser.RoleNames,
            CreateUser.ProfileImage,
            CreateUser.DispatcherUserId,
            CreateUser.CreateMailbox), cancellationToken).ConfigureAwait(false);
        TempData[result.Success ? "Toast.Success" : "Toast.Error"] = result.Message;
        if (result.SignIn is not null) TempData["Admin.SignIn"] = System.Text.Json.JsonSerializer.Serialize(result.SignIn);
        // Refused: the "Novi korisnik" dialog opens again with the reason in the toast.
        if (!result.Success) TempData["Admin.OpenCreate"] = true;
        return RedirectWithFilters();
    }

    public async Task<IActionResult> OnPostUpdateUserAsync(CancellationToken cancellationToken)
    {
        if (!HasPermission("users.manage"))
        {
            return Forbid();
        }
        var result = await accountAdminService.UpdateUserAsync(new AccountAdminUpdateUserInput(
            EditUser.UserId,
            EditUser.DisplayName,
            EditUser.Email,
            EditUser.Password,
            EditUser.PhoneNumber,
            EditUser.RoleNames,
            EditUser.ProfileImage), cancellationToken).ConfigureAwait(false);
        TempData[result.Success ? "Toast.Success" : "Toast.Error"] = result.Message;
        return RedirectWithFilters();
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        var dashboard = await accountAdminService
            .GetDashboardAsync(new AccountAdminQuery(Search, Status, Role, PageNumber, PageSize, AuditUser, Tab == "audit"), cancellationToken)
            .ConfigureAwait(false);


        Summary = dashboard.Summary;
        Users = dashboard.Users;
        PendingUsers = dashboard.PendingUsers;
        UserPermissions = dashboard.UserPermissions;
        UserNames = dashboard.UserNames;
        Tab = Tab is "roles" or "audit" ? Tab : "users";
        AvailableRoles = dashboard.AvailableRoles;
        Dispatchers = dashboard.Dispatchers;
        RolePermissions = dashboard.RolePermissions;
        RecentAuditLogs = dashboard.RecentAuditLogs;
        AuditCities = dashboard.AuditCities;
        Pager = dashboard.Pager;

        PageNumber = Pager.Page;
        PageSize = Pager.PageSize;
        UsersWithMailbox = await accountAdminService.UsersWithMailboxAsync(cancellationToken).ConfigureAwait(false);

        if (TempData["Admin.SignIn"] is string json && System.Text.Json.JsonSerializer.Deserialize<AccountAdminSignInCard>(json) is { } card)
        {
            SignInCard = card;
            // The phone opens the sign-in page of this server; the password is never in the code.
            SignInQrSvg = ProMapCargo.Api.Identity.TwoFactor.QrSvg($"{Request.Scheme}://{Request.Host}/login");
        }
    }

    public async Task<IActionResult> OnPostCreateMailboxAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!HasPermission("users.manage"))
        {
            return Forbid();
        }
        var result = await accountAdminService.CreateMailboxAsync(userId, cancellationToken).ConfigureAwait(false);
        TempData[result.Success ? "Toast.Success" : "Toast.Error"] = result.Message;
        return RedirectWithFilters();
    }

    private RedirectToPageResult RedirectWithFilters()
    {
        var fallbackSearch = Search ?? Request.Query["Search"].ToString();
        var fallbackStatus = string.IsNullOrWhiteSpace(Status) ? Request.Query["Status"].ToString() : Status;
        var fallbackRole = string.IsNullOrWhiteSpace(Role) ? Request.Query["Role"].ToString() : Role;

        var fallbackPage = PageNumber;
        if (fallbackPage <= 0 && int.TryParse(Request.Query["p"], out var queryPage) && queryPage > 0)
        {
            fallbackPage = queryPage;
        }

        var fallbackPageSize = PageSize;
        if ((fallbackPageSize <= 0 || fallbackPageSize > 100) && int.TryParse(Request.Query["PageSize"], out var queryPageSize) && queryPageSize > 0)
        {
            fallbackPageSize = queryPageSize;
        }

        return RedirectToPage(new
        {
            Search = fallbackSearch,
            Status = string.IsNullOrWhiteSpace(fallbackStatus) ? "all" : fallbackStatus,
            Role = string.IsNullOrWhiteSpace(fallbackRole) ? "all" : fallbackRole,
            p = fallbackPage <= 0 ? 1 : fallbackPage,
            Tab = Tab is "roles" or "audit" ? Tab : null,
            PermUser,
            AuditUser,
            PageSize = fallbackPageSize is < 5 or > 100 ? 20 : fallbackPageSize
        });
    }
}

public class CreateUserInput
{
    public string? DisplayName { get; set; }
    public string? Email { get; set; }
    public string? Password { get; set; }
    public string? PhoneNumber { get; set; }
    public List<string> RoleNames { get; set; } = [];
    public IFormFile? ProfileImage { get; set; }
    public Guid? DispatcherUserId { get; set; }
    /// <summary>Make ime.prezime.promapcargo@rajcicrados.rs on mailcow (on by default in the form).</summary>
    public bool CreateMailbox { get; set; }
}

public sealed class UpdateUserInput : CreateUserInput
{
    public Guid UserId { get; set; }
}
