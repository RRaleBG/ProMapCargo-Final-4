namespace ProMapCargo.Api.Services.Mail;

/// <summary>
/// One sync per account at a time. A request for an account that is already syncing is folded
/// into a single extra run after the current one (it may have come after the server changed).
/// </summary>
public sealed class MailSyncGate
{
    private readonly object sync = new();
    private readonly Dictionary<Guid, bool> running = [];

    /// <summary>False when the account is syncing now; the request is remembered.</summary>
    public bool TryEnter(Guid accountId)
    {
        lock (sync)
        {
            if (running.ContainsKey(accountId))
            {
                running[accountId] = true;
                return false;
            }

            running[accountId] = false;
            return true;
        }
    }

    /// <summary>Ends the run; true when a request came meanwhile and the caller should sync once more.</summary>
    public bool Exit(Guid accountId)
    {
        lock (sync)
        {
            var again = running.TryGetValue(accountId, out var asked) && asked;
            running.Remove(accountId);
            return again;
        }
    }
}
