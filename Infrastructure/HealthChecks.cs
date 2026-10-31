using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace ProMapCargo.Api.Infrastructure;

/// <summary>
/// /health for Docker and a load balancer: PostgreSQL must answer (no app without it);
/// OSRM only degrades the result, because PostGIS routing and the phones work without it.
/// </summary>
public static class HealthChecks
{
    public const string HttpClientName = "HealthOsrm";

    public static IServiceCollection AddProMapHealthChecks(this IServiceCollection services)
    {
        services.AddHttpClient(HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(3));
        services.AddHealthChecks()
            .AddCheck<PostgresHealthCheck>("postgres")
            .AddCheck<OsrmHealthCheck>("osrm", failureStatus: HealthStatus.Degraded);
        return services;
    }

    private sealed class PostgresHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            try
            {
                await using var command = dataSource.CreateCommand("SELECT 1");
                await command.ExecuteScalarAsync(cancellationToken);
                return HealthCheckResult.Healthy();
            }
            catch (Exception ex)
            {
                return new HealthCheckResult(context.Registration.FailureStatus, "PostgreSQL ne odgovara.", ex);
            }
        }
    }

    private sealed class OsrmHealthCheck(IHttpClientFactory httpClients, IConfiguration configuration) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            var baseUrl = configuration["Routing:OsrmBaseUrl"];
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                return HealthCheckResult.Healthy("OSRM nije konfigurisan.");
            }

            try
            {
                // Any HTTP answer means osrm-routed is up (a bare /nearest without coordinates is a 400).
                using var response = await httpClients.CreateClient(HttpClientName)
                    .GetAsync(new Uri(new Uri(baseUrl), "/nearest/v1/driving/20.46,44.81"), cancellationToken);
                return HealthCheckResult.Healthy();
            }
            catch (Exception ex)
            {
                return new HealthCheckResult(context.Registration.FailureStatus, "OSRM ne odgovara.", ex);
            }
        }
    }
}
