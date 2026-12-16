using System.Globalization;
using System.Text.RegularExpressions;

namespace ProMapCargo.OfflineRouting;

/// <summary>A piece of a message text: plain text, or a link (with the place when it is a Google Maps link).</summary>
public sealed record MessageSegment(string Text, string? Url = null, MapLink? Map = null)
{
    /// <summary>
    /// What the link shows: a long address is cut ("google.com/maps/place/Hotel+Mos…"); the whole
    /// address stays in the link itself.
    /// </summary>
    public string Label
    {
        get
        {
            if (Url is null || !Uri.TryCreate(Url, UriKind.Absolute, out var uri)) return Text;
            var shown = (uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host) + uri.PathAndQuery.TrimEnd('/');
            return shown.Length <= 42 ? shown : shown[..40] + "…";
        }
    }
}

/// <summary>A Google Maps link of a message; Latitude/Longitude when the link itself carries them.</summary>
public sealed record MapLink(string Url, double? Latitude, double? Longitude, string? Place)
{
    public bool HasPoint => Latitude is not null && Longitude is not null;

    /// <summary>"44.81250, 20.45730".</summary>
    public string? PointText => HasPoint
        ? string.Create(CultureInfo.InvariantCulture, $"{Latitude:0.00000}, {Longitude:0.00000}")
        : null;
}

/// <summary>
/// What a private message holds, the same on the web page and in the phone app (shared here
/// like the place search): the kind of its file and the links in its text. Google Maps links (shared from the Maps app on a phone) get their place
/// when the link carries coordinates; short links (maps.app.goo.gl) only open Maps.
/// </summary>
public static partial class MessageContent
{
    /// <summary>"image", "video", "pdf" or "file".</summary>
    public static string Kind(string? contentType) => contentType?.ToLowerInvariant() switch
    {
        null => "file",
        var type when type.StartsWith("image/", StringComparison.Ordinal) => "image",
        var type when type.StartsWith("video/", StringComparison.Ordinal) => "video",
        "application/pdf" => "pdf",
        _ => "file",
    };

    /// <summary>The text cut into plain parts and links, in order (empty text: no parts).</summary>
    public static IReadOnlyList<MessageSegment> Segments(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var parts = new List<MessageSegment>();
        var at = 0;
        foreach (Match match in UrlPattern().Matches(text))
        {
            // A sentence often ends right after the link: the full stop or bracket is not part of it.
            var url = match.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '"', '\'');
            if (match.Index > at)
            {
                parts.Add(new MessageSegment(text[at..match.Index]));
            }

            parts.Add(new MessageSegment(url, url, Map(url)));
            at = match.Index + url.Length;
        }

        if (at < text.Length)
        {
            parts.Add(new MessageSegment(text[at..]));
        }

        return parts;
    }

    /// <summary>The Google Maps links of a text (each once).</summary>
    public static IReadOnlyList<MapLink> Maps(string? text)
        => Segments(text).Where(x => x.Map is not null).Select(x => x.Map!).DistinctBy(x => x.Url).ToList();

    /// <summary>The place of a Google Maps link, or null when the link is not one.</summary>
    public static MapLink? Map(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !IsMapsHost(uri))
        {
            return null;
        }

        var decoded = Uri.UnescapeDataString(url);
        var point = PointOf(decoded);
        var place = PlaceOf(uri);
        return new MapLink(url, point?.Latitude, point?.Longitude, place);
    }

    private static bool IsMapsHost(Uri uri)
    {
        var host = uri.Host.ToLowerInvariant();
        var path = uri.AbsolutePath.ToLowerInvariant();
        if (host == "maps.app.goo.gl" || host.StartsWith("maps.google.", StringComparison.Ordinal))
        {
            return true;
        }

        var mapsPath = path.StartsWith("/maps", StringComparison.Ordinal);
        return host == "goo.gl" && mapsPath
               || (host.StartsWith("www.google.", StringComparison.Ordinal) || host.StartsWith("google.", StringComparison.Ordinal)) && mapsPath;
    }

    // "!3d44.81!4d20.45" (the pin) wins over "@44.81,20.45" (the map centre); then q=, query=, ll=, destination=, daddr=.
    private static (double Latitude, double Longitude)? PointOf(string url)
    {
        foreach (var pattern in new[] { PinPattern(), QueryPattern(), CentrePattern() })
        {
            var match = pattern.Match(url);
            if (match.Success
                && double.TryParse(match.Groups["lat"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
                && double.TryParse(match.Groups["lon"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
                && lat is >= -90 and <= 90 && lon is >= -180 and <= 180)
            {
                return (lat, lon);
            }
        }

        return null;
    }

    // "/maps/place/Hotel+Moskva,+Beograd/@44.8,..." -> "Hotel Moskva, Beograd".
    private static string? PlaceOf(Uri uri)
    {
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var index = Array.FindIndex(segments, x => x.Equals("place", StringComparison.OrdinalIgnoreCase) || x.Equals("search", StringComparison.OrdinalIgnoreCase));
        if (index < 0 || index + 1 >= segments.Length || segments[index + 1].StartsWith('@'))
        {
            return null;
        }

        var name = Uri.UnescapeDataString(segments[index + 1].Replace('+', ' ')).Trim();
        return name.Length == 0 || CoordinatesOnly().IsMatch(name) ? null : name;
    }

    [GeneratedRegex(@"https?://[^\s<>""]+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlPattern();

    [GeneratedRegex(@"!3d(?<lat>-?\d{1,2}\.\d+)!4d(?<lon>-?\d{1,3}\.\d+)")]
    private static partial Regex PinPattern();

    [GeneratedRegex(@"[?&](?:q|query|ll|destination|daddr|center)=(?:loc:)?(?<lat>-?\d{1,2}\.\d+)\s*,\s*(?<lon>-?\d{1,3}\.\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex QueryPattern();

    [GeneratedRegex(@"@(?<lat>-?\d{1,2}\.\d+),(?<lon>-?\d{1,3}\.\d+)")]
    private static partial Regex CentrePattern();

    [GeneratedRegex(@"^-?\d+(\.\d+)?\s*,\s*-?\d+(\.\d+)?$")]
    private static partial Regex CoordinatesOnly();
}
