using System.Net;
using System.Security.Cryptography;
using System.Text;
using ProMapCargo.Api.Models;
using ProMapCargo.Api.Services.Integrations;

namespace ProMapCargo.Tests;

/// <summary>Public API keys, webhook signatures, allowed addresses and order change detection.</summary>
public class IntegrationRulesTests
{
    [Fact]
    public void Keys_are_random_and_only_their_hash_is_compared()
    {
        var a = IntegrationRules.NewKey();
        var b = IntegrationRules.NewKey();

        Assert.NotEqual(a, b);
        Assert.StartsWith("pmc_", a);
        Assert.True(IntegrationRules.LooksLikeKey(a));
        Assert.False(IntegrationRules.LooksLikeKey("Bearer xyz"));
        Assert.Equal(64, IntegrationRules.Hash(a).Length);
        Assert.Equal(IntegrationRules.Hash(a), IntegrationRules.Hash(" " + a + " "));
        Assert.Equal(a[..10], IntegrationRules.ShortPrefix(a));
    }

    [Fact]
    public void Signature_is_hmac_sha256_of_the_body_the_receiver_can_recompute()
    {
        const string secret = "whsec_test";
        const string body = "{\"event\":\"order.updated\"}";
        var expected = "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();

        Assert.Equal(expected, IntegrationRules.Sign(secret, body));
        Assert.NotEqual(expected, IntegrationRules.Sign(secret, body + " "));
    }

    [Theory]
    [InlineData("https://tms.example.com/hook", true)]
    [InlineData("http://tms.example.com/hook", false)]
    [InlineData("https://localhost/hook", false)]
    [InlineData("https://127.0.0.1/hook", false)]
    [InlineData("https://192.168.1.2:8080/hook", false)]
    [InlineData("https://10.0.0.5/hook", false)]
    [InlineData("https://100.101.1.1/hook", false)]
    [InlineData("https://user:pass@tms.example.com/hook", false)]
    [InlineData("https://[::1]/hook", false)]
    [InlineData("tms.example.com/hook", false)]
    public void Webhook_urls_must_be_https_and_public(string url, bool allowed)
        => Assert.Equal(allowed, IntegrationRules.IsAllowedUrl(url, out _));

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("172.20.0.3", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("::ffff:192.168.1.1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("2a00:1450:4001::200e", true)]
    public void Only_public_addresses_are_called(string address, bool isPublic)
        => Assert.Equal(isPublic, IntegrationRules.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public void Order_hash_changes_with_status_stops_and_proofs_but_not_their_order()
    {
        var proof = Guid.NewGuid();
        var baseHash = IntegrationRules.OrderHash(TransportOrderStatus.InTransit,
            [(1, TransportStopStatus.Completed), (2, TransportStopStatus.Planned)], []);

        Assert.Equal(baseHash, IntegrationRules.OrderHash(TransportOrderStatus.InTransit,
            [(2, TransportStopStatus.Planned), (1, TransportStopStatus.Completed)], []));
        Assert.NotEqual(baseHash, IntegrationRules.OrderHash(TransportOrderStatus.Unloading,
            [(1, TransportStopStatus.Completed), (2, TransportStopStatus.Planned)], []));
        Assert.NotEqual(baseHash, IntegrationRules.OrderHash(TransportOrderStatus.InTransit,
            [(1, TransportStopStatus.Completed), (2, TransportStopStatus.Arrived)], []));
        Assert.NotEqual(baseHash, IntegrationRules.OrderHash(TransportOrderStatus.InTransit,
            [(1, TransportStopStatus.Completed), (2, TransportStopStatus.Planned)], [proof]));
    }

    [Fact]
    public void Retries_slow_down_and_stop_after_about_a_day()
    {
        Assert.Equal(TimeSpan.FromMinutes(1), IntegrationRules.RetryDelay(1));
        Assert.Equal(TimeSpan.FromMinutes(30), IntegrationRules.RetryDelay(4));
        Assert.Equal(TimeSpan.FromHours(1), IntegrationRules.RetryDelay(10));

        var total = Enumerable.Range(1, IntegrationRules.MaxAttempts - 1).Aggregate(TimeSpan.Zero, (sum, n) => sum + IntegrationRules.RetryDelay(n));
        Assert.InRange(total.TotalHours, 18, 26);
    }
}
