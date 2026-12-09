using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ProMapCargo.Api.Infrastructure.Web;

/// <summary>
/// The action needs one of the permissions (Administrator has all). Not signed in: 401;
/// signed in without the permission (e.g. a driver on a fleet API): 403, so the phone does
/// not take it for an expired session.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class RequirePermissionAttribute(params string[] anyOf) : Attribute, IAuthorizationFilter
{
    public IReadOnlyList<string> AnyOf { get; } = anyOf;

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            context.Result = new UnauthorizedObjectResult(new { code = "Unauthorized", message = "Prijavite se." });
            return;
        }

        if (user.IsInRole("Administrator")
            || (user.IsInRole("Accountant") && AnyOf.Contains("finance.manage"))
            || AnyOf.Any(permission => user.HasClaim("permission", permission)))
        {
            return;
        }

        context.Result = new ObjectResult(new { code = "Forbidden", message = "Nemate pravo na ovu radnju." }) { StatusCode = StatusCodes.Status403Forbidden };
    }
}
