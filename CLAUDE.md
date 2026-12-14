# ProMap Cargo

Truck navigation and fleet platform: ASP.NET Core API + web UI, PostgreSQL/PostGIS routing graph,
OSRM fallback, and a .NET MAUI Android app with offline truck routing.
The developer works on Windows (PowerShell, `C:\Users\rale_\Desktop\ProMapCargo-Final-4`) and talks in Serbian;
UI text in the app is Serbian.

`.github/copilot-instructions.md` holds the detailed project rules (architecture, routing, maps, UI).
Read the relevant section before larger changes.

## Run

```powershell
docker compose up -d postgres osrm      # PostGIS on localhost:5432 (db promapcargo, user promap), OSRM on :5001
dotnet build ProMapCargo.sln
dotnet run --project ProMapCargo.Api.csproj
```

- Admin login (dev, seeded by `Identity/IdentitySeeder.cs`): `admin@admin.com` / `Admin123!`
- Tests: `dotnet test Tests/ProMapCargo.Tests` (EES 90/180 rule, truck ban time zones).
- Production (VPS): `docs/vps.md`. https://promapcargo.rajcicrados.rs: the API runs as systemd `promapcargo.service` from `/var/www/promapcargo/publish` (127.0.0.1:5090), PostgreSQL/PostGIS and OSRM in docker (`/var/www/promapcargo/docker-compose.yml`, secrets in `compose.env`), behind the server's nginx + certbot; no seeding. `ssh moj-vps`. Code goes live with `Tools/release/deploy-vps.ps1`; every release (`build-release.ps1`, the `release` command) goes to the VPS by default (`-NoDeploy` = this PC only); map/route data with `scripts/update-all.ps1` -> `scripts/vps-sync-data.ps1`. Health: `/health`.
- Startup code: `Program.cs` only wires `Infrastructure/` (DB, services, pipeline) and `Identity/` (Identity, JWT, policies, seeding).
- The phone reaches the API via the PC's LAN address (default `http://192.168.1.2:8080/`, changeable in the app's Settings; emulator uses `10.0.2.2`).

## Mobile

Builds and releases: the `release` command and the `promap-maui` skill.
The release key lives in `%USERPROFILE%\.promap\` (password DPAPI-protected), never in the repo.

## Coverage

The server graph (PostGIS + OSRM) covers Serbia and the Western Balkans (Croatia, Bosnia and Herzegovina,
Montenegro, North Macedonia, Albania, Kosovo). Routes outside it return 422 `OutOfCoverage`,
and the app then routes with an installed offline region. On the phones routing is fully offline
(`OfflineRouting/`, installed PMTiles + routing packages), independent of the server graph.

Rebuild the server graph with `pwsh scripts/build-server-graph.ps1 [-Countries ...] [-Import]`:
it merges the Geofabrik extracts with osmium (local Docker image `promap-osmium`), builds OSRM
(standard `car.lua` profile) and imports the roads into PostGIS. The newest `ready` graph version
becomes active; delete the old one with `Sql/06-graph-maintenance.sql`.

## Data not in git

OSM PBFs (`osm/`), PMTiles (`wwwroot/maps/`), OSRM data, offline packages and DB volumes are git-ignored.
They exist locally even though they are missing on GitHub: check `.gitignore` before treating a file as missing.

## Conventions

- Reuse existing services and models. Do not add a parallel implementation or an external map provider.
- Do not change API contracts or the DB schema silently.
- Commit messages: short English summary line, body explaining why.

## MCP servers (`.mcp.json`)

Tools for all of them: `pwsh scripts/install-dev-tools.ps1` (winget).

- `postgres`: read-only SQL queries (runs through npx, needs Node.js). Defaults to the local docker-compose database; override with `PROMAP_DATABASE_URI`, e.g.
  `setx PROMAP_DATABASE_URI "postgresql://promap:<password>@host:5432/promapcargo"`.
- `mobile`: drives the phone or emulator through adb (needs Node.js and `adb` on PATH).
- `context7`: current library docs (MAUI, Npgsql, NetTopologySuite).
- `github-mcp-server`: uses the `GITHUB_TOKEN` environment variable (same token `gh` uses).
