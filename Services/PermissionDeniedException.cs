using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ProMapCargo.Api.Services;

/// <summary>
/// The signed-in user lacks the permission (e.g. a driver asking for the fleet). Answered with
/// 403, not 401: on 401 the phone refreshes its session and could sign the driver out.
/// </summary>
public sealed class PermissionDeniedException(string message = "Nemate pravo na ovu radnju.") : Exception(message);

/// <summary>Turns <see cref="PermissionDeniedException"/> from any API controller into 403 JSON.</summary>
public sealed class PermissionDeniedFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not PermissionDeniedException denied)
        {
            return;
        }

        context.Result = new ObjectResult(new { code = "Forbidden", message = denied.Message }) { StatusCode = StatusCodes.Status403Forbidden };
        context.ExceptionHandled = true;
    }
}
