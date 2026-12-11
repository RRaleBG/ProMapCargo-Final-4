using ProMapCargo.Api.Data;
using ProMapCargo.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var connectionString = DatabaseServiceCollectionExtensions.ResolvePostgresConnectionString(builder.Configuration, DotEnvFile.Load());

builder.Services
    .AddProMapWeb(builder.Configuration)
    .AddProMapDatabase(connectionString, builder.Environment)
    .AddProMapIdentity(builder.Configuration, builder.Environment)
    .AddProMapApplication()
    .AddProMapRouting();

var app = builder.Build();

app.Logger.LogInformation("Resolved PostgreSQL target: {DatabaseTarget}", DatabaseServiceCollectionExtensions.DescribeTarget(connectionString));
await DatabaseInitializer.InitializeAsync(app.Services, app.Environment, app.Configuration);

// The seeded accounts have well-known passwords: only in Development or when
// Seed:Enabled=true is set explicitly (docker-compose sets it).
if (app.Environment.IsDevelopment() || app.Configuration.GetValue("Seed:Enabled", false))
{
    await IdentitySeeder.SeedAsync(app.Services);

    // Demo company with fleet, orders and trips (adds only, never overwrites): only on request,
    // the real fleet comes from the forms and the iTrack links.
    if (app.Configuration.GetValue("Seed:DemoData", false))
    {
        await using var seedScope = app.Services.CreateAsyncScope();
        await DemoDataSeeder.SeedAsync(seedScope.ServiceProvider, [IdentitySeeder.AdministratorEmail], IdentitySeeder.DriverEmail);
    }
}
else
{
    app.Logger.LogInformation("Default account seeding skipped (Seed:Enabled is not true).");
    await IdentitySeeder.BootstrapAdministratorAsync(app.Services, app.Configuration, app.Logger);
}

app.UseProMapPipeline();

app.Run();

// For the integration tests (WebApplicationFactory<Program>).
public partial class Program;
