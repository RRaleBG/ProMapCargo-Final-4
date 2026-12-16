---
name: promap-project
description: ProMap Cargo project map and hard working rules. Load before ANY work in this repository (API, web pages, MAUI app, routing, offline packages, SQL, Docker) to know where things live, how to run and verify them, and which data and changes are off-limits without the developer's go-ahead.
---

# ProMap Cargo: project map and working rules

Truck navigation and fleet platform, all .NET 10. The developer works on Windows (PowerShell),
writes in Serbian, and the UI text (web and app) is Serbian Latin. Reply in Serbian.

## Solution (`ProMapCargo.sln`)

| Project | Path | Role |
|---|---|---|
| `ProMapCargo.Api` | repo root (`ProMapCargo.Api.csproj`) | ASP.NET Core 10: API controllers, Razor Pages, SignalR `Hubs/NavigationHub.cs`, static web (`wwwroot/`) |
| `ProMapCargo.OfflineRouting` | `OfflineRouting/` | Dependency-free library shared by the phone, the bundle builder and the API: `GraphBundle`, `OfflineRouter` (CH search + maneuvers), `PlaceIndex` (search), `TextNormalizer`, `PlaceAliases` |
| `ProMapCargo.Mobile` | `ProMapCargo.Mobile/` | .NET MAUI, `net10.0-android`, app id `rs.promapcargo.mobile` (Debug: `.debug`) |
| `ProMapCargo.OsmImporter` | `Importer/` | OSM PBF -> PostGIS routing graph (`graph_version`) |
| `ProMapCargo.Tests` | `Tests/ProMapCargo.Tests` | xUnit: boards, EES, truck bans, place aliases, history, contacts |
| (not in sln) | `Tools/OfflineBundleBuilder/` | Builds `*.graphbundle` + `*.places` per region (`regions.json`, `build-region.ps1`) |

API layout: `Program.cs` only wires `Infrastructure/` (DB, DI, pipeline, rate limits, health,
CSRF filter) and `Identity/` (roles incl. Master, JWT for the phone, seeding). Business logic is in
`Services/<Area>/` (folder = namespace), controllers are thin. Server routing is in `Routing/`.

## Run and verify

```powershell
docker compose up -d postgres osrm            # PostGIS :5432 (db promapcargo, user promap), OSRM :5001
dotnet build ProMapCargo.Api.csproj
dotnet test Tests/ProMapCargo.Tests
dotnet run --project ProMapCargo.Api.csproj
dotnet build ProMapCargo.Mobile -f net10.0-android
pwsh Tools/release/build-release.ps1 -Build <n>   # signed release, goes live on the VPS by default; -NoDeploy -Install = only this PC + adb
```

Dev logins (seeded only in Development): `master@master.com`, `admin@admin.com` / `Admin123!`,
`dispatch@dispatch.com`, `vozac@vozac.com`. The phone reaches the API on the PC's LAN address.

Two builds at once in the same `obj/` (Visual Studio + CLI) give fake errors: build one at a time.
The Windows culture uses a decimal comma: always parse/format coordinates with `CultureInfo.InvariantCulture`.

## Hard rules (the developer has been explicit about these)

1. Do only what was asked. Anything else found goes into the report and `TODO.md` with a proposed
   fix, and waits for a go-ahead. Never change layout, wording or behaviour "on the way".
2. Never touch data that comes from the import or describes roads: routing graph tables,
   `road_restrictions`, turn restrictions, truck bans, OSM/PMTiles/OSRM files, offline bundles.
   Rebuilding packages or the graph is road data too: only with an explicit go-ahead.
3. Never seed or fake road restrictions. Seed only what a user can enter in the UI.
4. One database only: `promapcargo`. Never create test databases. Never delete DB rows unless told.
5. Docker: never remove anything named `promap*` (containers, images, the large `postgres_data` volume, `promap-osmium`).
6. Route calculation on the phone stays on the phone (offline packages); keep server dependence minimal.
7. Do not change API contracts or the DB schema silently (adding a field is announced; EF migrations in `Data/Migrations`).
8. Reuse existing services/models; no parallel implementation; no external map/geocoding provider.
9. Long-running commands (graph import, region builds, full Android AOT builds): say so first, keep steps short.
10. Commits only when asked: short English summary line, body explaining why.

## Where to look first

- `TODO.md` (repo root): open work, decisions pending, what was verified and how. Read it before a
  review and update it after one (keep its style: what is wrong, where, proposed fix).
- `.github/copilot-instructions.md`: long rule book. Parts are stale (mentions Leaflet+Blazor,
  `ProMapCargo.OsmImporter` as a separate repo area); trust the code over it.
- Large data is git-ignored but exists locally (`osm/`, `wwwroot/maps/`, `wwwroot/offline-bundles/`):
  check `.gitignore` before calling a file missing.

## Related skills

`promap-dotnet` (API/EF/Razor rules), `promap-maui` (app), `promap-navigation` (guidance),
`promap-search` (place search), `promap-routing` (server + offline routing, packages),
`promap-web-maps` (MapLibre/PMTiles JS), `promap-review` (how to audit and report).
