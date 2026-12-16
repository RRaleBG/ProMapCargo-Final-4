using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ProMapCargo.Api.Data;

namespace ProMapCargo.Api.Infrastructure;

/// <summary>
/// Creates the application tables at start-up and applies the idempotent SQL scripts from Sql/.
/// The imported routing graph lives in the same database and is never dropped by default.
/// </summary>
public static class DatabaseInitializer
{
    // Idempotent (CREATE/ADD ... IF NOT EXISTS), applied in this order on every start.
    private static readonly string[] Scripts =
    [
        "07-truck-bans.sql",       // truck bans
        "08-business-forms.sql",   // columns and tables behind the web forms
        "09-driver-chat.sql",      // chat between drivers and dispatch
        "10-order-finance.sql",    // order price, driver's share and cash advance
        "11-ees.sql",              // EES / Schengen 90-180 day count per driver
    ];

    public static async Task InitializeAsync(IServiceProvider services, IHostEnvironment environment, IConfiguration configuration)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProMapCargoDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseInitialization");

        var schemaExists = await ExistsAsync(db, "public.\"AspNetUsers\"", "public.asp_net_users").ConfigureAwait(false);

        if (!schemaExists && environment.IsDevelopment() && configuration.GetValue("Database:ResetOnMissingSchema", false))
        {
            // Explicit opt-in only: this also drops the imported routing graph.
            logger.LogWarning("Database:ResetOnMissingSchema=true: dropping and recreating the whole database.");
            await db.Database.EnsureDeletedAsync().ConfigureAwait(false);
        }
        else if (schemaExists && !(await db.Database.GetAppliedMigrationsAsync().ConfigureAwait(false)).Any())
        {
            // The schema was created before migrations existed (EnsureCreated): the first
            // migration (Data/Migrations/*_Baseline) describes exactly these tables, so it is
            // recorded as applied instead of run. Every later migration runs normally.
            await BaselineAsync(db, logger).ConfigureAwait(false);
        }

        // Creates the application tables on an empty database (next to PostGIS and the routing
        // graph, nothing is dropped) and applies new migrations on an existing one.
        await db.Database.MigrateAsync().ConfigureAwait(false);

        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE IF EXISTS "AspNetUsers"
            ADD COLUMN IF NOT EXISTS profile_image_url text;

            ALTER TABLE IF EXISTS asp_net_users
            ADD COLUMN IF NOT EXISTS profile_image_url text;
            """).ConfigureAwait(false);

        foreach (var script in Scripts)
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Sql", script)).ConfigureAwait(false);
            await db.Database.ExecuteSqlRawAsync(sql).ConfigureAwait(false);
        }

        // Orders from before the customer register (W3) get their customer.
        var linked = await Services.Customers.CustomerService.LinkOrdersAsync(db, CancellationToken.None).ConfigureAwait(false);
        if (linked > 0)
        {
            logger.LogInformation("Customers: {Count} orders linked to the customer register.", linked);
        }
    }

    private static async Task BaselineAsync(ProMapCargoDbContext db, ILogger logger)
    {
        var baseline = db.Database.GetMigrations().First();
        var history = db.Database.GetService<IHistoryRepository>();
        await db.Database.ExecuteSqlRawAsync(history.GetCreateIfNotExistsScript()).ConfigureAwait(false);
        await db.Database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow(baseline, ProductInfo.GetVersion()))).ConfigureAwait(false);
        logger.LogInformation("Existing schema recorded as migration {Migration}.", baseline);
    }

    /// <summary>True when any of the given tables exists.</summary>
    private static async Task<bool> ExistsAsync(ProMapCargoDbContext db, params string[] tables)
    {
        // The connection is taken from the DbContext because
        // Database.GetConnectionString() omits the password.
        var connection = db.Database.GetDbConnection();
        var wasClosed = connection.State != System.Data.ConnectionState.Open;

        if (wasClosed)
        {
            await connection.OpenAsync().ConfigureAwait(false);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT " + string.Join(" OR ", tables.Select(table => $"to_regclass('{table}') IS NOT NULL")) + ";";

            return await command.ExecuteScalarAsync().ConfigureAwait(false) is true;
        }
        finally
        {
            if (wasClosed)
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }
    }
}
