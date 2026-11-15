using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using ProMapCargo.Api.Data;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Pages.Account.Manage;

/// <summary>
/// "Moj nalog": the signed-in user's own data, photo, security (password, phones signed in,
/// other web sessions) and what the account may do. What else is shown depends on the role:
/// a driver sees his profile, documents and vehicle; an administrator or Master the company
/// with its accounts and the registrations that wait for approval.
/// </summary>
[Authorize]
public sealed class IndexModel(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IAccountAdminService accounts,
    ProMapCargoDbContext db,
    FileStorageService fileStorageService) : PageModel
{
    private static readonly string[] AllowedImageTypes = ["image/jpeg", "image/png", "image/webp"];
    private const long MaxImageBytes = 5 * 1024 * 1024;

    public ApplicationUser CurrentUser { get; private set; } = null!;
    public string? CompanyName { get; private set; }
    public IReadOnlyList<string> Roles { get; private set; } = [];
    public IReadOnlyList<string> Permissions { get; private set; } = [];

    /// <summary>The highest role of the account ("Master", "Administrator", ...), for the badge and the texts.</summary>
    public string TopRole { get; private set; } = "";
    public bool IsMaster => TopRole == AppRoles.Master;
    public bool IsAdministrator => TopRole is AppRoles.Master or AppRoles.Administrator;

    /// <summary>The driver profile linked to the account, or null.</summary>
    public DriverCard? Driver { get; private set; }

    /// <summary>The company in numbers, for an administrator or Master.</summary>
    public CompanyCard? Company { get; private set; }

    /// <summary>Phones and tablets signed in with this account (one entry per sign-in that is still valid).</summary>
    public IReadOnlyList<PhoneSession> PhoneSessions { get; private set; } = [];

    [BindProperty]
    public ProfileInput Input { get; set; } = new();

    [BindProperty]
    public IFormFile? ProfileImage { get; set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        Input = new ProfileInput
        {
            DisplayName = user.DisplayName,
            Email = user.Email ?? "",
            PhoneNumber = user.PhoneNumber
        };
        await LoadAsync(user);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        if (!ModelState.IsValid)
        {
            await LoadAsync(user);
            return Page();
        }

        var result = await accounts.UpdateOwnProfileAsync(user, Input.DisplayName, Input.Email, Input.PhoneNumber, HttpContext.RequestAborted);
        if (!result.Success)
        {
            ModelState.AddModelError(string.Empty, result.Message);
            await LoadAsync(user);
            return Page();
        }

        // New name and e-mail in the cookie, so the header shows them right away.
        await signInManager.RefreshSignInAsync(user);
        TempData["Toast.Success"] = result.Message;
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostProfileImageAsync()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        if (ProfileImage is null || ProfileImage.Length <= 0)
        {
            TempData["Toast.Error"] = "Izaberite sliku.";
            return RedirectToPage();
        }

        // Phones often send no type or "application/octet-stream": the extension and the
        // file's first bytes (checked by the storage) decide, not the browser's label.
        var extension = Path.GetExtension(ProfileImage.FileName).ToLowerInvariant();
        var typeKnown = AllowedImageTypes.Contains(ProfileImage.ContentType, StringComparer.OrdinalIgnoreCase);
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".webp") || (!typeKnown && !string.IsNullOrEmpty(ProfileImage.ContentType) && ProfileImage.ContentType != "application/octet-stream"))
        {
            TempData["Toast.Error"] = "Slika mora biti JPG, PNG ili WEBP.";
            return RedirectToPage();
        }

        if (ProfileImage.Length > MaxImageBytes)
        {
            TempData["Toast.Error"] = "Slika može imati najviše 5 MB.";
            return RedirectToPage();
        }

        if (user.CompanyId is not Guid companyId)
        {
            TempData["Toast.Error"] = "Nalog još nije dodeljen firmi, pa slika nema gde da se sačuva.";
            return RedirectToPage();
        }

        StoredFile? stored;
        try
        {
            stored = await fileStorageService.SaveAsync(ProfileImage, companyId, HttpContext.RequestAborted);
        }
        catch (ArgumentException ex)
        {
            // The storage refused the file (type, size, content that is not the image it claims to be).
            TempData["Toast.Error"] = ex.Message;
            return RedirectToPage();
        }

        if (stored is null)
        {
            TempData["Toast.Error"] = "Slika nije sačuvana.";
            return RedirectToPage();
        }

        // The file's record and the user's link to it are saved together.
        user.ProfileImageUrl = $"/api/files/{stored.Id}/inline";
        var update = await userManager.UpdateAsync(user);
        if (!update.Succeeded)
        {
            TempData["Toast.Error"] = string.Join("; ", update.Errors.Select(x => x.Description));
            return RedirectToPage();
        }

        await signInManager.RefreshSignInAsync(user);
        TempData["Toast.Success"] = "Profilna slika je sačuvana.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostRemoveImageAsync()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        user.ProfileImageUrl = null;
        await userManager.UpdateAsync(user);
        await signInManager.RefreshSignInAsync(user);
        TempData["Toast.Success"] = "Profilna slika je uklonjena.";
        return RedirectToPage();
    }

    /// <summary>Signs every phone and tablet out of this account (their next request asks for the password).</summary>
    public async Task<IActionResult> OnPostSignOutPhonesAsync()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        var now = DateTimeOffset.UtcNow;
        var tokens = await db.MobileRefreshTokens
            .Where(x => x.UserId == user.Id && x.RevokedAt == null && x.ExpiresAt > now)
            .ToListAsync(HttpContext.RequestAborted);
        foreach (var token in tokens)
        {
            token.RevokedAt = now;
        }

        await db.SaveChangesAsync(HttpContext.RequestAborted);
        TempData["Toast.Success"] = tokens.Count == 0
            ? "Nijedan telefon nije bio prijavljen."
            : $"Odjavljeno uređaja: {tokens.Count}. Telefon traži lozinku čim mu istekne trenutni pristup (najviše 8 sati).";
        return RedirectToPage();
    }

    /// <summary>Ends this account's web sessions in other browsers; this one stays signed in.</summary>
    public async Task<IActionResult> OnPostSignOutOtherSessionsAsync()
    {
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }

        await userManager.UpdateSecurityStampAsync(user);
        await signInManager.RefreshSignInAsync(user);
        TempData["Toast.Success"] = "Ostale web sesije su odjavljene (u roku od jednog minuta).";
        return RedirectToPage();
    }

    private async Task LoadAsync(ApplicationUser user)
    {
        var ct = HttpContext.RequestAborted;
        CurrentUser = user;
        CompanyName = user.CompanyId is Guid companyId
            ? await db.Companies.AsNoTracking().Where(x => x.Id == companyId).Select(x => x.Name).FirstOrDefaultAsync(ct)
            : null;

        var roles = await userManager.GetRolesAsync(user);
        // Highest first, as in AppRoles.Assignable read backwards; other roles after them.
        Roles = roles
            .OrderByDescending(role => AppRoles.Assignable.ToList().IndexOf(role))
            .ThenBy(role => role, StringComparer.OrdinalIgnoreCase)
            .ToList();
        TopRole = Roles.FirstOrDefault() ?? "";
        Permissions = User.FindAll("permission").Select(x => x.Value).Distinct().Order(StringComparer.Ordinal).ToList();

        var now = DateTimeOffset.UtcNow;
        PhoneSessions = await db.MobileRefreshTokens.AsNoTracking()
            .Where(x => x.UserId == user.Id && x.RevokedAt == null && x.ExpiresAt > now)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new PhoneSession(x.CreatedAt, x.ExpiresAt))
            .ToListAsync(ct);

        if (user.CompanyId is not Guid company)
        {
            return;
        }

        var driver = await db.Drivers.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == company && x.UserId == user.Id, ct);
        if (driver is not null)
        {
            var today = DateOnly.FromDateTime(DisplayFormat.Local(now).Date);
            var vehicle = driver.CurrentVehicleId is Guid vehicleId
                ? await db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == company && x.Id == vehicleId, ct)
                : null;
            Driver = new DriverCard(
                driver.Id,
                driver.EmployeeNumber,
                driver.LicenseNumber,
                driver.LicenseCategories,
                driver.HireDate,
                vehicle is null ? null : string.Join(" · ", new[] { vehicle.Registration, vehicle.Make, vehicle.Model }.Where(x => !string.IsNullOrWhiteSpace(x))),
                await db.Trips.AsNoTracking().CountAsync(x => x.CompanyId == company && x.DriverId == driver.Id && x.Status == TripStatus.Completed, ct),
                await db.Trips.AsNoTracking().CountAsync(x => x.CompanyId == company && x.DriverId == driver.Id && (x.Status == TripStatus.Active || x.Status == TripStatus.Paused), ct),
                [
                    DriverDocument.Of("Vozačka dozvola", driver.LicenseNumber, driver.LicenseExpiry, true, today),
                    DriverDocument.Of("Kod 95", null, driver.Code95Expiry, true, today),
                    DriverDocument.Of("Tahograf kartica", driver.TachographCardNumber, driver.TachographCardExpiry, true, today),
                    DriverDocument.Of("Lekarski pregled", null, driver.MedicalExpiry, true, today),
                    DriverDocument.Of("ADR", null, driver.AdrExpiry, false, today),
                ]);
        }

        if (IsAdministrator)
        {
            var users = db.Users.AsNoTracking();
            Company = new CompanyCard(
                await users.CountAsync(x => x.CompanyId == company, ct),
                await users.CountAsync(x => x.CompanyId == company && x.IsActive, ct),
                await users.CountAsync(x => x.CompanyId == null && !db.UserRoles.Any(role => role.UserId == x.Id), ct),
                await db.Drivers.AsNoTracking().CountAsync(x => x.CompanyId == company, ct),
                await db.Vehicles.AsNoTracking().CountAsync(x => x.CompanyId == company, ct));
        }
    }

    /// <summary>The driver profile of the account, as the driver may see it.</summary>
    public sealed record DriverCard(
        Guid Id,
        string? EmployeeNumber,
        string? LicenseNumber,
        string? LicenseCategories,
        DateOnly? HireDate,
        string? Vehicle,
        int CompletedTrips,
        int RunningTrips,
        IReadOnlyList<DriverDocument> Documents);

    public sealed record CompanyCard(int Users, int ActiveUsers, int PendingApprovals, int Drivers, int Vehicles);

    public sealed record PhoneSession(DateTimeOffset SignedInAt, DateTimeOffset ValidUntil);

    public sealed class ProfileInput
    {
        [Required(ErrorMessage = "Ime i prezime je obavezno.")]
        [StringLength(120, ErrorMessage = "Ime i prezime može imati najviše 120 karaktera.")]
        [Display(Name = "Ime i prezime")]
        public string DisplayName { get; set; } = "";

        [Required(ErrorMessage = "Email je obavezan.")]
        [EmailAddress(ErrorMessage = "Email nije ispravan.")]
        [StringLength(256)]
        [Display(Name = "Email")]
        public string Email { get; set; } = "";

        [Phone(ErrorMessage = "Telefon nije ispravan.")]
        [StringLength(40)]
        [Display(Name = "Telefon")]
        public string? PhoneNumber { get; set; }
    }
}
