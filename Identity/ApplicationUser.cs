using Microsoft.AspNetCore.Identity;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Identity;

public sealed class ApplicationUser : IdentityUser<Guid>
{
    public Guid? CompanyId { get; set; }
    public string DisplayName { get; set; } = "";
    public string? ProfileImageUrl { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Company? Company { get; set; }
}

public sealed class ApplicationRole : IdentityRole<Guid>
{
}

/// <summary>A permission granted to a role; IdentityClaimsFactory turns them into "permission" claims.</summary>
public sealed class RolePermission
{
    public Guid RoleId { get; set; }
    public string Permission { get; set; } = "";
    public ApplicationRole? Role { get; set; }
}
