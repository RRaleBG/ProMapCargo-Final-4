---
name: promap-routing
description: Truck routing in ProMap Cargo - server PostGIS A* router with OSRM fallback (Routing/, RoutingController), the offline Contraction Hierarchies router and graph bundles used by the phones (OfflineRouting/), the bundle builder and region packages (Tools/OfflineBundleBuilder), the importer and graph versions. Use for route errors, wrong/missing routes, truck restrictions, coverage (OutOfCoverage), maneuvers, package builds, or any change in these folders.
---

# Truck routing

Hard rule: the graph tables, restrictions, PBF/OSRM files and offline packages are road data.
Read them freely; change, rebuild or re-import only with the developer's go-ahead (`promap-project`).

## Server (`Routing/`, `Controllers/RoutingController.cs`)

- `POST api/routing/route` (anonymous, rate limit `routing`): validates start/destination, normalises
  the truck profile (`RouteRequest.ResolvedTruck`: weight, height, width, length, axle load, axles,
  max speed), runs `PostGisRoutingService` -> `PostGisAStarRouter` over `RoutingGraphCache` (in memory,
  warmed by `RoutingGraphWarmupService`) with `TruckEdgeEvaluator` (dimensions, weight, hazmat, access)
  and `TurnRestrictionMatcher`, under a time budget. OSRM (`Services/Geo/OsrmRoutingService.cs`, standard
  `car.lua`, `Routing:OsrmBaseUrl`) is the fallback only for eligible PostGIS failures
  (`ShouldUseOsrmFallback`); it is not truck-aware. One response shape for both (`RoutingModels.cs`),
  engine and fallback in `Diagnostics`.
- Config `Routing:PreferPostGis`, `OsrmBaseUrl`, `MaxExpandedStates`, `SnapRadiusMeters` (appsettings).
- Coverage: Serbia + Western Balkans. Outside it -> 422 `OutOfCoverage`; the app then routes offline.
- Maneuvers: `Routing/ManeuverBuilder.cs` feeds PostGIS edges to the shared
  `OfflineRouting/ManeuverPlanner.cs` (same guidance as the phone); `OsrmManeuverBuilder.cs` for OSRM; geometry
  `RouteGeometryBuilder.cs`. Truck bans per country: `CountryLocator` + `wwwroot/data/truck-ban-countries.geojson`.
- Graph: imported by `Importer/` into versioned tables (`graph_version`); newest `ready` version is
  active; `scripts/build-server-graph.ps1 [-Countries ...] [-Import]` rebuilds (osmium in Docker
  `promap-osmium`, OSRM data, PostGIS import); old versions removed with `Sql/06-graph-maintenance.sql`.

## Phone (`OfflineRouting/`)

- `GraphBundle` (format v3 + optional guidance section "PMX1" after the grid, see `promap-navigation`;
  read whole into memory): nodes, roads (from/to, direction, weight, length,
  name, ref, `RoadClass` from `TruckRules.ClassCode`: 1 motorway, 2 motorway_link, 3 trunk, 4 trunk_link,
  5/6 primary(+link), 7/8 secondary, 9 tertiary, 10 unclassified, 11 residential, 12 living_street,
  13 service, 20 ferry), posted limits (height/width/length/weight), CH arcs, snap grid.
- `OfflineRouter.Route(...)`: snaps to the 3 nearest roads (3 km max) at each end, bidirectional CH
  search, unpacks shortcuts, builds geometry, limit violations for the given `TruckDimensions`
  (height, width, length, weight - in that order), and maneuvers (`BuildManeuvers`/`Collapse`).
  One instance is not thread-safe (`OfflineRoutingEngine` locks load + route together).
- Truck rules are baked in at build time for the default truck (`Tools/OfflineBundleBuilder/TruckRules.cs`);
  per-truck limits are checked after routing (violations), not avoided.

## Packages (`Tools/OfflineBundleBuilder`)

`pwsh Tools/OfflineBundleBuilder/build-region.ps1 -Region <name|all>`; regions in `regions.json`
(Srbija, Zapadni Balkan, Srednja Evropa, Koridor 10, Istočna Evropa, Skandinavija, Rusija zapad).
Output `wwwroot/offline-bundles/<region>.graphbundle` + `.places` (+ `.sha256` from
`scripts/write-checksums.ps1`, the phone verifies them) and maps in `wwwroot/maps`. Builds take hours
and GBs: never start one without a go-ahead. The builder prints a self-test (routes + searches).

## Debugging order

1. Coordinates and culture (decimal comma on this PC!), request body, truck profile.
2. Which engine answered (`Diagnostics.Engine`, `UsedFallback`, `FailureReason`), snap distances.
3. Server: graph version loaded, budget, `MaxExpandedStates`, restrictions on the edges.
4. Phone: which region was loaded (`OfflineRoutingEngine.LoadProblem`), point inside its bounds,
   ferries, one-way snapping. Reproduce with a throwaway console over the same bundle (see `promap-navigation`).
5. Report the first real failure, not a downstream symptom.
