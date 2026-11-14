using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ProMapCargo.Api.Infrastructure.Web;

/// <summary>
/// The services report outcomes as exceptions, the API answers them the same way everywhere:
/// { code, message } with 400 / 401 / 404 / 409 (403 is PermissionDeniedFilter).
/// </summary>
public sealed class ServiceExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        (int Status, object? Body)? result = context.Exception switch
        {
            NotFoundException e => (StatusCodes.Status404NotFound, new { code = e.Code, message = e.Message }),
            ConflictException e => (StatusCodes.Status409Conflict, new { code = e.Code, message = e.Message }),
            ValidationException e => (StatusCodes.Status400BadRequest, new { code = e.Code, message = e.Message }),
            UnauthorizedAccessException => (StatusCodes.Status401Unauthorized, null),
            _ => null,
        };

        if (result is not { } r)
        {
            return;
        }

        context.Result = r.Body is null ? new StatusCodeResult(r.Status) : new ObjectResult(r.Body) { StatusCode = r.Status };
        context.ExceptionHandled = true;
    }
}
