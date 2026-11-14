using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ProMapCargo.Api.Infrastructure.Web;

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
