using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ProMapCargo.Api.Services;

/// <summary>Something the request names does not exist (or belongs to another company): 404.</summary>
public sealed class NotFoundException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>The request is valid but the current state does not allow it: 409.</summary>
public sealed class ConflictException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>A field of the request is missing or wrong: 400.</summary>
public sealed class ValidationException(string message, string code = "ValidationError") : ArgumentException(message)
{
    public string Code { get; } = code;
}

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
