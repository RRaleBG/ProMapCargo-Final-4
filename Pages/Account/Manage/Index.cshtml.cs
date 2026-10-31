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

[Authorize]
public sealed class IndexModel(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IAccountAdminService accounts,
    ProMapCargoDbContext db,
    FileStorageService fileStorageService) : PageModel
{
    private static readonly string[] AllowedImageTypes = ["image/jpeg", "image/png", "image/webp"];
    public ApplicationUser CurrentUser { get; private set; } = null!;
    public string? CompanyName { get; private set; }
    public IReadOnlyList<string> Roles { get; private set; } = [];
    public IReadOnlyList<string> Permissions { get; private set; } = [];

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

        if (ProfileImage is null || ProfileImage.Length is <= 0 or > 5 * 1024 * 1024 ||
            !AllowedImageTypes.Contains(ProfileImage.ContentType, StringComparer.OrdinalIgnoreCase))
        {
            TempData["Toast.Error"] = "Slika mora biti JPG, PNG ili WEBP i manja od 5 MB.";
            return RedirectToPage();
        }

        var extension = Path.GetExtension(ProfileImage.FileName).ToLowerInvariant();
        if (extension is not ".jpg" and not ".jpeg" and not ".png" and not ".webp")
        {
            TempData["Toast.Error"] = "Nepodržan format slike.";
            return RedirectToPage();
        }

        if (user.CompanyId is not Guid companyId)
        {
            TempData["Toast.Error"] = "Korisnik nema dodeljenu kompaniju.";
            return RedirectToPage();
        }

        var stored = await fileStorageService.SaveAsync(ProfileImage, companyId, HttpContext.RequestAborted);
        if (stored is null)
        {
            TempData["Toast.Error"] = "Slika nije sačuvana.";
            return RedirectToPage();
        }

        user.ProfileImageUrl = stored.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            ? $"/api/files/{stored.Id}/inline"
            : $"/api/files/{stored.Id}";
        await userManager.UpdateAsync(user);
        await signInManager.RefreshSignInAsync(user);
        TempData["Toast.Success"] = "Profilna slika je sačuvana.";
        return RedirectToPage();
    }

    private async Task LoadAsync(ApplicationUser user)
    {
        CurrentUser = user;
        CompanyName = user.CompanyId is Guid companyId
            ? await db.Companies.AsNoTracking().Where(x => x.Id == companyId).Select(x => x.Name).FirstOrDefaultAsync()
            : null;
        Roles = (await userManager.GetRolesAsync(user)).Order(StringComparer.OrdinalIgnoreCase).ToList();
        Permissions = User.FindAll("permission").Select(x => x.Value).Distinct().Order(StringComparer.Ordinal).ToList();
    }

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
