namespace ProMapCargo.Mobile.Services;

/// <summary>Monotonic inactivity deadline; navigation and successful unlock start a fresh interval.</summary>
public sealed class IdleLockPolicy
{
    public const long TimeoutMilliseconds = 120_000;
    private long lastActivity;
    public IdleLockPolicy(long now) => lastActivity = now;
    public void Reset(long now) => lastActivity = now;
    public bool IsDue(long now, bool enabled, bool signedIn, bool navigating)
    {
        if (!enabled || !signedIn || navigating)
        {
            Reset(now);
            return false;
        }
        return now - lastActivity >= TimeoutMilliseconds;
    }
}
