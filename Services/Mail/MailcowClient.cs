using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace ProMapCargo.Api.Services.Mail;

public sealed class MailcowException(string message) : Exception(message);

/// <summary>
/// mailcow's REST API (X-API-Key, read-write key allowed only from the server): creates the
/// users' ProMap mailboxes and turns them off when a user is deactivated. mailcow answers
/// 200 with [{ "type": "danger", "msg": [...] }] on errors.
/// </summary>
public sealed class MailcowClient(HttpClient http, IOptions<MailOptions> options)
{
    private readonly MailOptions mail = options.Value;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(mail.Mailcow.BaseUrl) && !string.IsNullOrWhiteSpace(mail.Mailcow.ApiKey);

    public Task AddMailboxAsync(string localPart, string name, string password, int quotaMb, CancellationToken ct)
        => PostAsync("api/v1/add/mailbox", new Dictionary<string, object>
        {
            ["local_part"] = localPart,
            ["domain"] = mail.BoxDomain,
            ["name"] = name,
            ["password"] = password,
            ["password2"] = password,
            ["quota"] = quotaMb.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["active"] = "1",
            ["force_pw_update"] = "0",
            ["tls_enforce_in"] = "1",
            ["tls_enforce_out"] = "1",
        }, ct);

    public Task SetActiveAsync(string address, bool active, CancellationToken ct)
        => PostAsync("api/v1/edit/mailbox", new Dictionary<string, object>
        {
            ["items"] = new[] { address },
            ["attr"] = new Dictionary<string, string> { ["active"] = active ? "1" : "0" },
        }, ct);

    public Task SetPasswordAsync(string address, string password, CancellationToken ct)
        => PostAsync("api/v1/edit/mailbox", new Dictionary<string, object>
        {
            ["items"] = new[] { address },
            ["attr"] = new Dictionary<string, string> { ["password"] = password, ["password2"] = password },
        }, ct);

    public async Task<bool> MailboxExistsAsync(string address, CancellationToken ct)
        => await MailboxNameAsync(address, ct).ConfigureAwait(false) is not null;

    /// <summary>The mailbox's full name ("" when it has none); null when the mailbox does not exist.</summary>
    public async Task<string?> MailboxNameAsync(string address, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Get, "api/v1/get/mailbox/" + Uri.EscapeDataString(address));
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("username", out _))
        {
            return null;
        }

        return json.RootElement.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String ? name.GetString() ?? "" : "";
    }

    private async Task PostAsync(string path, object body, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Post, path);
        request.Content = JsonContent.Create(body);
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new MailcowException($"mailcow HTTP {(int)response.StatusCode}");
        }

        using var json = JsonDocument.Parse(text);
        var items = json.RootElement.ValueKind == JsonValueKind.Array ? json.RootElement.EnumerateArray().ToList() : [json.RootElement];
        foreach (var item in items)
        {
            if (item.TryGetProperty("type", out var type) && type.GetString() is "danger" or "error")
            {
                var msg = item.TryGetProperty("msg", out var m) ? m.ToString() : "unknown";
                throw new MailcowException("mailcow: " + msg);
            }
        }
    }

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        if (!IsConfigured)
        {
            throw new MailcowException("mailcow API nije podešen (Mail:Mailcow).");
        }

        var request = new HttpRequestMessage(method, new Uri(new Uri(mail.Mailcow.BaseUrl!.TrimEnd('/') + "/"), path));
        request.Headers.Add("X-API-Key", mail.Mailcow.ApiKey);
        return request;
    }
}
