---
name: promap-navigation
description: How truck turn-by-turn guidance works in the ProMap Cargo phone app (route request, offline/online fallback, progress on the route, maneuvers, voice prompts, off-route and reroute, arrival, trip legs, map camera) and how to test it. Use for any navigation bug ("navođenje", "skretanje", "glas", "van rute", "preračunavanje", "strelica", "kamera") or change in NavigationViewModel*, NavigationPage, NavigationMapState, OfflineRouter maneuvers or navigation.js mobile mode.
---

# Truck guidance on the phone

Read `promap-project` (rules) and `promap-maui` (threading, GPS) first.

## Pipeline

1. **Points** (`NavigationViewModel.Search.cs`): start/destination text -> coordinates
   (`ResolveMissingPointsAsync`; empty start or "Moja lokacija" = GPS fix). See `promap-search`.
2. **Route** (`NavigationViewModel.Routing.cs` `CalculateRouteAsync` -> `GetRouteWithFallbackAsync`):
   mode Auto routes **on the phone first** when an installed region covers the route
   (`OfflineRoutingEngine` -> `OfflineRouting/OfflineRouter.cs`), the server (`POST api/routing/route`)
   only when no region does; "Online"/"Offline" force one side. Every request has a version number;
   only the newest may apply (`routeRequestVersion`).
3. **Maneuvers**: `OfflineRouting/ManeuverPlanner.cs`, shared by the phone and the server
   (`Routing/ManeuverBuilder.cs` maps PostGIS edges to `RouteLeg`s). Angle over 25 m each side,
   junctions closer than 40 m merged, straight stretches folded, motorway/trunk -> *_link = exit
   ("Izađite desno (izlaz 12) ka Inđija", announced where the ramp starts), link -> motorway = merge,
   motorway split = "Držite se levo/desno", ramp curves/joins ignored, roundabouts "izađite na N. izlazu"
   (only with guidance data; exits counted where a non-ring road leaves, `GraphBundle.NodeHasExit`).
   Types: depart, continue, slight-/sharp- left/right, left, right, uturn, roundabout, arrive (lower case).
4. **Apply** (`ApplyRoute`): maneuvers + polyline, `ComputeManeuverPositions()`, `PrepareRoadAhead()`
   (speed limit spans, restriction warnings placed on the line), saved route, route overview card
   (`IsRouteOverviewVisible`, map `proMapMobile.overview()`, closes on "Kreni" or at 15 km/h).
5. **Every GPS fix** (`NavigationViewModel.Gps.cs` `UpdateCurrentLocation(lat, lon, speed, accuracy, course)`):
   speed (receiver speed incl. 0, else derived), heading (`CurrentHeading`: receiver course above 5 km/h,
   else positions 8 m apart, kept while standing), precision (> 40 m = not used for decisions) ->
   `DecideTripLegOnFirstFix` -> `UpdateTurnByTurnCard()` (progress by projection, next maneuver > 10 m
   ahead, lanes, speed limit, warning ahead) -> `UpdateArrival` (30 m from the end: `HasArrived`,
   arrival card, no more reroute) -> `UpdateOffRouteState()` (distance to the route from the matched
   segment to 2 km ahead, > 50 m for 3 precise fixes, reroute from the truck, 10 s cooldown) ->
   `ContinueTripLegIfLoadingReached` (truck -> loading, then loading -> unloading within 150 m).
6. **Voice** (`SpeakNextPromptAsync`): exists, not developed further (the developer does not need voice now).
7. **Map** (`Views/NavigationPage.xaml.cs` + `ViewModels/NavigationMapState.cs`): state pushed to the
   WebView (`window.proMapMobile.applyState`), max every 250 ms, route only when changed, heading from
   the view model. `wwwroot/js/navigation.js` snaps the arrow to the route (`mobileLocateOnRoute`), glides
   between fixes, turns the camera with `routeBearingAlong(s)` (binary search along the route).
   Leaving the tab keeps the GPS while a route is driven (`IsGuiding`).

## Guidance data in packages (format extension "PMX1")

`GraphBundle` may end with an optional section (older apps stop reading before it, older packages
simply lack it): `RoadFlags` (bit 0 roundabout), `RoadMaxSpeed` (maxspeed:hgv else maxspeed),
`RoadLanesForward/Backward` (turn:lanes), `RoadDestination` (destination:ref · destination),
`RoadExitRef` (junction:ref of the motorway_junction node). Written by the builder in PBF mode
(`OsmPbfSource.Guidance`). Shown on the phone: lane bar (`LaneGuidance`, only real tags, nothing guessed),
exit number chip, destination in the banner, the road's speed limit on the sign (never above the
truck's maximum; unknown stretches under 500 m keep the previous limit). Packages built before
2026-11-29 have none of it until they are rebuilt.

## Known weak spots (2026-11-29)

- Ramp forks without lane/destination data cannot be told from joins: only turns >= 60 deg on ramps.
- The router may U-turn at a junction right after the start (topology allows it); trucks should not.
- Voice prompts still say the threshold distance (N8, postponed).
- Day map style not done.

## Testing guidance without driving

- Logic: a throwaway console referencing `OfflineRouting/ProMapCargo.OfflineRouting.csproj`, reading a
  bundle from `wwwroot/offline-bundles` (read-only), printing `route.Maneuvers`. Keep it outside the repo
  (e.g. `%TEMP%\promap-probe`); parse coordinates with InvariantCulture. Good checks: Beograd ->
  Inđija (A1 exit at km ~47), Beograd -> Novi Sad, a roundabout in Novi Sad.
- App: "Simuliraj vožnju" feeds fixes along the route at 50 km/h (`NavigationViewModel.Simulation.cs`).
  It feeds exact route points, so it cannot show GPS noise, accuracy or off-route behaviour.
- Pure guidance logic (progress, next maneuver, prompts) is testable once moved out of the view model
  into a plain class (TODO P7); prefer that over growing the partials.
