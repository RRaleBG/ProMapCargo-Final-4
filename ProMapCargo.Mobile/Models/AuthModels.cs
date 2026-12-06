using System.Text.Json.Serialization;

namespace ProMapCargo.Mobile.Models
{
    /// <param name="Code">The authenticator code of an account with two-step sign-in (asked for when the server says TwoFactorRequired).</param>
    public sealed record LoginRequest(
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("password")] string Password,
        [property: JsonPropertyName("code"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Code = null);

    public sealed record LoginResponse(
        [property: JsonPropertyName("accessToken")] string AccessToken,
        [property: JsonPropertyName("expiresAt")] DateTimeOffset ExpiresAt,
        [property: JsonPropertyName("refreshToken")] string RefreshToken,
        [property: JsonPropertyName("user")] MobileUser User);

    public sealed record MobileUser(
        [property: JsonPropertyName("id")] Guid Id,
        [property: JsonPropertyName("companyId")] Guid? CompanyId,
        [property: JsonPropertyName("email")] string Email,
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("roles")] IReadOnlyList<string> Roles,
        [property: JsonPropertyName("permissions")] IReadOnlyList<string>? Permissions = null);

    public sealed record RefreshTokenRequest(
        [property: JsonPropertyName("refreshToken")] string RefreshToken);
}
