using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ProMapCargo.Api.Pages.Privatnost;

/// <summary>
/// /privatnost: the public privacy policy of the ProMap Cargo app (the URL Google Play asks for).
/// Who publishes the app and how to reach them comes from configuration, section PrivacyPolicy
/// (Publisher, Address, Email, UpdatedOn), so the same text serves every installation.
/// </summary>
[AllowAnonymous]
public sealed class IndexModel(IConfiguration configuration) : PageModel
{
    public string Publisher { get; private set; } = "";
    public string Address { get; private set; } = "";
    public string Email { get; private set; } = "";
    public string UpdatedOn { get; private set; } = "";

    public void OnGet()
    {
        var section = configuration.GetSection("PrivacyPolicy");
        Publisher = Value(section["Publisher"], "PrivacyPolicy:Publisher");
        Address = Value(section["Address"], "PrivacyPolicy:Address");
        Email = Value(section["Email"], "PrivacyPolicy:Email");
        UpdatedOn = Value(section["UpdatedOn"], "PrivacyPolicy:UpdatedOn");
        Response.Headers.CacheControl = "public, max-age=3600";
    }

    // An unset value stays visible as the key to set, never as made-up contact data.
    private static string Value(string? value, string key)
        => string.IsNullOrWhiteSpace(value) ? $"[podesiti {key}]" : value.Trim();
}
