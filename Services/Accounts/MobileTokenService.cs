using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Accounts;

public sealed class MobileTokenService
{
    private readonly ProMapCargoDbContext db;
    private readonly UserManager<ApplicationUser> userManager;
    private readonly MobileAuthOptions authOptions;

    public MobileTokenService(
        ProMapCargoDbContext db,
        UserManager<ApplicationUser> userManager,
        IOptions<MobileAuthOptions> options)
    {
        this.db = db;
        this.userManager = userManager;
        authOptions = options.Value;
    }

    public async Task<MobileLoginResponse> CreateAsync(ApplicationUser user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);

        var roles = AppRoles.WithImplied(await userManager.GetRolesAsync(user).ConfigureAwait(false)).ToArray();
        var permissions = await PermissionsAsync(user.Id, ct).ConfigureAwait(false);
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(authOptions.AccessTokenMinutes);
        var refreshTokenValue = GenerateRefreshToken();
        var refreshExpiresAt = DateTimeOffset.UtcNow.AddDays(authOptions.RefreshTokenDays);

        await RevokeOldestRefreshTokensAsync(user.Id, ct).ConfigureAwait(false);

        db.MobileRefreshTokens.Add(new MobileRefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            // Only the hash is stored: a database dump does not hand out working sessions.
            Token = HashRefreshToken(refreshTokenValue),
            ExpiresAt = refreshExpiresAt
        });

        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        return new MobileLoginResponse(
            CreateAccessToken(user, roles, permissions, expiresAt),
            expiresAt,
            refreshTokenValue,
            new MobileUserDto(
                user.Id,
                user.CompanyId,
                user.Email ?? string.Empty,
                string.IsNullOrWhiteSpace(user.DisplayName) ? user.UserName ?? user.Email ?? string.Empty : user.DisplayName,
                roles,
                permissions));
    }

    public async Task<MobileLoginResponse?> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return null;
        }

        // Tokens issued before hashing are stored as plain text: still accepted once, then
        // replaced by a hashed one, so the phones do not have to sign in again.
        var hash = HashRefreshToken(refreshToken);
        var existingToken = await db.MobileRefreshTokens
            .Include(x => x.User)
            .FirstOrDefaultAsync(x => x.Token == hash || x.Token == refreshToken, ct)
            .ConfigureAwait(false);

        if (existingToken is null || existingToken.User is null || !existingToken.User.IsActive)
        {
            return null;
        }

        if (existingToken.User.LockoutEnd > DateTimeOffset.UtcNow)
        {
            return null;
        }

        if (existingToken.RevokedAt.HasValue || existingToken.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            return null;
        }

        // Every role taken away: the account waits for an administrator again.
        if ((await userManager.GetRolesAsync(existingToken.User).ConfigureAwait(false)).Count == 0)
        {
            return null;
        }

        existingToken.RevokedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);

        return await CreateAsync(existingToken.User, ct).ConfigureAwait(false);
    }

    private static string HashRefreshToken(string token) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));

    // An account may be signed in on several devices at once (a dispatcher's phone and tablet):
    // signing in on one must not end the session on the other. Only the oldest sessions go
    // when there are more than MaxDevices - 1 already; a refresh revokes just its own token.
    private const int MaxDevices = 5;

    private async Task RevokeOldestRefreshTokensAsync(Guid userId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var tokens = await db.MobileRefreshTokens
            .Where(x => x.UserId == userId && !x.RevokedAt.HasValue && x.ExpiresAt > now)
            .OrderByDescending(x => x.ExpiresAt)
            .Skip(MaxDevices - 1)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        foreach (var token in tokens)
        {
            token.RevokedAt = now;
        }
    }

    // Same permissions as the web sign-in (IdentityClaimsFactory): the API checks them for the phone too.
    private async Task<string[]> PermissionsAsync(Guid userId, CancellationToken ct)
    {
        var roleIds = db.UserRoles.Where(x => x.UserId == userId).Select(x => x.RoleId);
        var fromRoles = await db.RolePermissions.AsNoTracking()
            .Where(x => roleIds.Contains(x.RoleId))
            .Select(x => x.Permission)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        // Permissions given to the user himself (administration, "Dozvole po korisniku").
        var direct = await db.UserClaims.AsNoTracking()
            .Where(x => x.UserId == userId && x.ClaimType == AccountAdminService.PermissionClaim && x.ClaimValue != null)
            .Select(x => x.ClaimValue!)
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return fromRoles.Concat(direct).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private string CreateAccessToken(ApplicationUser user, IReadOnlyList<string> roles, IReadOnlyList<string> permissions, DateTimeOffset expiresAt)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.UserName ?? user.Email ?? string.Empty),
            new(ClaimTypes.Email, user.Email ?? string.Empty)
        };

        if (user.CompanyId.HasValue)
        {
            claims.Add(new Claim("company_id", user.CompanyId.Value.ToString()));
        }

        if (!string.IsNullOrWhiteSpace(user.DisplayName))
        {
            claims.Add(new Claim("display_name", user.DisplayName));
        }

        foreach (var role in roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        foreach (var permission in permissions.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            claims.Add(new Claim("permission", permission));
        }

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(authOptions.SigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: authOptions.Issuer,
            audience: authOptions.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: expiresAt.UtcDateTime,
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static string GenerateRefreshToken()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes);
    }
}
