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
