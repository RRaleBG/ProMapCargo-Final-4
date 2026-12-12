using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services.Mail;

namespace ProMapCargo.Api.Pages.Mail;

/// <summary>
/// /mail: the user's own mail accounts (Moj nalog · Mail nalozi) in one place: folders, list,
/// reader and compose. Separate from Poruke (the company's private chat). The server renders
/// the frame; js/pages/mail-index.js loads lists and messages from api/mail.
/// </summary>
public sealed class IndexModel(MailReadService mail) : PageModel
{
    public IReadOnlyList<MailAccountSummary> Accounts { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct) => Accounts = await mail.AccountsAsync(ct);
}
