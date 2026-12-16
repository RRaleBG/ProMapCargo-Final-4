using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using ProMapCargo.Api.Models;

namespace ProMapCargo.Api.Services.Integrations;

/// <summary>Keys, signatures, allowed webhook addresses and order change detection. Pure, so tested.</summary>
public static class IntegrationRules
{
    public const string KeyPrefix = "pmc_";

    /// <summary>A new API key: "pmc_" and 43 random URL-safe characters (256 bits).</summary>
    public static string NewKey() => KeyPrefix + Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>A new webhook signing secret.</summary>
    public static string NewSecret() => "whsec_" + Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>What is stored and looked up: SHA-256 of the key (a random 256-bit key needs no slow hash).</summary>
    public static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim()))).ToLowerInvariant();

    /// <summary>Shown in the list to tell keys apart: "pmc_AbCd…".</summary>
    public static string ShortPrefix(string key) => key[..Math.Min(key.Length, KeyPrefix.Length + 6)];

    public static bool LooksLikeKey(string? key) => key is not null && key.StartsWith(KeyPrefix, StringComparison.Ordinal) && key.Length is > 20 and < 100;

    /// <summary>X-ProMap-Signature: "sha256=" + hex HMAC-SHA256 of the raw body with the endpoint's secret.</summary>
    public static string Sign(string secret, string body)
        => "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

    /// <summary>A webhook URL must be https with a host name or a public address.</summary>
    public static bool IsAllowedUrl(string? url, out string error)
    {
        error = "";
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            error = "Adresa mora početi sa https://.";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            error = "Adresa ne sme sadržati korisnika i lozinku.";
            return false;
        }

        if (uri.IsLoopback || uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || IPAddress.TryParse(uri.Host, out var ip) && !IsPublic(ip))
        {
            error = "Lokalne i privatne adrese nisu dozvoljene.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Only public addresses: a webhook must never reach the server itself, the docker network or
    /// the office LAN (the address is checked again after DNS, right before each call).
    /// </summary>
    public static bool IsPublic(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.Broadcast))
        {
            return false;
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return !(b[0] == 10
                || b[0] == 127
                || b[0] == 0
                || b[0] == 172 && b[1] is >= 16 and <= 31
                || b[0] == 192 && b[1] == 168
                || b[0] == 169 && b[1] == 254
                || b[0] == 100 && b[1] is >= 64 and <= 127 // carrier-grade NAT, Tailscale
                || b[0] >= 224);
        }

        return !(ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast
            || (ip.GetAddressBytes()[0] & 0xFE) == 0xFC); // unique local fc00::/7
    }

    /// <summary>Retry after 1, 5, 15, 30 min, then hourly; give up after <see cref="MaxAttempts"/> attempts (about a day).</summary>
    public const int MaxAttempts = 24;

    public static TimeSpan RetryDelay(int attempts) => attempts switch
    {
        <= 1 => TimeSpan.FromMinutes(1),
        2 => TimeSpan.FromMinutes(5),
        3 => TimeSpan.FromMinutes(15),
        4 => TimeSpan.FromMinutes(30),
        _ => TimeSpan.FromHours(1),
    };

    /// <summary>
    /// What a customer cares about: the order's status, each stop's status and the proofs of
    /// delivery. A change of any raises "order.updated"; the moving ETA alone does not.
    /// </summary>
    public static string OrderHash(TransportOrderStatus status, IEnumerable<(int Sequence, TransportStopStatus Status)> stops, IEnumerable<Guid> confirmations)
    {
        var key = new StringBuilder(status.ToString());
        foreach (var (sequence, stopStatus) in stops.OrderBy(s => s.Sequence))
        {
            key.Append('|').Append(sequence).Append(':').Append(stopStatus);
        }

        foreach (var id in confirmations.OrderBy(id => id))
        {
            key.Append("|p:").Append(id.ToString("N"));
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString()))).ToLowerInvariant();
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
