using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ProMapCargo.Tests;

/// <summary>
/// Runs only with a database: PROMAP_TEST_POSTGRES (a connection string). The whole app starts
/// (migrations, Identity, pages, API) in the "Testing" environment, without the background
/// services (iTrack, geofences, retention) and without seeding, so the tests only read.
/// </summary>
public sealed class DatabaseFactAttribute : FactAttribute
{
    public DatabaseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PROMAP_TEST_POSTGRES")))
        {
            Skip = "PROMAP_TEST_POSTGRES not set (no database for integration tests).";
        }
    }
}

public sealed class ProMapAppFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Postgres", Environment.GetEnvironmentVariable("PROMAP_TEST_POSTGRES"));
        builder.UseSetting("Seed:Enabled", "false");
        builder.UseSetting("MobileAuth:SigningKey", "integration-tests-only-signing-key-0123456789abcdef");
        builder.UseSetting("Telematics:ITrack:Enabled", "false");
        builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
    }
}

/// <summary>E3: who may call what, through the real pipeline (policies, page filter, antiforgery).</summary>
public sealed class AuthorizationTests(ProMapAppFactory factory) : IClassFixture<ProMapAppFactory>
{
    private HttpClient Client() => factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [DatabaseFact]
    public async Task Health_and_sign_in_page_are_open()
    {
        var client = Client();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/login")).StatusCode);
    }

    [DatabaseTheory]
    [InlineData("/api/business/vehicles")]
    [InlineData("/api/reports/fleet")]
    [InlineData("/api/driver/portal")]
    [InlineData("/api/driver/vehicle-check/last")]
    [InlineData("/api/files/00000000-0000-0000-0000-000000000001")]
    [InlineData("/api/compliance")]
    [InlineData("/api/mail/unread")]
    [InlineData("/api/mail/messages")]
    public async Task The_API_refuses_anonymous_calls(string url)
    {
        var response = await Client().GetAsync(url);

        Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.Redirect,
            $"{url}: {(int)response.StatusCode}");
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [DatabaseTheory]
    [InlineData("/dispatch")]
    [InlineData("/invoices")]
    [InlineData("/customers")]
    [InlineData("/vehicles/itrack")]
    [InlineData("/settings/company")]
    [InlineData("/orders/calculate")]
    [InlineData("/mail")]
    public async Task Pages_send_anonymous_users_to_sign_in(string url)
    {
        var response = await Client().GetAsync(url);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("login", response.Headers.Location?.ToString() ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [DatabaseFact]
    public async Task A_post_without_the_antiforgery_token_is_refused()
    {
        var response = await Client().PostAsync("/api/business/trip-calculation", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [DatabaseFact]
    public async Task A_wrong_tracking_code_is_not_found_and_not_indexed()
    {
        var response = await Client().GetAsync("/t/" + new string('x', 43));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("noindex", string.Join(",", response.Headers.GetValues("X-Robots-Tag")));
    }
}

public sealed class DatabaseTheoryAttribute : TheoryAttribute
{
    public DatabaseTheoryAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PROMAP_TEST_POSTGRES")))
        {
            Skip = "PROMAP_TEST_POSTGRES not set (no database for integration tests).";
        }
    }
}
