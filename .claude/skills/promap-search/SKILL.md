---
name: promap-search
description: Place search in ProMap Cargo (countries, cities, streets, POIs) on the phone and the server - PlaceIndex, TextNormalizer, PlaceAliases, OfflinePlaceGeocodingService, api/geocode, the app's search box and web route planner. Use for any "pretraga", "ne nalazi grad/ulicu/državu", geocoding or reverse-geocoding bug or change.
---

# Place search

No external geocoder. The server and the phones search the same offline place indexes
(`*.places`, built per region by `Tools/OfflineBundleBuilder`).

## Pieces

- `OfflineRouting/PlaceIndex.cs`: entries (`Kind`, `Name`, `Context`, `Lat/Lon`, `Importance`, `Key`,
  `ContextKey`), binary format v2 (`PMPL`). `Search(query, limit, nearLat, nearLon)`: text before the first
  comma = name words, after it = context words; every typed word must be a word-prefix of the key;
  score = exact/prefix match + kind weight + log(importance) - distance (to 300 km). Prefix buckets
  (2-3 letters) pick candidates. Results are de-duplicated by `(Key, ContextKey)`.
- `OfflineRouting/TextNormalizer.cs`: `Key()` = Cyrillic -> Latin, no diacritics, lower case, words;
  `ToSerbianLatin()` for display.
- `OfflineRouting/PlaceAliases.cs`: Serbian exonyms -> local names ("Beč" -> Wien) for cities/towns only.
- Server: `Services/Geo/OfflinePlaceGeocodingService.cs` merges every `wwwroot/offline-bundles/*.places`
  (reloaded when files change) behind `GET api/geocode?q=&limit=&lat=&lon=` (`Controllers/GeocodingController.cs`,
  anonymous, rate limit `search`). `ReverseAsync` (street within ~500 m, settlement within ~10 km) is a
  linear scan over all entries.
- Phone: `NavigationViewModel.Search.cs` runs the phone's index and the server together, shows the phone's
  results first, replaces them with the server's; recent destinations on top; "lat, lon" pairs accepted;
  200 ms debounce, 3 letters minimum. `GeocodeFirstAsync` takes the first hit when the driver presses
  "Kreni" without choosing.
- Web: `/navigation` planner and order form call `api/geocode`.

## What the index contains (builder `Tools/OfflineBundleBuilder/Program.cs`)

- Settlements from OSM `place=*` nodes: city/town (context "grad"), village ("selo"), suburb ("naselje"),
  hamlet/locality ("mesto"). The context is the kind, **not** the country.
- Streets: one entry per (name, nearest settlement). Packages built before 2026-11-29 only have roads
  usable by the default truck (central Belgrade streets missing); newer builds have every named road.
- POIs (`PoiSource`): fuel, truck stop, truck parking, border crossing, company, factory, warehouse; the
  category word is part of the key ("pumpa", "granični prelaz").
- No countries stored (found by name and by coordinates at search time), no postcodes, no house numbers.

## Search rules (since 2026-11-29, `PlaceIndex.Search`)

- Country after the comma or as the last 1-3 words ("Minhen Nemačka", "Sarajevo, BiH") filters by the
  country of the coordinates (`OfflineRouting/Countries.cs`, borders = embedded
  `wwwroot/data/truck-ban-countries.geojson`, 39 countries; names in Serbian, English, local, Cyrillic).
- A country alone ("Nemačka") gives a `PlaceKind.Country` result (made at search time, never stored)
  and the largest cities/towns of that country in the installed indexes; "nema" suggests it too.
- No result -> house numbers ("5", "12a") and filler words ("ulica", "ul", "br", "broj", "bb") are dropped
  and the search repeats; "Zagrebačka ulica" still matches whole first.
- No result and no comma -> the last 1-2 words are tried as the place ("Nemanjina Beograd").
- A place after the comma that matches nothing is dropped, and the results carry `ContextIgnored`
  (app: "„X“ nije pronađeno u mestu „Y“"; API field `contextIgnored`).
- De-duplication by name + context + ~5 km cell: same-named villages stay separate.
- Results carry `CountryCode`; `DisplayContext` = "grad, Hrvatska". API adds `countryCode`.
- Reverse geocoding (`ReverseAsync`) uses a 0.1 deg grid of streets and settlements.
- Builder (next package build): every named street, also roads closed to the default truck
  (pedestrian-only streets are still not roads in the package).

Tests: `Tests/ProMapCargo.Tests/PlaceSearchTests.cs`, `PlaceAliasTests.cs`.

## Verify

A throwaway console (outside the repo) that reads a `.places` file and prints `Search(...)` for a fixed
list of queries in Latin, Cyrillic and without diacritics; add regression cases to `Tests/ProMapCargo.Tests`
(`PlaceAliasTests.cs` shows how to build a small in-memory `PlaceIndex`).
