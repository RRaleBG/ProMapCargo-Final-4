using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ProMapCargo.Api.Infrastructure;

/// <summary>
/// CSRF guard for the JSON API when the browser sends the sign-in cookie: a POST/PUT/PATCH/DELETE
/// must carry the antiforgery token (header X-CSRF-TOKEN, added by wwwroot/js/core/csrf.js).
/// The phone authenticates with a bearer token, which another site cannot send, so it is not checked.
/// </summary>
public sealed class ApiAntiforgeryFilter(IAntiforgery antiforgery) : IAsyncAuthorizationFilter
{
    public const string HeaderName = "X-CSRF-TOKEN";

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var request = context.HttpContext.Request;

        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method))
        {
            return;
        }

        if (request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            !request.Cookies.ContainsKey(Identity.IdentityServiceCollectionExtensions.CookieName))
        {
            return;
        }

        try
        {
            await antiforgery.ValidateRequestAsync(context.HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            context.Result = new Microsoft.AspNetCore.Mvc.ObjectResult(new { code = "Antiforgery", message = "Sesija je istekla. Osvežite stranicu." })
            {
                StatusCode = StatusCodes.Status400BadRequest
            };
        }
    }
}
