using System.Security.Claims;

namespace ProMapCargo.Api.Identity;

/// <summary>
/// The roles of the system, highest first. An account without any role is waiting for an
/// administrator: it can sign in, but sees nothing of the system until a role is given.
/// </summary>
public static class AppRoles
{
    /// <summary>Above the administrators: everything an Administrator may do, plus giving and taking the Master and Administrator roles and changing other administrators.</summary>
    public const string Master = "Master";
    public const string Administrator = "Administrator";
    public const string Dispatcher = "Dispatcher";
    public const string Driver = "Driver";
    public const string Accountant = "Accountant";

    /// <summary>Policy: signed in, with or without a role. Only the waiting page and sign-out use it.</summary>
    public const string SignedInPolicy = "SignedIn";

    /// <summary>Where an account without a role lands.</summary>
    public const string PendingPath = "/Account/Pending";

    /// <summary>The roles an administrator chooses from when approving an account, lowest first.</summary>
    public static readonly IReadOnlyList<string> Assignable = [Driver, Dispatcher, Accountant, Administrator, Master];

    public static string Label(string role) => role switch
    {
        Master => "Master",
        Administrator => "Administrator",
        Dispatcher => "Dispečer",
        Driver => "Vozač",
        Accountant => "Računovođa",
        "Moderator" => "Moderator",
        _ => role,
    };

    /// <summary>Signed in and given at least one role (cookie or phone token).</summary>
    public static bool IsApproved(ClaimsPrincipal user)
        => user.Identity?.IsAuthenticated == true && user.Claims.Any(claim => claim.Type == ClaimTypes.Role);

    /// <summary>
    /// A Master is an Administrator too, so every existing Administrator check lets him through;
    /// what only a Master may do is checked against the Master role itself.
    /// </summary>
    public static IReadOnlyList<string> WithImplied(IEnumerable<string> roles)
    {
        var list = roles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Contains(Master, StringComparer.OrdinalIgnoreCase) && !list.Contains(Administrator, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(Administrator);
        }

        return list;
    }
}
