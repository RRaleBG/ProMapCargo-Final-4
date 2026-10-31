namespace ProMapCargo.Mobile.Services;

/// <summary>
/// A request from the home screen for the navigation screen, picked up when it
/// appears: open the route planner ("Kuda idemo?") or start a route to a place.
/// </summary>
public sealed record HomeNavigationRequest(bool OpenPlanner, RecentDestination? Destination, RecentDestination? Start = null);

public static class NavigationRequests
{
    private static HomeNavigationRequest? pending;

    public static void OpenPlanner() => pending = new HomeNavigationRequest(true, null);

    /// <summary>Route to <paramref name="destination"/>; from <paramref name="start"/> (e.g. the loading address) or the GPS position.</summary>
    public static void RouteTo(RecentDestination destination, RecentDestination? start = null) => pending = new HomeNavigationRequest(false, destination, start);

    /// <summary>Looks at a pending request without consuming it.</summary>
    public static HomeNavigationRequest? Peek() => pending;

    /// <summary>Returns the pending request once and clears it.</summary>
    public static HomeNavigationRequest? Take()
    {
        var request = pending;
        pending = null;
        return request;
    }
}
