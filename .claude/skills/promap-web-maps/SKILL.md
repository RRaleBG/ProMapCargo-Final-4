---
name: promap-web-maps
description: ProMap Cargo web front end and maps - Razor page scripts in wwwroot/js, MapLibre GL + PMTiles navigation map (navigation.js, promap-map-layers.js, promap-dark3.json style), the phone's embedded map bridge (window.proMapMobile), truck-ban layer, fleet layer, CSS and asset minification. Use for any change or bug in wwwroot (JS/CSS/style JSON) or a map that does not render.
---

# Web front end and maps

## Files

- Navigation map page: `Pages/Navigation/Index.cshtml` loads (in order) `promap-gps.js`,
  `promap-maneuvers.js`, `promap-routing.js`, `lib/pmtiles`, `promap-map-icons.js`,
  `promap-map-enhancements.js`, `promap-pmtiles-init.js`, `promap-fleet-layer.js`,
  `promap-truck-bans.js` (before navigation.js: listens for map-ready), `navigation.js` (~5,000 lines).
- `promap-map-layers.js`: creates the MapLibre map and route sources/layers; `wwwroot/styles/promap-dark3.json`
  is the style (version and cache key are bumped when it changes; the phone caches it).
- `promap-latin-tiles.js`: Latin labels from Cyrillic tiles.
- Page scripts: `wwwroot/js/pages/<page>.js`; shared helpers `wwwroot/js/core/` (`http.js`, `csrf.js`,
  `modal.js`, `toast.js`, `format.js`, `validation.js`). CSS: `wwwroot/css/promap.css` (large),
  `promap-v2.css`, `tokens.css`, Tailwind build (`npm run tailwind:build`).
- Leaflet is still used by some fleet/dispatch views (`_Layout.cshtml`); the navigation map is MapLibre.
  Do not add a third map library or a second map instance on a page.

## Mobile bridge (embedded in the app's WebView)

`/navigation?embedded=1&mobile=1`. The app calls `window.proMapMobile.applyState(payload)`
(`current`, `heading`, `speedKph`, `route` (only when changed), `maneuvers`, `nextManeuverIndex`,
`start`, `destination`, `follow`) and `recenter()`, `updateLocation()`, `ProMapTruckBans.routeWarning()`.
`applyState` must return `true` when accepted (the app retries otherwise). Changing names here breaks
installed apps: keep the bridge backwards compatible.

Mobile mode internals: `mobileLocateOnRoute` (projection, searched near the last index first),
`mobileAnimateTo` / `mobileAnimFrame` (glide along the route between fixes, eased bearing),
`routeBearingAt` (road direction ahead), `mobileFollowZoom` (zoom by speed and turn), pitch 68.
Anything inside `mobileAnimFrame` runs 60 times a second on a phone: keep it O(log n) or O(1),
never a loop over all route points.

## Phone map files

The phone serves `*.pmtiles` from its installed regional maps (`OfflineWebCache`, Range requests
through `Platforms/Android/OfflineWebViewClient.cs`). One file at a time: with a route it is the
smallest map covering truck and destination (`SelectMapForRoute`), else the one covering the truck.
A route leaving every installed map is black beyond the map's edge. Style changes need a new
`?v=` key in `LOCAL_MAP_STYLE` (navigation.js and promap-map-layers.js), or phones keep the cached style.
Only `wwwroot/styles`, `maps`, `offline-bundles`, `fonts`, `lib` are bind-mounted into `promap-api`;
`wwwroot/js` and server code need an image rebuild (`docker compose up -d --build api`).

## Rules

- One MapLibre map, one PMTiles source per map file, GeoJSON sources for the route; add a layer only after
  its source; remove listeners/layers/sources on teardown.
- Text from outside (truckban.eu, OSM names, user input) goes into the DOM with `textContent` or escaped,
  never raw `innerHTML` (S11 in TODO).
- Cookie API calls go through `core/http.js` so the CSRF header is sent.
- Minification: outside Development `Infrastructure/MinifiedAssetsMiddleware.cs` serves `x.min.js` /
  `x.min.css` only when newer than the original. After a JS/CSS change run `npm run assets:min`
  (or the original is served, which is correct but larger). Pages reference the originals with
  `asp-append-version`.
- Serbian UI text, Belgrade time, money per currency, no calculations that the server should do.

## Verify

Load the page with the browser-automation skill or Playwright MCP at 1500 px and 390 px: no console
errors, map tiles and route drawn, no sideways overflow. For the phone bridge, call
`window.proMapMobile.applyState({...})` from the console with a short route and check the arrow,
camera and maneuver marker.
