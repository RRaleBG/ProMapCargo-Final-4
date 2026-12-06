using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ProMapCargo.Api.Services;

namespace ProMapCargo.Api.Pages.Messages;

/// <summary>
/// /messages: private messages with everyone in the company, the same conversations as the
/// app's "Poruke" (IUserMessageService). The server renders the contact list and the open
/// conversation; js/pages/messages-index.js only opens another conversation (handler
/// Conversation), sends (handler Send) and reloads the conversation when SignalR says a
/// message arrived or was read.
/// </summary>
// Sending a phone video (up to 50 MB) from the page: above Kestrel's 30 MB default.
[RequestSizeLimit(Services.Files.FileStorageService.MaxVideoBytes + 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = Services.Files.FileStorageService.MaxVideoBytes + 1024 * 1024)]
public sealed class IndexModel(IUserMessageService messages) : PageModel
{
    public IReadOnlyList<MessageContact> Contacts { get; private set; } = [];

    public MessageContact? Selected { get; private set; }

    public IReadOnlyList<DirectMessageDto> Conversation { get; private set; } = [];

    public Guid? MyUserId => Guid.TryParse(User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var id) ? id : null;

    public async Task OnGetAsync(Guid? user, CancellationToken ct)
    {
        Contacts = await messages.ContactsAsync(ct);
        if (user is Guid chosen)
        {
            await OpenAsync(chosen, ct);
        }
    }

    /// <summary>The conversation with one person (opened or reloaded live), marked as read.</summary>
    public async Task<IActionResult> OnGetConversationAsync(Guid user, CancellationToken ct)
    {
        Contacts = await messages.ContactsAsync(ct);
        await OpenAsync(user, ct);
        return Selected is null ? NotFound() : Partial("_Conversation", this);
    }

    /// <summary>The contact list (unread counts and last messages changed).</summary>
    public async Task<IActionResult> OnGetContactsAsync(Guid? user, CancellationToken ct)
    {
        Contacts = await messages.ContactsAsync(ct);
        Selected = Contacts.FirstOrDefault(x => x.UserId == user);
        return Partial("_Contacts", this);
    }

    /// <summary>Sends a text and/or a file (photo, video or PDF); answers with the updated conversation.</summary>
    public async Task<IActionResult> OnPostSendAsync(Guid user, string? text, IFormFile? file, CancellationToken ct)
    {
        try
        {
            if (file is { Length: > 0 })
            {
                await messages.SendFileAsync(user, file, text, ct);
            }
            else
            {
                await messages.SendAsync(user, text, ct);
            }
        }
        catch (Exception ex) when (ex is ValidationException or NotFoundException or PermissionDeniedException)
        {
            if (!IsAjax) TempData["Toast.Error"] = ex.Message;
            return IsAjax ? BadRequest(new { message = ex.Message }) : RedirectToPage(new { user });
        }

        if (!IsAjax) return RedirectToPage(new { user });
        Contacts = await messages.ContactsAsync(ct);
        await OpenAsync(user, ct);
        return Partial("_Conversation", this);
    }

    private bool IsAjax => Request.Headers.XRequestedWith == "XMLHttpRequest";

    private async Task OpenAsync(Guid user, CancellationToken ct)
    {
        Selected = Contacts.FirstOrDefault(x => x.UserId == user);
        if (Selected is null) return;
        Conversation = await messages.ConversationAsync(user, ct);
        if (Selected.Unread > 0)
        {
            await messages.ReadAsync(user, ct);
            Selected = Selected with { Unread = 0 };
            Contacts = Contacts.Select(x => x.UserId == user ? Selected : x).ToList();
        }
    }

    public static string Initials(string name)
        => string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(part => char.ToUpperInvariant(part[0])));
}
