---
name: promap-maui
description: Rules for the ProMap Cargo .NET MAUI Android app (ProMapCargo.Mobile): threading, GPS, offline data, WebView map bridge, notifications, release builds and versioning. Use for any change, bug or review in ProMapCargo.Mobile, and before building or installing the APK.
---

# ProMap Cargo MAUI app

`ProMapCargo.Mobile/`, `net10.0-android` (min API 23), app id `rs.promapcargo.mobile`
(Debug builds `rs.promapcargo.mobile.debug`, so both can live on one device). Version:
`ApplicationDisplayVersion` / `ApplicationVersion` in `ProMapCargo.Mobile.csproj` (raise the build number
for every release). No Syncfusion or other UI kit is used: plain MAUI controls, styles in
`Resources/Styles/Styles.xaml` and `Resources/Styles/Colors.xaml` only (no per-page Resources, no
parallel design-system folders).

## Layout

- `Views/` pages + code-behind; `ViewModels/` (`ViewModelBase`, `SetProperty`, `RaisePropertyChanged`).
  `NavigationViewModel` is split into partials: `.Search`, `.Routing`, `.Guidance`, `.Gps`, `.Geometry`,
  `.Simulation` (see `promap-navigation`).
- `Services/`: `ApiClient` (+ `ApiAuthHandler` token refresh), `MobileSessionService`, `GpsTracker`
  (one shared listener with named holders), `LocationTrackingService`/`BackgroundTracking` (foreground
  service), `GpsTelemetryUploader`, `OfflineRoutingEngine` (loads `*.graphbundle`/`*.places`),
  `OfflineMapService`, `OfflineWebCache` (serves the navigation web page and PMTiles to the WebView
  offline), `SavedRouteStore`, `RecentDestinations`, `ExpenseQueue`, `StopActionQueue`, `ChatClient`,
  `LiveMessages` (foreground service for instant messages), `NotificationSync` (WorkManager, 15 min).
- Shared logic with the server lives in `OfflineRouting/` (no MAUI types there).

## Rules that bugs have taught

- Bound properties change on the main thread only: after `ConfigureAwait(false)` use
  `MainThread.InvokeOnMainThreadAsync`. Android throws for UI changes off the UI thread.
- Commands run as async void: wrap them in `SafeUi.Run(...)` so an exception is reported
  (`ErrorReporter`) instead of killing the app. One busy guard per command.
- Files the app writes (manifests, queues, caches, saved route) go through `AtomicFile`.
- GPS: acquire/release through `GpsTracker.AcquireAsync(holder)` / `ReleaseAsync(holder)`; never start
  a second listener. A last-known fix older than 2 min is ignored. `Location.Speed == 0` is a real
  value (standing), `null` means "no speed".
- Offline queues drop an item only on a refusal (400/404/409/422), never on 401/403/429/5xx.
- Large offline regions are refused on devices with too little memory (`DeviceMemory`); the graph is
  read whole into memory today (TODO: memory-map it).
- Serbian text in the UI and voice; street names from map data are Cyrillic: show them through
  `TextNormalizer.ToSerbianLatin`.
- Coordinates: format/parse with `CultureInfo.InvariantCulture`.
- The navigation map is a WebView of `/navigation?embedded=1&mobile=1` (served from the server or the
  offline cache). The app pushes state with `window.proMapMobile.applyState(json)` (`NavigationMapState`);
  route geometry only when it changed. JS changes reach phones only after the page cache refreshes.

## Build, install, publish

```powershell
dotnet build ProMapCargo.Mobile -f net10.0-android                 # compile check
pwsh Tools/release/build-release.ps1 -Build <n>                    # signed release, live on the VPS (server + APK for the phones)
pwsh Tools/release/build-release.ps1 -NoDeploy -Install            # signed release on this PC only, installs via adb
```

Release key in `%USERPROFILE%\.promap\` (DPAPI password); never in the repo. A Visual Studio Debug
build cannot update a release install (other key, other app id). Full AOT release builds take long:
say so first. Devices used for testing: Galaxy SM-S928B (phone), SM-T290 tablet (LineageOS, 2 GB).

## Verify

Compile is not "done". Say exactly what was seen on a device (adb / the `mobile` MCP server, logcat)
and what was only compiled. The navigation screen has "Simuliraj vožnju" for testing guidance
without driving.
