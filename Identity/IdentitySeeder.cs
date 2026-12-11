using Microsoft.AspNetCore.Identity;

namespace ProMapCargo.Api.Identity;

/// <summary>
/// Development accounts with well-known passwords. Program.cs runs it only in Development or
/// when Seed:Enabled=true is set explicitly (docker-compose sets it).
/// </summary>
public static class IdentitySeeder
{
    public const string AdministratorEmail = "admin@admin.com";
    public const string DriverEmail = "vozac@vozac.com";
    public const string DispatcherEmail = "dispatch@dispatch.com";
    public const string MasterEmail = "master@master.com";

    private const string AdministratorRole = "Administrator";

    public static async Task SeedAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        foreach (var role in AppRoles.Assignable)
        {
            if (!await roleManager.RoleExistsAsync(role).ConfigureAwait(false))
            {
                Check(await roleManager.CreateAsync(new ApplicationRole { Name = role }).ConfigureAwait(false), $"seed role '{role}'");
            }
        }

        var admin = await EnsureUserAsync(userManager, AdministratorEmail, "Admin123!", "System Administrator").ConfigureAwait(false);
        await EnsureRoleAsync(userManager, admin, AdministratorRole).ConfigureAwait(false);

        // The other development accounts work in the administrator's company.
        (string Email, string Password, string Name, string Role)[] accounts =
        [
            (MasterEmail, "Master123!", "Master", AppRoles.Master),
            (DispatcherEmail, "Dispatch123!", "Dispečer ProMap Cargo", AppRoles.Dispatcher),
            (DriverEmail, "Vozac123!", "Vozač ProMap Cargo", AppRoles.Driver),
        ];
        foreach (var (email, password, name, role) in accounts)
        {
            var user = await EnsureUserAsync(userManager, email, password, name).ConfigureAwait(false);
            if (user.CompanyId is null && admin.CompanyId is not null)
            {
                user.CompanyId = admin.CompanyId;
                Check(await userManager.UpdateAsync(user).ConfigureAwait(false), $"put '{email}' into the administrator's company");
            }

            await EnsureRoleAsync(userManager, user, role).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Production start without seeding: when no administrator exists yet and both
    /// Bootstrap:AdminEmail and Bootstrap:AdminPassword are set (.env on the server), creates that
    /// one administrator. Never touches an existing account; remove the two values after the first start.
    /// </summary>
    public static async Task BootstrapAdministratorAsync(IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        var email = configuration["Bootstrap:AdminEmail"]?.Trim();
        var password = configuration["Bootstrap:AdminPassword"];
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
        {
            return;
        }

        await using var scope = services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        if ((await userManager.GetUsersInRoleAsync(AdministratorRole).ConfigureAwait(false)).Count > 0)
        {
            logger.LogInformation("Bootstrap administrator skipped: an administrator exists. Remove Bootstrap__AdminEmail/Bootstrap__AdminPassword.");
            return;
        }

        foreach (var role in AppRoles.Assignable)
        {
            if (!await roleManager.RoleExistsAsync(role).ConfigureAwait(false))
            {
                Check(await roleManager.CreateAsync(new ApplicationRole { Name = role }).ConfigureAwait(false), $"create role '{role}'");
            }
        }

        if (await userManager.FindByEmailAsync(email).ConfigureAwait(false) is not null)
        {
            logger.LogWarning("Bootstrap administrator skipped: the account {Email} exists already (give it the role in Korisnici i pristup).", email);
            return;
        }

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = "Administrator",
            IsActive = true,
        };
        Check(await userManager.CreateAsync(user, password).ConfigureAwait(false), $"create administrator '{email}'");
        await EnsureRoleAsync(userManager, user, AdministratorRole).ConfigureAwait(false);
        logger.LogWarning("Bootstrap administrator {Email} created. Sign in, set up 2FA, then remove Bootstrap__AdminEmail/Bootstrap__AdminPassword.", email);
    }
    private static async Task EnsureRoleAsync(UserManager<ApplicationUser> userManager, ApplicationUser user, string role)
    {
        if (!await userManager.IsInRoleAsync(user, role).ConfigureAwait(false))
        {
            Check(await userManager.AddToRoleAsync(user, role).ConfigureAwait(false), $"assign role '{role}' to '{user.Email}'");
        }
    }

    /// <summary>Creates the account, or makes an existing one active with the seeded name and password.</summary>
    private static async Task<ApplicationUser> EnsureUserAsync(UserManager<ApplicationUser> userManager, string email, string password, string displayName)
    {
        var user = await userManager.FindByEmailAsync(email).ConfigureAwait(false)
                   ?? await userManager.FindByNameAsync(email).ConfigureAwait(false);

        if (user is null)
        {
            user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                DisplayName = displayName,
                IsActive = true
            };

            Check(await userManager.CreateAsync(user, password).ConfigureAwait(false), $"seed user '{email}'");
            return user;
        }

        if (!string.Equals(user.UserName, email, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(user.Email, email, StringComparison.OrdinalIgnoreCase) ||
            !user.IsActive)
        {
            user.UserName = email;
            user.Email = email;
            user.IsActive = true;
            Check(await userManager.UpdateAsync(user).ConfigureAwait(false), $"update seeded user '{email}'");
        }

        if (!await userManager.CheckPasswordAsync(user, password).ConfigureAwait(false))
        {
            var token = await userManager.GeneratePasswordResetTokenAsync(user).ConfigureAwait(false);
            Check(await userManager.ResetPasswordAsync(user, token, password).ConfigureAwait(false), $"reset password of '{email}'");
        }

        return user;
    }

    private static void Check(IdentityResult result, string action)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Failed to {action}: {string.Join("; ", result.Errors.Select(x => x.Description))}");
        }
    }
}
