using System.Text.Json.Serialization;

namespace ProMapCargo.Api.Models;

/// <param name="Code">The authenticator code (or a recovery code) of an account with two-step sign-in; new optional field.</param>
public sealed record MobileLoginRequest(
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("password")] string Password,
    [property: JsonPropertyName("code")] string? Code = null);

public sealed record MobileRefreshTokenRequest(
    [property: JsonPropertyName("refreshToken")] string RefreshToken);

public sealed record MobileLoginResponse(
    [property: JsonPropertyName("accessToken")] string AccessToken,
    [property: JsonPropertyName("expiresAt")] DateTimeOffset ExpiresAt,
    [property: JsonPropertyName("refreshToken")] string RefreshToken,
    [property: JsonPropertyName("user")] MobileUserDto User);

public sealed record MobileUserDto(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("companyId")] Guid? CompanyId,
    [property: JsonPropertyName("email")] string Email,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("roles")] IReadOnlyList<string> Roles,
    // What the account may do (role permissions); the phone shows only these screens.
    [property: JsonPropertyName("permissions")] IReadOnlyList<string> Permissions);
