using System.Net;
using ProMapCargo.Mobile.Models;

namespace ProMapCargo.Mobile.Services;

/// <summary>
/// The driver's sign-in. The access token is short-lived; it is renewed with the refresh
/// token before it expires and after a 401 (<see cref="ApiAuthHandler"/>). Without signal
/// the saved session stays signed in, so the app (and the GPS queue) keep working offline;
/// only a refresh token rejected by the server ends the session.
/// </summary>
public sealed class MobileSessionService(TokenStore tokenStore, AuthApiClient authApiClient)
{
    // Renew a little before the server would reject the token.
    private static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim refreshGate = new(1, 1);
    private bool restored;

    public LoginResponse? CurrentSession { get; private set; }

    /// <summary>Signed in on this phone (the access token may be expired while offline).</summary>
    public bool IsSignedIn => CurrentSession is not null;

    public bool IsSessionValid =>
        CurrentSession is not null && CurrentSession.ExpiresAt > DateTimeOffset.UtcNow;

    public bool IsDriver => HasRole("Driver");

    public bool IsAdministrator => HasRole("Administrator");

    /// <summary>
    /// Administrator (all rights) or a role with the permission. A session saved before the
    /// server sent permissions falls back to the Dispatcher role for dispatch permissions.
    /// </summary>
    public bool Can(string permission)
    {
        if (CurrentSession?.User is not { } user)
        {
            return false;
        }

        if (IsAdministrator)
        {
            return true;
        }

        return user.Permissions is { } permissions
            ? permissions.Contains(permission, StringComparer.OrdinalIgnoreCase)
            : HasRole("Dispatcher") && permission is not ("users.manage" or "roles.manage" or "permissions.manage" or "users.read" or "audit.read");
    }

    /// <summary>Administrator or dispatch: the whole company (all trips, chat with every driver, fleet).</summary>
    public bool IsDispatch => Can("dispatch.manage") || Can("trips.manage");

    /// <summary>New transport orders and their trips (the server asks for one of these two).</summary>
    public bool CanCreateTrips => Can("orders.manage") || Can("dispatch.manage");

    /// <summary>Vehicles and drivers, pairing of driver, truck and trailer.</summary>
    public bool CanManageFleet => Can("vehicles.manage") || Can("drivers.manage") || Can("dispatch.manage");

    /// <summary>Costs of all drivers, approving and rejecting them.</summary>
    public bool CanManageFinance => Can("finance.manage") || Can("dispatch.manage");

    /// <summary>Accounts, roles and rights: only the Administrator.</summary>
    public bool CanManageUsers => IsAdministrator;

    private bool HasRole(string role)
        => CurrentSession?.User?.Roles?.Any(x => string.Equals(x, role, StringComparison.OrdinalIgnoreCase)) == true;

    public string LastStatus { get; private set; } = "Niste prijavljeni.";

    /// <summary>Signed in, signed out, or the server ended the session.</summary>
    public event EventHandler? SessionChanged;

    public async Task<bool> RestoreAsync(CancellationToken cancellationToken)
    {
        if (restored)
        {
            return IsSignedIn;
        }

        try
        {
            CurrentSession = await tokenStore.GetAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Unreadable secure storage (e.g. after a device restore): sign in again.
            CurrentSession = null;
            await tokenStore.ClearAsync().ConfigureAwait(false);
        }

        restored = true;
        LastStatus = CurrentSession is null ? "Niste prijavljeni." : $"Prijavljeni: {CurrentSession.User.DisplayName}";
        return IsSignedIn;
    }

    public async Task<LoginResponse> LoginAsync(string email, string password, CancellationToken cancellationToken, string? code = null)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new ArgumentException("Unesite e-poštu.", nameof(email));
        }

        if (string.IsNullOrWhiteSpace(password))
        {
            throw new ArgumentException("Unesite lozinku.", nameof(password));
        }

        var response = await authApiClient.LoginAsync(new LoginRequest(email.Trim(), password, string.IsNullOrWhiteSpace(code) ? null : code.Trim()), cancellationToken).ConfigureAwait(false);
        await SetSessionAsync(response, cancellationToken).ConfigureAwait(false);
        LastStatus = $"Prijavljeni: {response.User.DisplayName}";
        SessionChanged?.Invoke(this, EventArgs.Empty);
        return response;
    }

    public async Task LogoutAsync()
    {
        CurrentSession = null;
        restored = true;
        await tokenStore.ClearAsync().ConfigureAwait(false);
        LastStatus = "Odjavljeni ste.";
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Access token for a request: renewed first when it is about to expire. Null when not
    /// signed in. Offline the old token is returned (the request fails on the network anyway).
    /// </summary>
    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        await RestoreAsync(cancellationToken).ConfigureAwait(false);
        var session = CurrentSession;
        if (session is null)
        {
            return null;
        }

        if (session.ExpiresAt - RefreshMargin > DateTimeOffset.UtcNow)
        {
            return session.AccessToken;
        }

        return await RefreshAsync(session.AccessToken, cancellationToken).ConfigureAwait(false) ?? session.AccessToken;
    }

    /// <summary>
    /// New tokens after the server rejected <paramref name="rejectedAccessToken"/> (or it
    /// expired). Requests running in parallel share one refresh. Null when it failed.
    /// </summary>
    public async Task<string?> RefreshAsync(string? rejectedAccessToken, CancellationToken cancellationToken)
    {
        await refreshGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var session = CurrentSession;
            if (session is null)
            {
                return null;
            }

            // Another request already renewed it while this one waited.
            if (!string.Equals(session.AccessToken, rejectedAccessToken, StringComparison.Ordinal) &&
                session.ExpiresAt - RefreshMargin > DateTimeOffset.UtcNow)
            {
                return session.AccessToken;
            }

            try
            {
                // Not the caller's token: the server rotates the refresh token, so a refresh
                // cancelled halfway would lose the new tokens and revoke the old one (sign-out).
                using var refreshTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var renewed = await authApiClient.RefreshAsync(session.RefreshToken, refreshTimeout.Token).ConfigureAwait(false);
                await SetSessionAsync(renewed, CancellationToken.None).ConfigureAwait(false);
                return renewed.AccessToken;
            }
            catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest)
            {
                // Refresh token expired or revoked (signed in on another phone): sign in again.
                CurrentSession = null;
                await tokenStore.ClearAsync().ConfigureAwait(false);
                LastStatus = "Sesija je istekla. Prijavite se ponovo.";
                SessionChanged?.Invoke(this, EventArgs.Empty);
                return null;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                // No connection: keep the session, renew on the next request.
                return null;
            }
        }
        finally
        {
            refreshGate.Release();
        }
    }

    private async Task SetSessionAsync(LoginResponse response, CancellationToken cancellationToken)
    {
        CurrentSession = response;
        restored = true;
        await tokenStore.SaveAsync(response, cancellationToken).ConfigureAwait(false);
    }
}
