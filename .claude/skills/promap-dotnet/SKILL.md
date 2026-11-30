---
name: promap-dotnet
description: Engineering rules for the ProMap Cargo .NET 10 server (ASP.NET Core API, Razor Pages, EF Core 10 + Npgsql/PostGIS, SignalR, Identity/JWT, xUnit). Use for any C# change in the API, a new endpoint, service, page, migration, permission, background service, or when reviewing server code.
---

# ProMap Cargo .NET server

Read `promap-project` first for the hard rules (scope, road data, one database).

## Shape of the code

- `Program.cs` is ~40 lines: `Infrastructure/ServiceCollectionExtensions.cs`,
  `DatabaseServiceCollectionExtensions.cs`, `WebApplicationExtensions.cs`, `Identity/IdentityServiceCollectionExtensions.cs`.
  Register new services there, next to their area, not in `Program.cs`.
- Services by area, folder = namespace, one class per file: `Services/Fleet`, `Transport`, `Dispatch`,
  `DriverApp`, `Finance`, `Communication`, `Accounts`, `Administration`, `Geo`, `Restrictions`,
  `TruckBans`, `Ees`, `Files`. Callers depend on the interface (`IVehicleService`, ...).
- Company data goes through `Services/CompanyScopedService.cs` (company id from `ICurrentUserContext`,
  `Require(permission...)`, audit via `AuditWriter`). Never query another company's rows.
- Controllers are thin (no `DbContext`): validate, call the service, return. Outcomes are exceptions
  from `Services/ServiceExceptions.cs` (`NotFoundException`, `ConflictException`, `ValidationException`)
  and `PermissionDeniedException`, mapped once by `Infrastructure/Web/ServiceExceptionFilter.cs` /
  `PermissionDeniedFilter.cs` to 400/403/404/409 with `{ code, message }` (message in Serbian).
- Authorization: a global fallback policy requires a signed-in user with a role. Permissions are
  claims (`permission`) from `AccountAdminService.PermissionCatalog`; use `[RequirePermission("x.manage")]`
  or `Require(...)` in the service. `[AllowAnonymous]` only for login/register/reset, public map/package
  catalogs, truck bans, geocode, routing, mobile-auth, `/health`.
- Phone auth is JWT bearer (`CookieOrBearer` scheme); web is cookie + CSRF (`ApiAntiforgeryFilter`,
  `wwwroot/js/core/csrf.js`). Every cookie POST/PUT/DELETE needs the antiforgery header.
- Rate limits: `Infrastructure/RateLimits.cs` (`routing`, `search`, `sign-in`); public endpoints need one.

## Razor Pages (R3 pattern)

Main pages are rendered by .NET: a typed board model built in a `*Queries`/`*Service` method
(`VehicleService.VehicleBoardAsync`, `OrderBoard`, `FinanceBoard`, `ComplianceBoard`, `AlertBoard`),
partials like `_VehiclePanel.cshtml`, formatting via `Infrastructure/Web/DisplayFormat.cs` and label
classes (`TripLabels`, `CostLabels`, `OrderLabels`). JavaScript only filters, opens panels, draws maps
and handles SignalR. No money/date calculations in JavaScript. Times shown in Belgrade time; money
per currency (never add different currencies together).

## EF Core / PostgreSQL

- `Data/ProMapCargoDbContext.cs`, migrations in `Data/Migrations` (`dotnet ef migrations add Name`).
  A migration may only add what the change needs; say so in the report. Old SQL scripts in `Sql/`.
- Routing graph tables are read by Dapper/Npgsql in `Routing/PostGisRoutingRepository.cs`; they are
  import data: read-only for application code.
- Use `AsNoTracking()` for reads, pass `CancellationToken` everywhere, avoid N+1 (project in the query).
- Big tables (`vehicle_position_events`, routing edges): bounded queries only, never unbounded `COUNT(*)`.
- Diagnostics with the `postgres` MCP server (read-only) against `promapcargo`.

## Background work

Hosted services for iTrack sync (`Services/Fleet/ITrackSyncService.cs`, 15 s), routing graph warm-up,
truck-ban sync. Shared state across loops and requests must be thread-safe (C1 in TODO: iTrack sessions
dictionary). Only one API instance should run the iTrack sync.

## C# style

Nullable enabled, file-scoped namespaces, primary constructors, records for DTOs, `sealed` by default,
comments explain *why* (the codebase uses full English sentences). JSON property names are camelCase
and are an API contract shared with the phone and the JS: adding is fine (announce it), renaming is not.

## Verify before saying done

1. `dotnet build ProMapCargo.Api.csproj` (0 errors; do not add warnings).
2. `dotnet test Tests/ProMapCargo.Tests`; pure logic gets a unit test (boards, calculators, parsers).
3. Changed page: load it (browser-automation / Playwright) at 1500 px and 390 px, no console error,
   no sideways overflow. Changed endpoint: call it with the role that should and should not get through.
4. Running in Docker (`promap-api`): rebuild that service only.
