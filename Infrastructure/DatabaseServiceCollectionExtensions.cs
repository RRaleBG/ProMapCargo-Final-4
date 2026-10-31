using Microsoft.EntityFrameworkCore;
using Npgsql;
using ProMapCargo.Api.Data;

namespace ProMapCargo.Api.Infrastructure;

public static class DatabaseServiceCollectionExtensions
{
    /// <summary>NpgsqlDataSource (Dapper, routing) and the EF Core context on the same connection string.</summary>
    public static IServiceCollection AddProMapDatabase(this IServiceCollection services, string connectionString, IHostEnvironment environment)
    {
        services.AddSingleton(_ =>
        {
            var dataSourceBuilder = new NpgsqlDataSourceBuilder(connectionString);
            dataSourceBuilder.UseNetTopologySuite();
            return dataSourceBuilder.Build();
        });

        services.AddDbContext<ProMapCargoDbContext>(options =>
        {
            options
                .UseNpgsql(connectionString, npgsql => npgsql.UseNetTopologySuite())
                .UseSnakeCaseNamingConvention();

            // Every SQL command on the console is a debugging aid, too slow and too chatty for production.
            if (environment.IsDevelopment())
            {
                options.LogTo(Console.WriteLine, [DbLoggerCategory.Database.Command.Name], LogLevel.Information);
            }
        });

        return services;
    }

    public static string ResolvePostgresConnectionString(IConfiguration configuration, IReadOnlyDictionary<string, string> dotEnv)
    {
        var connectionString =
            configuration.GetConnectionString("Postgres")
            ?? configuration["ConnectionStrings__Postgres"]
            ?? configuration["PROMAP_POSTGRES"]
            ?? dotEnv.Get("ConnectionStrings__Postgres")
            ?? dotEnv.Get("PROMAP_POSTGRES");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("PostgreSQL connection string is not configured. Configure User Secrets or the .env file.");
        }

        // "postgres" is the database's name inside the docker-compose network (.env is written for the
        // containers). Started on the PC (Visual Studio, dotnet run) that name does not resolve; the
        // compose file publishes the database on port 5432 of the PC. 127.0.0.1, not "localhost":
        // Windows resolves localhost to [::1] first and Docker publishes on IPv4 only.
        if (!string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase))
        {
            var connection = new NpgsqlConnectionStringBuilder(connectionString);
            if (connection.Host is { } host && (host.Equals("postgres", StringComparison.OrdinalIgnoreCase) || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)))
            {
                connection.Host = "127.0.0.1";
                connectionString = connection.ConnectionString;
            }
        }

        return connectionString;
    }

    public static string DescribeTarget(string connectionString)
    {
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            return $"Host={builder.Host};Port={builder.Port};Database={builder.Database};Username={builder.Username}";
        }
        catch (ArgumentException)
        {
            return "Invalid connection string format";
        }
    }
}
