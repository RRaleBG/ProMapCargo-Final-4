using System.Text.Json.Nodes;
using ProMapCargo.Mobile.Services;
using ProMapCargo.OfflineRouting;

namespace ProMapCargo.Mobile.Maps;

/// <summary>
/// Countries with a truck ban now or in the next 24 hours, for the map. The bans come from the
/// calendar the app already keeps (TruckBanSummary), so this works without signal too.
/// </summary>
public static class TruckBanMap
{
    private static readonly Lazy<Task<JsonArray>> Borders = new(() => Task.Run(async () =>
        JsonNode.Parse(await MapAssets.ReadTextAsync("map/truck-ban-countries.geojson").ConfigureAwait(false))!["features"]!.AsArray()));

    /// <summary>GeoJSON of the countries to mark.</summary>
    public static Task<string> BuildAsync() => Task.Run(async () =>
    {
        var now = DateTimeOffset.UtcNow;
        var bans = Current(now).ToLookup(ban => ban.CountryCode, StringComparer.OrdinalIgnoreCase);
        var features = new JsonArray();
        if (bans.Count > 0)
        {
            foreach (var country in await Borders.Value.ConfigureAwait(false))
            {
                var own = bans[country!["properties"]!["code"]!.GetValue<string>()].ToList();
                if (own.Count == 0)
                {
                    continue;
                }

                var inForce = own.Where(ban => ban.StartUtc <= now).ToList();
                features.Add(new JsonObject
                {
                    ["type"] = "Feature",
                    ["geometry"] = country["geometry"]!.DeepClone(),
                    ["properties"] = new JsonObject
                    {
                        ["active"] = inForce.Count > 0,
                        ["nationwide"] = (inForce.Count > 0 ? inForce : own).Any(ban => !ban.Label.Contains("deo puteva", StringComparison.Ordinal)),
                    },
                });
            }
        }

        return new JsonObject { ["type"] = "FeatureCollection", ["features"] = features }.ToJsonString();
    });

    /// <summary>What a tap on a marked country shows; null where there is no ban.</summary>
    public static string? Describe(double latitude, double longitude)
    {
        if (Countries.CodeAt(latitude, longitude) is not { } code)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var bans = Current(now).Where(ban => string.Equals(ban.CountryCode, code, StringComparison.OrdinalIgnoreCase)).ToList();
        if (bans.Count == 0)
        {
            return null;
        }

        var soon = bans.All(ban => ban.StartUtc > now) ? " (uskoro)" : "";
        return $"Zabrana vožnje kamiona{soon}: {bans[0].CountryName}\n" +
               string.Join("\n", bans.Select(ban => ban.Label)) + "\nVreme je lokalno za tu državu.";
    }

    private static IEnumerable<BanWindow> Current(DateTimeOffset now)
        => TruckBanSummary.Windows(TruckBanSummary.LoadSaved())
            .Where(ban => ban.EndUtc > now && ban.StartUtc < now.AddHours(24))
            .OrderBy(ban => ban.StartUtc);
}
