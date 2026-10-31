using System.Text.Json;

namespace ProMapCargo.Mobile.Services;

public sealed record RecentDestination(string Title, double Latitude, double Longitude, DateTimeOffset UsedAt, string? Address = null);

/// <summary>
/// Destinations the driver calculated a route to, newest first (like TomTom's
/// recent destinations). Stored on the device in Preferences.
/// </summary>
public static class RecentDestinations
{
    private const string PreferencesKey = "recent_destinations_v1";
    private const int MaxItems = 5;

    public static IReadOnlyList<RecentDestination> Load()
    {
        try
        {
            var json = Preferences.Default.Get(PreferencesKey, string.Empty);
            return string.IsNullOrWhiteSpace(json)
                ? []
                // Entries saved before search results were Latin are shown in Latin too.
                : (JsonSerializer.Deserialize<List<RecentDestination>>(json) ?? [])
                    .Select(item => item with
                    {
                        Title = ProMapCargo.OfflineRouting.TextNormalizer.ToSerbianLatin(item.Title),
                        Address = item.Address is null ? null : ProMapCargo.OfflineRouting.TextNormalizer.ToSerbianLatin(item.Address),
                    })
                    .ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    public static void Add(string title, double latitude, double longitude, string? address = null)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        // The same place (within ~100 m) moves to the top instead of repeating.
        var items = Load()
            .Where(item => Math.Abs(item.Latitude - latitude) > 0.001 || Math.Abs(item.Longitude - longitude) > 0.001)
            .ToList();

        items.Insert(0, new RecentDestination(ProMapCargo.OfflineRouting.TextNormalizer.ToSerbianLatin(title.Trim()), latitude, longitude, DateTimeOffset.Now, address));

        try
        {
            Preferences.Default.Set(PreferencesKey, JsonSerializer.Serialize(items.Take(MaxItems).ToList()));
        }
        catch (Exception)
        {
            // Not being able to remember a destination must never break navigation.
        }
    }
}
