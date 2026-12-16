# ProMap Cargo: open work

Kept up to date after every review. Each item: what is wrong, where, and the proposed fix.
Nothing here is done without the developer's go-ahead.

Last review: 2026-12-13 (section 15: full evaluation of web and MAUI; section 11 fixes, section 12 VPS go-live). The list below is the only open list: on 2026-12-06 every open item of the
older sections was checked and either found done or moved here (the sections under "Archive" are
history; their unchecked lines are no longer tracked there). Developer's go-ahead 2026-12-06:
"ok. prihvatam sve" for the whole plan below.

## Open work (2026-12-06), in this order

### 00. Crashes of the phone app 2026-12-16 (builds 42-49)

- [x] (2026-12-16, compiled, short start on the phone; to be confirmed with the real data) The app died every 10 s to a few minutes in `libmonosgen` ("How can an object and a reference inside it not be in the same block?", SIGSEGV in `SGen worker`): the concurrent collector of Mono in .NET 10, https://github.com/dotnet/runtime/issues/123537, no fix planned for .NET 10. `AndroidEnableSGenConcurrent=false` in the csproj (checked in the APK: `major=marksweep`). Look at it again with the move to .NET 11.
- [x] (2026-12-16) What made it constant from build 46/47 on: showing a route read the whole place index of every installed region into memory for the icons on the map (Koridor Zapad: 916 MB, now 17 MB, the same 196 places). `PlaceIndex.ReadWithin`, one region, result kept per route. The "Duž rute" button waited for the same reading and gave up after 20 s without a word.
- [ ] Place search still reads the whole index of every installed region (`OfflineRoutingEngine.PlaceIndexesAsync`): with Koridor Zapad or Zapadna Evropa about 1 GB. Proposal: search in the file (memory-mapped, as the graph), or the region around the truck first.
- [x] (2026-12-16) U-turn in the offline router: `OfflineRouter.UTurns.cs` repairs a route that turns back on a road at a junction of two roads (1498 random routes in Belgrade: 209 with such a turn before, 1 after; median +0.0 min, p95 +1.5 min). No unit test yet. The packages themselves: `junctionDegree >= 3` in the builder leaves these places out; >= 2 with the next rebuild.

## 0. Native map and Dispečing 2026-12-16 (not committed, not released)
- [x] Android navigation on native MapLibre: route/passed/ban/limit lines, next-turn line, truck places with tap, camera by speed and turn, bans looked up again every minute. Seen on the SM-S928B in simulation.
- [x] Dispečing: plates and speed on the map, direction from the last move, trip progress, EU 561 bars. The `--dispatch-text/-muted/-dim/-teal/-border-strong` colours were used but never defined, so progress bars had no fill.
- [ ] Not tried yet: real GPS drive, day style, limits of a tall/heavy truck, tablet SM-T290 and Release/AOT APK.
- [ ] Next, in the agreed order: trip stops on the map, Flota uživo on the native map, search UI; then "Dodaj usput".
- [x] The 3 failing tests: PDFsharp-MigraDoc back to 6.2.4 (MIT; 6.5.1 from commit 9c7705d is AGPL and needs a key, so the RMPD PDF download threw), Pkcs 10.0.16 pinned, Serbian texts for [EmailAddress]/[Url]/[Phone]. 422 passed, 0 failed.
- [x] Map look "Cargo 3D Belgrade Max" (file from the developer) carried over to promap-dark3.json, shared by web and phone: our PMTiles, fonts and icons, not OpenFreeMap. The day style is unchanged; scripts/make-day-style.py was written for the old dark colours: check its result before running it again.
- [ ] Offline router: out and back over the same road at a junction (Miška Jovanovića -> Ustanička, 44.785477, 20.48223: 47 m right, U-turn at the next junction, 47 m back), not possible for a truck. Proposal: forbid turning back onto the same road at a junction (or a large penalty) unless it is a dead end; check the region packages.
- [ ] The repo folder has a Windows Low integrity label (likely the Codex sandbox): programs started from it cannot write to AppData. Fixed only for `ProMapCargo.Mobile/bin`; the whole repo: `icacls . /setintegritylevel "(OI)(CI)M"` (developer decides).

### 1. Now
- [x] Commit the Poruke work (f57ea03) and bring `main` up to date (fast-forward).
- [ ] iTrack share link expires 2026-12-31: make a new link in iTrack, add it on /vehicles/itrack, remove the old one (developer: needs the iTrack account).
- [x] (2026-12-06) Debug app `rs.promapcargo.mobile.debug`: not in the phone's main profile any more; adb cannot see the Secure Folder (user 150): if it is there, remove it by hand.
- [ ] Try build 26 on the phone: Poruke photo / video / PDF / location, preview, Maps link.

### 2. Before production (security)
- [ ] HTTPS: later (developer 2026-12-07: HTTP in Docker for now). Then `usesCleartextTraffic=false` and `Cookie.SecurePolicy = Always`.
- [x] (2026-12-06) Base `docker-compose.yml`: Postgres and OSRM published on 127.0.0.1 only (not reachable from the LAN). It stays a development file (Development mode, seed, dev password): production only with `docker-compose.prod.yml`.
- [x] (2026-12-06) S6 `Accounts:AllowSelfRegistration` (default on, with approval as before; off in `docker-compose.prod.yml`): page, menu link and login link follow it.
- [x] (2026-12-06) S8 The reset link/token is never logged; without an e-mail provider "Zaboravljena lozinka" sends people to their administrator (new password on Korisnici i pristup). Real e-mail: done 2026-12-12 (mailcow SMTP, section 14).
- [x] (2026-12-06) S13 Two-step sign-in: /Account/TwoFactor (QR code drawn by the server with QRCoder, first code, 10 recovery codes, off with a code), /Account/LoginWith2fa after the password ("zapamti računar" 14 days), phone sign-in asks for the code (`code`, new optional field; app login shows the code field). Required for Administrator/Master where `Accounts:RequireTwoFactorForAdmins=true` (production compose). Tested end to end on a local run with it required (admin account put back afterwards). The app part is compiled, not yet on the phone (next release build).
- [x] (2026-12-06) S11 Truck-ban popup: truckban.eu text as text only.
- [x] (2026-12-06) S14 `api/mobile/errors`: at most 100 reports a day per device/IP (the phone keeps refused ones).
- [x] (2026-12-06) S15 iTrack tokens encrypted (Data Protection, keys in the Docker volume), hash for duplicates, last 6 characters shown; migration `TelematicsTokenProtection`. The sync runs only in the container (`Telematics:ITrack:Enabled`), so a local run never encrypts with other keys; seen on Docker: both links encrypted and syncing.
- [x] (2026-12-06) S10 Security headers (`Infrastructure/SecurityHeaders.cs`); CSP still allows inline scripts (pages have inline handlers): 29 pages checked, nothing blocked. Strict CSP needs the inline handlers moved to files.
- [x] (2026-12-06) C1 iTrack sessions: ConcurrentDictionary.
- [x] (2026-12-06) `scripts/backup-db.ps1`: company data (graph rows left out, rebuildable) + uploaded files, `%USERPROFILE%\promap-backups\db`, kept 14 days, Task Scheduler "ProMap Cargo backup baze" every day 02:30; restore steps in the script. First backup checked with pg_restore --list.
- [x] (2026-12-06) C4 `DataRetentionService`: GPS positions older than 180 days and sign-in records older than 90 days, daily, in batches.

### 3. Navigation and phone
- [ ] Drive test of the 2026-11-29 navigation work (exits, arrival, camera, lanes) after "Ažuriraj" of the offline packages of 2026-11-30.
- [x] (2026-12-07) U-turn at the start, part 1: the phone router takes the truck's direction of travel (GPS course, only when the route starts where the truck is) and leaving against it costs 5 min. Probe on serbia: Bulevar kralja Aleksandra heading SE to Terazije no longer turns on the road; it now goes 60 m on and turns at the first junction.
- [ ] U-turn part 2 (the real cause): the phone graph has one node per junction with no turn cost, so going back the same road is free at every junction (the server router too, outside turn-restriction via nodes). Fix in the bundle builder: split real junctions (3+ roads) like restricted ones and leave "back the same road" out of the exits (format unchanged, older apps read it). Needs a rebuild of every package: do it together with M5 (lanes/exits/limits), once. Then the same rule in `PostGisAStarRouter` (state with the incoming way).
- [ ] Messages with the app closed arrive within ~15 min only; instant needs push (FCM, an external Google service): developer to decide and give a Firebase project.
- [x] (2026-12-08) Offline graph memory-mapped on the phone (`GraphBundle.Map`, `BundleArray<T>`): same route, .NET heap 48 MB instead of 336 MB for Srbija (no U-turns), load 26 ms instead of 143 ms; the device-memory check asks for 30 % of the file instead of 150 %. Package format unchanged (rebuilt Srbija identical except the build time).
- [x] Day map style (2026-12-08, M7). Voice postponed by the developer.

### 4. Missing features
- [x] (2026-12-06) Proof of delivery: phone screen "Dokaz isporuke" (photos from camera/gallery reduced to 1600 px, signature with a finger, recipient, note), offered after "Završi stanicu" on unloading; kept on the phone without signal (`DeliveryProofQueue`, sent when the connection is back). Web trip details show it under the stop (photos, signature, recipient, time); `TripStopDetails.proof` is a new field. Compiled; not yet tried on the phone. A re-send after a lost answer adds its photos once more (server merges by stop).
- [x] Pre-trip check of the vehicle (2026-12-08, M2).
- [x] (2026-12-06) Truck ban on the route (phone): `OfflineRouting/RouteBans.cs` (countries along the route every ~2 km with their hours at the route's average speed, bans met; 3 tests), the saved ban calendar as UTC windows (`TruckBanSummary.Windows`), a warning line on the route card of Navigacija ("Zabrana vožnje na ruti: Hrvatska sub 12.12. 07:00–22:00, ulazite oko 09:40"). Compiled. Web too (2026-12-07): the route answer has `bans` (new field, `RouteBanCheck` over the approved nationwide bans), shown in the warnings card of the web planner; seen on Docker: field present, empty on Beograd-Zagreb (no ban there in the next days).
- [x] Duplicate expenses: already done before 2026-12-06 (the phone sends `ClientId`, the server returns the existing cost; unique index company + client id).
- [x] (2026-12-06) `api/business/orders/overview`: `costsAmount` now in the order's currency only, `costsByCurrency` (new) lists every currency apart. No client read the old sum.
- [x] Phone "Flota uživo" (already in the app, M6).

### 5. Data (go-ahead 2026-12-06)
- [x] (checked 2026-12-06) The three Rados profiles were already merged earlier: one profile "Rados" (DRV-0001), linked to vozac@vozac.com, on PŽ 047-BV.
- [x] (checked 2026-12-06) "Stefan Ilić" no longer exists (demo data removed 2026-10-31): nothing to restore.
- [x] (2026-12-07) "Nemanja Tomic": DRV-002 merged into DRV-0002 (the one with the account): phone +381606006337, hire date and PZ 025 OU taken over, every reference moved, audit "Driver.Merge", backup before. Cause: an account could not be linked to an existing profile (the edit form locked it), so a second profile was made on "Novi vozač"; and nothing checked for the same driver. Fixed: `DriverDuplicates` (same licence / phone / e-mail, or same name of a profile without account; 6 tests) refuses a second profile, "Izmena vozača" links an account, "Korisnici i pristup" links the existing profile instead of making one. Also: "već postoji" errors of drivers and vehicles were InvalidOperationException (HTTP 500 / page error), now 409 with the message; "vozač ne može menjati" is 403.
- [x] HTTPS: developer 2026-12-07: stays HTTP in Docker for now.
- [ ] Order "4" has 0/0 coordinates on both stops: the developer picks the real places (cannot be guessed).
- [ ] Test accounts proba.odobrenje@… and vozac@vozac.com: kept (no delete in the UI; deleting is irreversible).

### 6. Engineering
- [x] CI (GitHub Actions) (2026-12-08, E1).
- [x] `global.json` and `Directory.Build.props` (2026-12-08, E2).
- [ ] Tests for authorization (who may call what) and integration tests with a database.
- [x] Structured (JSON) logs in production (2026-12-08, E4), with RequestId / UserId / CompanyId in every line of a request (logging scope).
- [ ] Large files: `promap.css` (~20k lines), `navigation.js` (~5k), `NavigationViewModel` (~2.1k): split by area.
- [ ] Visual Studio and a command-line build must not run at the same time on ProMapCargo.Mobile; Claude builds the app into `obj/cli`, `bin/cli` with `-nodeReuse:false`.

### 7. Proposals 2026-12-07 (review "predloži najbolje izmene i nove mogućnosti"; developer decides)

Fixes still open from the plan: release build 27 (2FA code field, proof of delivery, bans on the
route) is installed on the test phone 2026-12-07, smoke test on the phone and `-Publish` still to do; U-turn after the start (the phone router is node-based
Contraction Hierarchies: a real turn cost needs edge-based packages; cheap fix: use the GPS heading
to prefer the start direction); bans also on the web route planner; strict CSP (move inline handlers).

Web:
- [x] (2026-12-07) W1 Fuel from iTrack: `vehicle_fuel_samples` (every 5 min or on a 3 L change, kept 365 days), `FuelAnalysis` (consumption l/100 km from 50 km, refuels ≥15 L, drop ≥10 L while standing; 6 tests), "Gorivo (iTrack)" on the vehicle details, alert `FuelDrop` (one per vehicle in 6 h). Still open: consumption per trip / driver in Izveštaji, once there are a few weeks of samples.
- [x] (2026-12-07) W2 Maintenance by km and date: "Redovni servis na svakih (km / meseci)" in the vehicle form (`vehicles.service_interval_km/_months`), `MaintenancePlan` (from the last service entry, soon = 2.000 km / 30 days; 6 tests), "Redovni servis" on the vehicle details, `MaintenanceReminderService` every 6 h raises one `ServiceDue` alert per vehicle, a service entry in Usklađenost resolves it.
- [x] (2026-12-07) W3 Customers: `customers` (name unique per company by TextNormalizer key, PIB 9 digits for RS, address, contact, currency, payment days, active), `transport_orders.customer_id`; page Operacije · Kupci (live search, orders and agreed prices per currency) and the form; the order's "Firma" offers the register and brings the currency; a new name on an order becomes a customer by itself; old orders were linked at start-up.
- [x] (2026-12-07) W4 Invoices from orders: `invoices` + `invoice_lines` (number per company and year, customer and issuer copied at issue, VAT 20/10/0 % with the Art. 24 exemption note, due date from the customer's payment days), Analitika · Fakture (open / overdue receivables, per customer, filter), Nova faktura (delivered orders with a price, each invoiced once; a cancelled invoice frees them), the invoice as an A4 sheet ("Štampaj / PDF" through the browser, no PDF library), paid / undo / cancel; Podešavanja · Podaci firme (PIB, MB, account). Not tried end to end: the only order is not delivered yet. Not SEF: e-invoices to Serbian firms still go through SEF (separate integration, needs the developer's API key).
- [x] (2026-12-07) W5 Tracking link for the customer: `order_tracking_links` (32-byte random token, 1-90 days, revocable, view count); "Praćenje za kupca" on an order (make, copy, open as customer, revoke); public /t/{token} (no sign-in, noindex, 60 requests/min): status, loading/unloading/border stops, last vehicle position (phone or iTrack, only on the road), ETA to the next stop (route left or straight line x 1,25 at 65 km/h), proof of delivery with photos/signature (only this order's files). No price, driver or other orders. Tried: link made, opened without cookie, wrong code 404, revoked 404 (one revoked test link stays in the table).
- [x] (2026-12-07) W6 Trip calculation: Nalozi · Kalkulacija ture (also "Kalkulacija" on an order): truck route from the server, km per country, fuel (vehicle's iTrack consumption or 32 L/100), tolls per country (`TripCalculation:TollEurPerKm`, estimates), driver days by EU 561, other costs, empty return; suggested price at a margin, profit, margin and €/km against the offered price; bans on the route. Outside the server network (e.g. Vranje–Barselona) an estimate by the straight line x 1,25 at 65 km/h, or km/hours typed by hand. `TripCalculator` 4 tests.
- [x] (2026-12-08) W7 Geofences: `GeofenceService` every minute, the newest position (phone or iTrack) of each active trip against its next stop: slow within 250 m (border 600 m) = arrival, 800 m away (border 1,5 km) = departure with waiting minutes; the last stop is not closed by itself (proof of delivery), leaving it raises `TripNotClosed`; audit "Geofence.*"; `Geofence:Enabled`. `GeofenceRules` 6 tests. Not seen live yet (no trip on the road). Parking / depot zones of their own: not done.
- [x] (2026-12-08) W8 Reports: "Zarada po klijentu / vozilu / vozaču / mesecu" (delivered orders in the period, per currency: price, costs of the order and its trips without driver payments, driver's share, profit, margin; costs in another currency listed apart) and Excel export of every report (OpenXml, numbers as numbers; also api/reports/{type}?format=xlsx). The report "PDF" button no longer uses an inline handler. Empty until orders are delivered.
- [x] (2026-12-08) W9 Driving behaviour: report "Ponašanje u vožnji" (also Excel): speeding episodes per vehicle from its positions, over the vehicle's own limit + 5 km/h for a minute or more (`SpeedingAnalysis`, 3 tests). First run 01.11.–08.12.: PŽ 047-BV 3 episodes, max 127 km/h (16.11.). Still open: speeding against the road's limit (needs the road under each point), engine idling (needs the RPM sensor, which the iTrack links do not send now).
Phone:
- [ ] M1 Push (FCM) for messages and alerts with the app closed (needs a Firebase project).
- [x] (2026-12-08) M2 Pre-trip check: phone page "Provera vozila" (11 items, note per problem, damage photos, odometer; kept without signal in VehicleCheckQueue), asked once a day at "Započni turu" (can be skipped) and as a home tile; server `vehicle_checks`, a problem opens a vehicle fault and a `VehicleDefect` alert; web Vozila · Detalji "Provere pre polaska". In the next release build; not tried with a driver account yet.
- [x] (2026-12-07) M3 Driving and rest time by EU 561/2006: `OfflineRouting/DrivingRules` (4 h 30 / 45 or 15+30, 9 h and 10 h twice a week since the last 9-h rest, 56 h a week, 90 h in two weeks, weekly rest 6 x 24 h after the last 24-h rest; 7 tests); `DrivingTimeTracker` keeps 15 days of driving stretches, the "Vožnja" card shows time to the break and left today, details list all limits, a phone notification 15 min before and when exceeded. In the next release build.
- [x] M4 Truck parking and fuel stations along the route: already in the app ("Duž rute" in navigation, from the offline place index); (2026-12-08) the time to each place (~70 km/h) added to the distance.
- [ ] M5 Lanes, exit numbers, speed limits on the phones: rebuild the offline packages (data, hours).
- [x] M6 Fleet live for dispatch: already in the app ("Flota uživo", FleetMapPage: map, list with filter, details in place, every 15 s).
- [x] (2026-12-08) M7 Day map style: `wwwroot/styles/promap-day.json` made from the dark style by `scripts/make-day-style.py` (run again after the dark style changes); the map scripts take `?theme=day|night|auto` (auto: day 7-19 h) or the browser's choice; phone Podešavanja · "Izgled mape" (Noćna / Dnevna / Automatski). Seen rendered in the browser; on the phone in the next release build. Voice: already on (Podešavanja · Glasovno navođenje).
- [x] (2026-12-08) M8 Fingerprint unlock: Podešavanja · "Otključavanje otiskom prsta" (fingerprint / face; from Android 11 also the phone's PIN), asked when the app opens signed in and after 2 minutes away; lock page without a way around it (`BiometricLock`, Xamarin.AndroidX.Biometric 1.1.0.33 with Activity/Fragment Ktx pinned to the same versions).
- [x] (2026-12-08) M8b English for foreign drivers: Podešavanja · Jezik (Srpski / English, applies after reopening); `Localization/Loc` + XAML `{loc:T Text='...'}` on 301 texts of 19 pages and the home tiles; translations in `Resources/Raw/i18n/en.json` (259, Serbian text -> English; a missing one stays Serbian). Still Serbian: messages from C# code (notifications, errors, dialogs, ~600) and the voice / maneuver texts of navigation (ManeuverPlanner) - next step, page by page.
Engineering:
- [x] (2026-12-08) E1 CI: `.github/workflows/ci.yml` (server: build, tests, vulnerable packages as a warning, test results; Android: MAUI workload + Debug build on windows-latest, no signing). Runs after the push to GitHub; not run yet.
- [x] (2026-12-08) E2 `global.json` (SDK 10.0.100 or newer, so the local SDK 11 still builds) and `Directory.Build.props` (nullable, implicit usings, deterministic, CI build, NuGet audit of all packages).
- [x] (2026-12-08) E4 Structured logs in production: JSON console logs with scopes and UTC times (`docker-compose.prod.yml`), EF Core at Warning.
- [x] (2026-12-08) E3 Authorization tests through the whole app (`AuthorizationTests`, WebApplicationFactory, "Testing" environment, no background services, no seeding, read only): anonymous API 401/403, pages to sign-in, POST without antiforgery refused, a wrong tracking code 404 + noindex. Run when PROMAP_TEST_POSTGRES is set (locally 15/15 against the dev database); CI starts an empty PostGIS for them (not run yet: the app creating its schema on an empty database is to be seen there). Still to add: the same calls signed in as a driver / dispatcher.
- [ ] E5 Split the largest files (navigation.js 5.000+ lines, NavigationViewModel, ITrackSyncService, OrderService): not done; a refactor to do with the developer, piece by piece, with the phone tested after each.

### 8. Admin page (2026-12-09)
- [x] User actions now open separate dialogs outside the scrollable table; icon hit areas are 44 px.
- [x] Role and user permissions use Serbian labels and checkboxes; audit IPs resolve to city through the existing IP location service. New account-admin audit entries now record the request IP; older records without an IP cannot be resolved. Shared CGNAT range (100.64.0.0/10) is treated as non-geolocatable.

### 9. Alerts page (2026-12-09)
- [x] `Pages/Alerts/Index.cshtml` already combines operational alerts and driver costs/checks in one newest-first list; search, category and status filters apply to both. Costs link to `/finance`; checks link to the vehicle's existing `#vehicleChecks` details. `_AlertPanel.cshtml` is only for operational alerts and is not a second report panel.
- [x] First load now selects the existing “Svi statusi” filter: clean vehicle checks were mapped to `resolved` and were hidden by the former default “open”. No new UI or API/DB changes.
- [ ] When a vehicle check reports defects, it may appear beside its `VehicleDefect` operational alert. Decide whether to retain both records or avoid the duplicate in the existing list; current local data has no defective checks to verify the intended presentation.

### 10. Finansije i akontacije po turi (2026-12-09)
- [x] `/finance` no longer dereferences a missing active trip in the Administrator company view; the former `ActiveTrip.Budget.Amount` caused the page to fail. The breakdown now shows only that selected trip's RSD advance as "Dinarsko zaduženje".
- [x] Order create/edit accepts separate EUR and RSD advances; migration `TripAdvancesByCurrency` preserves existing amounts in the currency already stored on each order. Finance, order details, trip details and the driver portal carry the separate amounts.
- [ ] Verify expense approve/reject and the EUR/RSD display with real costs and an Administrator on a running database. Existing TODO note: real cost rows and save/approve were not previously tested; no costs were created for this change.
- [ ] Complete the requested strict audit of all project code before reporting it as complete. No DeepSeek integration was available in this session; no repository code was sent to an external service.

### 11. Review 2026-12-09 evening (web at 1500/390 px, API, phone error reports, data; nothing fixed without a go-ahead)

Seen running: every web page through `.claude/skills/run-promapcargo/driver.mjs sweep` (no console errors,
no HTTP errors, no page-wide horizontal scroll); phone error reports in `audit_logs` (MobileDevice).
Read from the code only: the causes below. Not run: `dotnet test` (aborts in Claude's shell: testhost
"Access is denied" opening its parent; in a docker SDK container the API build stalls on wwwroot) - to run
by the developer in his own terminal.

- [x] iTrack "GREŠKA ... OutOfMemoryException" (go-ahead "Isolate + measure"): `ITrackSyncService.AddressAsync` treats the address as optional, `OfflinePlaceGeocodingService` does not retry a failed load for 10 min and keeps a previous index. Deployed (`docker compose up -d --build api`, go-ahead): both links LIVE, addresses without the settlement name.
- [x] (2026-12-10: shared strings in `OfflinePlaceGeocodingService.Load`; check on the server after the docker rebuild that `api/geocode` answers and the log has "Place search loaded") Server place index does not fit: all `wwwroot/offline-bundles/*.places` (10 regions, 6.3 M places) need 1.75 GB heap, ~2.9 GB while loading, in a 4 GB container already at ~3 GB; `api/geocode` (web place search) fails until fixed. Measured options: shared strings in `OfflinePlaceGeocodingService` (1.75 -> 1.0 GB, peak stays ~2.8 GB); plus a streaming reader in `OfflineRouting` (also the peak; shared with the phone); or a larger container limit. Developer decides.
- [x] (developer, 699577a: BiometricLock fails closed) Fingerprint lock fails open (phone, build 33): `BiometricPrompt.Authenticate` throws "FragmentManager is already executing transactions" 14x on 09.12. (called from the lock modal's onResume: `MainThread.BeginInvokeOnMainThread` runs inline on the main thread, so the 400 ms delay of build 29 does not help); the exception leaves `LockAsync`, its `finally` pops the lock page and `SafeUi` swallows it: the app stays unlocked. Fix in `ProMapCargo.Mobile/Services/BiometricLock.cs`: post the prompt to the next loop turn (Handler/DecorView `Post`) and on any exception complete with `false` so the lock page stays ("Otključaj" retries).
- [x] (2026-12-10: AppShell transient, `App.CreateWindow` builds a new shell for a recreated window and returns to the start route; routes registered once, chat badge handler detached; test with "Ne čuvaj aktivnosti") Shell crashes when Android recreates the activity (phone, build 30: 5x ObjectDisposedException `ShellToolbarTracker`, 4x "ShellSectionRenderer did not call through to super.onDestroy()" on 09.12.): `App.CreateWindow` returns `new Window(appShell)` with the same AppShell instance (`App.xaml.cs:60-63`) while the old activity's renderers are destroyed over it. Fix: a new AppShell for a recreated window (state that must survive moves out of the shell); test with "Ne čuvaj aktivnosti" in Developer options.
- [x] (699577a) Web /trips at 390 px: the trip list is pushed off screen (`.pm-trip-layout`, `promap.css:19502`, columns `250px minmax(0,1fr)` with no breakpoint). Fix: one column under ~900 px.
- [x] (2026-12-10: display transliteration in `ToSerbianLatin` + `TextNormalizerTests`; `Key()` left as is because the installed place indexes on the phones hold keys built with it) Place names half Cyrillic, e.g. "Ubылinka" on Dispečing: `TextNormalizer.ToSerbianLatin` (`OfflineRouting/TextNormalizer.cs:25`) maps only Serbian Cyrillic; Russian/Ukrainian/Macedonian/Bulgarian letters (ы й я ю щ ь ъ э ё ѓ ќ ѕ і ї є ґ) stay. `Key()` also lacks і ї є ґ (Ukrainian names do not match Latin typing). Shared with the phone (display and search).
- [x] (2026-12-10: `_DispatchSide.cshtml` counts ActiveTrips) Dispečing "Ture u toku (N)" counts planned trips too (`DispatchQueries.cs:35`, `_DispatchSide.cshtml:9`): "(1) · 1 planirano" with nothing on the road. Count Active/Paused in the title.
- [ ] Data: order "2" is Assigned while its trip is Completed (trip started 13.11., no completion audit: from before completion marked the order delivered). So it cannot be invoiced and is missing from the profit reports. Developer decides how to correct it (no DB change without a go-ahead).
- [ ] /privatnost (needed for Google Play): shows "[podesiti PrivacyPolicy:Publisher/Address/Email/UpdatedOn]" (empty `PrivacyPolicy` in appsettings.json) and says data travel "šifrovano (HTTPS)" while the server is HTTP.
- [x] (2026-12-10; the "Sistem online" chip is hidden under 1450 px on every page, not a bug) Finansije: header of the card "Finansije po vozaču" has no inner padding (title on the card's edge); the "Sistem online" chip shows only on this page.
- [x] (2026-12-10: labels say what is counted: "Vozila" without trailers, "Ispravno"/"Ističe" and the filters with trailers) Usklađenost: KPI "Ukupno vozila 2 / Ispravna 2" but filter "Sva vozila 4 / Ispravna 4" (the filter counts trailers): label or count to align.
- [x] (2026-12-10) Admin (/Account/Admin/Index): no `ViewData["Title"]`, the top bar and the tab say "ProMap Cargo".
- [x] (2026-12-10: `.validation-summary-valid { display: none }`) 2FA code page (/Account/LoginWith2fa): an empty dark box above "Kod".
- [ ] Decision: map labels of Kosovo/Albania cities in the local language (Pejë, Prishtinë, Shkodër, Tiranë) while countries are in Serbian.
- [x] (2026-12-10: `#else` in `AppUpdateService.CheckAsync` and `UpdateCheckWorker.Schedule`) Minor: with `PLAY_STORE` the code after `#endif` in `AppUpdateService.CheckAsync` is unreachable (CS0162).
- [ ] Not run yet: `dotnet test` (new `TextNormalizerTests`; developer in his own terminal), `npm run assets:min`, docker API rebuild (toaster, Razor fixes, place index), new APK on the phone.
- [x] (2026-12-10) Release to the VPS: `Tools/release/deploy-vps.ps1` (backup, checkout of the pushed commit, API rebuilt with docker-compose.prod.yml, `/health`, automatic rollback, APK upload) and `build-release.ps1 -Deploy`. Needs `%USERPROFILE%\.promap\vps.json` and the VPS from section 12.

### 12. VPS go-live (2026-12-10)
- [ ] (script ready: `deploy/vps-setup.sh`; needs the VPS) VPS: Ubuntu 24.04, at least 8 vCPU / 16 GB RAM / 200 GB NVMe (graph ~33 GB, PMTiles, offline bundles, OSRM, backups, image builds). Docker Engine + compose plugin, user `deploy` in the docker group, SSH key only, firewall 22/80/443.
- [x] (2026-12-10: Caddy in `docker-compose.prod.yml` + `deploy/Caddyfile`, API on 127.0.0.1 via `API_BIND`; DNS still to set) Domain + HTTPS: reverse proxy (Caddy or nginx + Let's Encrypt) in front of the API, WebSockets for SignalR, `ForwardedHeaders:KnownProxies`; port 8080 only on 127.0.0.1 in prod.
- [x] (checked 2026-12-10: cookie `SameAsRequest` is Secure behind Caddy through X-Forwarded-Proto, HSTS from Caddy and the app, security headers already in `Infrastructure/SecurityHeaders.cs`; the APK from `-Deploy` has the HTTPS address; `usesCleartextTraffic` stays for LAN installs) After HTTPS: `Cookie.SecurePolicy = Always`, `UseHttpsRedirection`, security headers (S10), app default server `https://...`, `usesCleartextTraffic=false`.
- [x] (generated by `deploy/vps-setup.sh`) `.env` on the VPS: POSTGRES_PASSWORD, MOBILE_AUTH_SIGNING_KEY (32+ characters), PUBLIC_ORIGIN; never in git.
- [ ] (script ready: `scripts/vps-sync-data.ps1 [-Database] [-Uploads]`) One-time data copy: database (with the graph, or rebuild with `scripts/build-server-graph.ps1 -Import`), `osm/*.osrm*`, `wwwroot/maps`, `wwwroot/offline-bundles`, `wwwroot/styles`, `wwwroot/fonts`, uploads volume, DataProtection keys (or everyone signs in again).
- [x] (2026-12-10: `Bootstrap__AdminEmail/Password` in `.env` creates it once when no administrator exists) First administrator on the VPS (seeding is off in prod), 2FA on. After a DB copy: change or deactivate the development accounts.
- [x] (2026-12-10: `deploy/vps-backup.sh`, cron 02:30, `BACKUP_REMOTE` for an off-server copy; restore test still to do) Backups on the VPS: daily cron (pg_dump without the graph + uploads), copied off the server; one restore test.
- [ ] SMTP (password reset) and FCM push (Firebase project) configured on the VPS.
- [ ] Phones: new build with the public HTTPS address as default (`-ServerUrl` for Play), existing phones switch in Podešavanja.
- [ ] /privatnost: real publisher, address, e-mail and date in `PrivacyPolicy` (developer supplies them).
- [ ] CI on GitHub green (`.github/workflows/ci.yml`), then release only from `main`.
- [ ] Memory on the VPS: API container limit stays 4 GB (place index ~1 GB after the fix), Postgres 6 GB, OSRM 4 GB.
- [x] (2026-12-10) Vulnerable packages: Identity/JwtBearer/EF Design 10.0.14 -> 10.0.16, `Microsoft.Bcl.Cryptography` 10.0.16 pinned (was 10.0.2, high).
- [x] (2026-12-10) Web: popup offering the Android app (`wwwroot/js/core/app-install.js`): on Android "Preuzmi i instaliraj" with steps, on a computer the address to open on the phone; not inside the app or on iOS; "Ne sada" 14 days, "Ne pitaj ponovo". Needs the docker rebuild to show (layout, login, welcome page).
- [ ] Runbook: `docs/vps.md`.
- [x] (2026-12-10) Clicks on icons lost (menu button, profile, icon buttons worked only on their edges): `lucide.createIcons()` redrew every icon and the MutationObserver in `icons.js` called it again every frame. `icons.js` now draws only new placeholders. Checked: 0 icon swaps in 2 s, clicks on the menu and profile icons work.
- [x] (2026-12-10) 14 px band above the top bar: `body { margin-top: 14px }` (699577a) removed; the sidebar checkbox is 1x1 px at 0,0, clipped.
- [x] (2026-12-10) /Account/ForgotPassword had the sidebar and the top bar: standalone page like /login (needs the docker rebuild).
- [ ] VPS 45.159.230.132 (promapcargo.rajcicrados.rs) already runs nginx for other sites (autooglasi): ProMap goes in as one more nginx site (`deploy/nginx/promapcargo.conf`, certbot); Caddy only on an empty server (`docker-compose.caddy.yml`). SSH port 22 is closed from here: real port and root/sudo access needed. RAM/disk of the server unknown (needs ~14 GB RAM, ~120 GB free).
### 13. 2026-12-11
- [x] Committed the 2026-12-10 work (8799874). Ture: "Status ture" filters fill the panel (the shared `.pm-filter-group` centred them); Klijenti: icon actions like Admin (`.pm-icon-actions` / `.pm-icon-action` in promap.css); Poruke: on wide screens the chat fills the work area (page heading hidden, title in breadcrumb/tab). Docker API rebuilt, checked at 1440 and 390 px (56488b7).
- [ ] DeepSeek review of `main..zavrsna-faza` not done: the DeepSeek account has no balance ("Insufficient Balance"). The diff is ~1.5 MB, so it has to go in parts (`-Paths`; note `-File` with an array splits the paths, call the script with `&`).
- [x] VPS live: https://promapcargo.rajcicrados.rs (systemd API in /var/www/promapcargo/publish, docker PostGIS + OSRM, nginx + certbot; docs/vps.md). Database copied (without the importer staging tables), keys, uploads, maps, packages, OSRM; APK build 34 with the HTTPS address. Release: `deploy-vps.ps1` / `build-release.ps1 -Deploy` (backup, swap, /health, rollback, git push). Data: `update-all.ps1` -> `vps-sync-data.ps1` (changed files + graph version in one checked transaction). Scheduled: VPS backup 02:30, PC pull 04:00, monthly data update first Sunday 01:00 (`install-automation.ps1`), unattended-upgrades, API restart after a .NET update, OSRM pinned.
- [ ] VPS: development accounts (admin@admin.com, vozac@vozac.com, ...) came over with known passwords: change or deactivate. Phones already installed: server address in Podešavanja. Old docker-only files (`deploy/vps-setup.sh`, `deploy/compose.sh`, `docker-compose.caddy.yml`, `deploy/Caddyfile`) no longer match the server: remove or keep for a fresh server.
- [x] (0a00686) npm advisory GHSA-rj75-hqrm-r3gf (postcss-selector-parser, Tailwind build only) fixed; GitHub still shows it until `zavrsna-faza` is merged into `main`.
- [x] (fe5e826) iTrack on the VPS: sync was off (only on by default in Docker) and the tokens could not be read (Data Protection is per app folder). `Telematics__ITrack__Enabled=true`, `DataProtection__ApplicationName=/app/` in api.env; both links syncing.
- [x] VPS: admin 2FA no longer mandatory (developer 2026-12-11: same as dev, on/off in Moj nalog).
- [ ] Place index memory: all 10 `.places` = 6.3 M places, API ~4.4 GB RSS on the VPS (heap limit raised to 4.5 GB, MemoryMax 6G; local docker 4g still fails to load it). `koridor-zapad` + `zapadna-evropa` (390 of 560 MB) overlap other regions: de-duplicate in `OfflinePlaceGeocodingService` (or index only non-overlapping regions on the server).
- [ ] iTrack is now read by both the local docker API and the VPS (separate databases): turn it off locally once the VPS is the only real server.
- [x] Removed the 91 `syncfusion-*` skills and the stale `.github/*/SKILL.md` (8e517f4).
- [ ] Cleanup still to decide (developer): in `.claude/skills` (Syncfusion unused), stale `.github/*/SKILL.md` Copilot skills, `.ai/`, `Importer/` (check if still used), `wwwroot/data/truck-ban-countries.geojson` (2.3 MB in git).

### 14. Mail (2026-12-12)
- [x] Mail (plan `docs/superpowers/plans/2026-12-11-mail.md`, commits 5cfd23b..7dc9834): system mail over mailcow SMTP (reset, welcome), ProMap mailboxes from Administracija, mail accounts with password in Moj nalog, new /mail page and "Mail" in the sidebar (Poruke untouched), background sync with live unread count. Final review: 8 important findings fixed (7dc9834).
- [x] VPS: mailcow API key, `promapcargo@rajcicrados.rs`, `Mail__*` in api.env, deployed; migration `20261212134913_Mail` live; SMTP send + IMAP read checked from the server.
- [ ] Live end to end by the developer: "Zaboravljena lozinka" to a real inbox (not spam?), admin creates a test user with a mailbox (welcome mail), send/receive on /mail, badge within 2 min, deactivate the test user.
- [x] Mail in the MAUI app (9893dd2, build 39), redesigned 2026-12-12 (build 40, published 2026-12-12 with deploy cb9631c): folder chips, avatars, floating "Novi", reader with icon toolbar and reply bar, compose as lines. Seen on the phone: list and compose; reader not yet seen with real mail.
- [x] (2026-12-12) Live sync wrote nothing: message dates with an offset (+01:00) were refused by Npgsql (timestamptz needs UTC), so every folder stayed empty. Fixed in 80e84ce (`MailSyncer` stores UTC, test `Sync_DateWithOffset_StoredAsUtc`); live since deploy cb9631c, admin box synced 4 mails without error.
- [x] (2026-12-12) "ProMap mail server trenutno nije dostupan": the API reaches mailcow over IPv6, which was not in `API_ALLOW_FROM`; added on the VPS and in docs/vps.md.
- [x] (2026-12-12) Dev and live share the ProMap mailboxes (1e4945d): password derived from `Mail:BoxSecret` (same in api.env and .env), "Napravi ProMap mail" connects an existing mailbox (same address and name) instead of making a second one. Dev PC 109.93.177.171 allowed on the mailcow API (dev only; phones never call mailcow). Checked: dev Admin and live Admin both sync admin.promapcargo@ (4 mails, no error).
- [ ] Mail minors deferred from the review: stale server folders not removed; CryptographicException -> 500 on edit/attachment/send; body response without `Referrer-Policy: no-referrer` and CSP `sandbox`; "Prikaži slike" bar misses CSS/srcset images; /mail does not sync on open; triple sanitize per opened mail; large mails fully in memory; subject CR/LF not stripped; Master without `mail.use` (Moj nalog vs API); cross-user 404 tests for body/attachment/flags/move/sync; password from another key ring skipped without a message.

### 15. Full evaluation (2026-12-13)
- [x] License: MIT, © 2026 Radoš Rajčić (`LICENSE`, `Infrastructure/Web/ProductLicense.cs`), /licenca page, line in the footer of every page, Podešavanja in the app (shared file), assembly metadata in `Directory.Build.props`.
- [x] Share preview: Open Graph + Twitter tags (`Pages/Shared/_SocialMeta.cshtml`) on all public pages, image `wwwroot/img/og-promapcargo.png` (1200x630).
- [x] 9 tests always failing (OrderAdvances, OrderCurrencyChange: int InlineData into decimal?), CI red on every push: fixed, suite 307 passed / 0 failed / 5 skipped.
- [x] (d8dcb29) Antiforgery cookie Secure (SameAsRequest); HSTS 365 days; `.editorconfig` with .NET conventions (suggestion level); `build-release.ps1` writes -Version/-Build into the csproj; `.superpowers/` scratch untracked.
- [x] Live 2026-12-13 (53d207e, APK 1.2 build 42 published): checked from outside: /health Healthy, HSTS max-age=31536000, antiforgery cookie `secure`, /licenca and the footer line, og:image 200 image/png, api/mobile/app/latest = 42.
- [x] Live 2026-12-14 (57a0a8d, APK 1.2 build 43 published): Dispečing moves vehicles live (glide between fixes, map follows the chosen vehicle, 12-h path grows); every release goes to the VPS by default (`build-release.ps1`, `-NoDeploy` = this PC only). Checked from outside: /health Healthy, api/mobile/app/latest = 43, APK GET 206 for an anonymous Android browser, install popup on / shows 1.2 and the notes. Tests not run here (testhost "Access is denied" in this shell): run `dotnet test Tests/ProMapCargo.Tests` in a terminal.
- [x] (2026-12-14, not released yet) App: the back arrow and Android "Nazad" on Podešavanja and Offline mape went to the home screen; now back to the screen they were opened from (Profil, Navigacija, Podešavanja, sign-in) (`AppNavigation.BackAsync`). Compiled only, not seen on a device. Web /licenca and /privatnost: "Nazad" button (back to our previous page, otherwise /), /privatnost links Početna and Licenca. Checked the button in a browser harness.
- [ ] GitHub Actions does not start any job: the account is locked for a billing issue (developer: GitHub Settings > Billing). Not a code failure.
- [ ] VPS: dev accounts active with known passwords and no 2FA (admin@, dispatch@, master@, vozac@): change or deactivate (developer decides; repeats the item in section 13).
- [ ] Schema outside migrations: `DatabaseInitializer` runs `ALTER TABLE ... profile_image_url` and Sql/07-11 on every start. Fold into EF migrations.
- [ ] CSP `script-src 'unsafe-inline'`: move inline handlers to files, then nonce/strict CSP.
- [ ] nginx HTTP/2 for promapcargo (shared nginx: only our server block).
- [ ] Off-site backup (today only on the same VPS): e.g. rclone to another storage, encrypted.
- [x] Async re-check: no change needed (handlers without a token are Identity sign-in/password calls; the blocking calls on the phone are where Android needs a synchronous answer).
- [ ] Large files: promap.css 21.5k lines, navigation.js 5.3k, AccountAdminService 1.3k, MessagesViewModel 1.3k, DashboardViewModel 1.1k (split, see E5).
- [ ] App `usesCleartextTraffic=true` for all hosts: limit to the LAN address with a network security config.
- [ ] Merge `zavrsna-faza` into `main` (Dependabot shows 2 moderate alerts on the old `main`).
- [ ] Roadmap proposals (developer decides): push notifications (FCM) instead of polling, ePOD (signature + photo on delivery, PDF), customer tracking portal with ETA, e-faktura (SEF) from orders, tachograph/ELD data import, cost and profit per tour reports, OpenTelemetry + health dashboard.

## Archive (history before 2026-12-06)

## Done 2026-12-05 evening (go-ahead "uradi sve što si pronašao"; not committed, API 0/0, 87 tests)

Seen running: working tree on localhost:8090 (run from a separate folder, not bin/Debug), admin, 29 pages at 1500 and 390 px: all 200, no page script error, no sideways overflow. Docker `promap-api` not rebuilt.

- [x] Server graph: graph 1796065918 (imported 2026-11-30, rejected by a cold 5,7 s test) activated by hand: Beograd-Niš 237,5 km, Beograd-Zagreb 395,5 km (0,3 s warm), Beograd-Novi Sad 89,8, Beograd-Skoplje 431,8, Sarajevo-Podgorica 253,9, all PostGIS-AStar. `scripts/update-all.ps1` warms up every tested corridor first.
- [x] (2026-12-06, go-ahead "uradi sve kompletno") Old graph 1791838494 deleted (2,9 M edges, 27 M nodes, 26 M way nodes) after Beograd-Zagreb and Sarajevo-Podgorica were checked on the Docker API with the new graph; VACUUM ANALYZE per table. It can be rebuilt from the 11.10. PBFs still in `osm/`. Disk space stays with PostgreSQL until a `VACUUM FULL` (locks the tables).
- [x] One page heading everywhere: `Pages/Shared/_PageHeading.cshtml` (menu group + title), `ViewData["Title"]` = the page ("PŽ 047-BV · Detalji vozila"), `ViewData["Section"]` = the group ("Fleet · Vozila"); `Infrastructure/Web/PageTitles.cs` adds "· ProMap Cargo" to the browser tab and removes it from old titles. Dispečing/Navigacija stay map-first (title only in the tab and breadcrumb).
- [x] Fonts: Inter shipped (`wwwroot/css/fonts`, @fontsource-variable/inter 5.3.0, OFL); weights 400/500/600/700 only (900/850/800 -> 700, 750/650 -> 600); fixed px sizes in `promap-v2.css` -> the type scale; page title 28 px/700 (24 px on phones); card and section titles 15 px/600; `strong` never 900. Typography block at the end of `promap-v2.css`.
- [x] Serbian everywhere: `Services/Fleet/VehicleLabels.cs` (type, status, Euro, document, log kind; Vozila uses it too), `Services/Administration/AuditLabels.cs` (actions, entities, fields; ids, nulls and stack traces left out; vehicle/driver enum numbers as words) for /audit, its CSV and the account admin history; Izveštaji (statuses, Belgrade dates, costs per currency instead of EUR sums, "Izuzeci na ruti"); Korisnici i pristup (Aktivan/Neaktivan, KPI texts); početna strana translated; "Pregled", "Nacrt".
- [x] Vozilo · detalji: active trip from open trips (not `current_trip_id`), document state chips (važi / ističe / isteklo / zamenjen novijim), sub-headings, truck/trailer icon, description without the repeated registration.
- [x] Database: migration `ForeignKeysAndIndexes` (applied): 69 foreign keys (9 -> 78) with their indexes, audit index (company, newest first). Restrict for history, SetNull for "current" pointers, Cascade for child rows. Left out on purpose: `vehicle_position_events`, `audit_logs`, `*_by_user_id`, stop_id of confirmations/waiting events (see `Data/ProMapCargoRelationships.cs`). 0 broken links before. Docker API checked after: healthy, no FK errors.
- [x] Address/city search: not in the database (offline place index in memory, already a prefix index; 0,01-0,6 s per query after the first load), so no DB index was needed there.
- [x] Revizija: sign-in/sign-out events (5.000+) hidden unless the action filter asks for them ("prijav"); filters match the Serbian labels.
- [x] Counters "Blokirano"/"Ističe" (Usklađenost) and "Dokumenta" (Vozila) count trailers too; document states and the compliance API use the Belgrade date.
- [x] (2026-12-06) Novi nalog: `Pages/Orders/New.cshtml.cs` renders the drivers (with the vehicle each one drives) and the edit title "Izmena naloga N" from the database; `orders-new.js` no longer calls api/business/drivers|vehicles and no longer rewrites titles. Stops, place search and saving stay in JS on the JSON API (shared with the phone). The other script pages are server-rendered with JS only for maps, SignalR, modals and filters (R3 rule).
- [x] (2026-12-06) Docker `api` rebuilt and restarted: 29 pages checked on :8080 (production assets, Inter loaded, no errors, no failed requests), routes and place search OK.
- [x] (2026-12-06 morning) Containers were found removed (not by Claude); recreated with `docker compose up -d`, volumes and data intact. `api` rebuilt again from the committed tree (94d4352) + the font fixes below; 29 pages on :8080 with weights 400/500/600/700 only. Fixed: `<strong>` on the public start page (Tailwind preflight loaded after tokens.css won), three new 650 weights on Finansije.
- Visual Studio and a command-line build must not run at the same time on ProMapCargo.Mobile (shared obj: "file in use", missing assets); Claude builds with `-nodeReuse:false` and only when VS is idle.
- [x] (2026-12-06) "Odloži 1 h / 4 h / 24 h": column `operational_alerts.snoozed_until` (migration `AlertSnoozedUntil`, applied), the alert opens again by itself when its time is up (checked whenever alerts are read or counted), the list says "Odloženo do 21:30"; API `POST api/alerts/{id}/status` takes an optional `hours` (new field only). Upozorenja shows every unresolved alert plus the newest 500, so it matches the bell. 88 tests.

## Navigacija i pretraga: done 2026-11-29 (go-ahead "uradi sve po svim preporukama"; not committed, not yet tried on a phone)

Built: API 0/0, app (net10.0-android) 0/0, 73 tests (25 new: `ManeuverPlannerTests`, `PlaceSearchTests`, `LaneGuidanceTests`).
Checked with the probe on real packages: Beograd -> Inđija 45 -> 28 maneuvers, A1 exit announced at the ramp start ("Izađite desno ka 126"); Beograd -> Novi Sad exit at km 78.9. Test package Crna Gora built from PBF into %TEMP% only (wwwroot untouched): 2,019 lane tags, 9 exit numbers, 187 destinations, 13,318 speed limits, 725 roundabout pieces; Podgorica -> Danilovgrad roundabouts "izađite na 2. izlazu na M-3".

- [x] N1 `OfflineRouting/ManeuverPlanner.cs` shared by phone and server (`Routing/ManeuverBuilder.cs`). API maneuver `type` values are now lower case and more detailed (slight-/sharp-, uturn, roundabout): the app and the web already lower-case them; announced as a contract change in values.
- [x] N2 arrival (`HasArrived`, card "Stigli ste" + "Završi", no reroute). N3 speed 0. N4 fixes > 40 m not used for decisions. N5 off route against the next 2 km. N6 camera `routeBearingAlong`, maneuver marker computed once per maneuver. N7 heading from the receiver's course. N9 invented lanes removed (real lanes below). N10 GPS kept on another tab while guiding. N11 trip leg decided on the first fix. N12 Serbian texts. N13 Auto = phone first, server when no region covers the route.
- [x] Search P-S1..P-S5, P-S7, P-S8 (see the `promap-search` skill); API adds `countryCode`, `contextIgnored` (new fields only).
- [x] Phase 2: route overview card (+ map overview), arrival card, maneuver progress bar, exit number chip, destination in the banner, restriction warning ahead, road speed limit on the sign.
- [x] Phase 3 code: package format extension "PMX1" (older apps still read new packages, new apps read old ones), builder writes lanes/exits/destinations/speed limits/roundabouts and every named street.
- Phase 3 data: the real packages in `wwwroot/offline-bundles` are NOT rebuilt (hours per region, road data): start with `pwsh Tools/OfflineBundleBuilder/build-region.ps1 -Region <name>` when the developer says so, then `scripts/write-checksums.ps1`. Until then lanes, exit numbers, destinations, speed limits and roundabout exits stay empty on the phones.
- Not seen on a device: everything above is compiled and unit/probe tested only. Drive test needed (exit announcements, arrival, overview, lanes after a rebuild).
- Day map style (Phase 2) not done.
- Voice (N8) postponed by the developer.
- `npm run assets:min` not run: outside Development the original navigation.js is served (the old .min.js is older and ignored by `MinifiedAssetsMiddleware`).
- The router can U-turn at a junction right after the start (seen in central Belgrade and Podgorica): a truck penalty for U-turns in `OfflineRouter` (and the server router) is road-routing behaviour: decide.

- [x] (2026-11-30, app build 23 on the SM-S928B over Wi-Fi adb) Beograd -> Budimpešta showed "Nema veze sa serverom (HTTP 422 OutOfCoverage)": the server's coverage answer was treated as no connection. Now: the phone tries an installed region, else says which region to download (only Koridor 10 routes it: 371.8 km). The phone had no region covering both ends.

- [x] (2026-11-30, app build 24) Map black beyond a region / "only squares": the phone served one map file, the one covering the truck (Srbija for a Beograd - Budimpešta route). `OfflineWebCache.SelectMapForRoute`: with a route, the smallest installed map covering truck AND destination; checked again when the page has loaded. Seen on the SM-S928B: map drawn around the truck.
- [x] (2026-11-30) Street names drawn twice from zoom 13 (`road-name-label` and `road-name-label-detail` both labelled every road): first layer ends at z13, spacing 300-500, padding 4; style cache key `v20` (`promap-dark3.json?v=20261130-promap-dark-v20`).
- [x] (2026-11-30, server) PostGIS maneuvers get roundabouts, turn lanes and destinations from `osm_ways.tags` (read only, no schema change; `PostGisRoutingRepository.GetWayGuidanceAsync`); route answer adds `speedLimits` (maxspeed:hgv / maxspeed) and maneuver `lanes`, `destination` (new fields only). Exit numbers need node tags, which the server graph does not store. Server roundabout exit counts every junction of the ring (no node adjacency there).
- (2026-11-30) Docker build of `promap-api` cannot reach archive.ubuntu.com from this network (other mirrors work): built from a temporary Dockerfile copy using de.archive.ubuntu.com (repo Dockerfile unchanged). If it keeps happening, decide: mirror in the Dockerfile, or drop the apt step (curl only for the healthcheck).
- (2026-11-30) Full update started on the developer's go-ahead ("uradi sve i pokreni kompletan update"): `scripts/update-all.ps1` (fresh Geofabrik extracts, every package with guidance data, every map from Protomaps, server graph + OSRM, checks, publish). Log `logs/update-all-20261130-1416.log`.
- A second app id `rs.promapcargo.mobile.debug` is installed on the SM-S928B and holds the GPS in the background (seen in the location log): uninstall it if not needed.

### 16. Improvements (developer go-ahead 2026-12-14: all, languages Serbian + English only)
Order: quick wins first, then the larger ones. Each item: commit, then a release (goes to the VPS).
- [x] Live iTrack positions on Dispečing: already there (every stored tracking fix goes out as `vehiclePositionUpdated` from `GpsTelemetryService.StoreAsync`; the page glides to it since 1.2/43).
- [x] Trip replay on Dispečing: the shown 12-h path with a time slider, speed and stops longer than 5 min (5c66b5f).
- [x] CO2e per trip as a report type (ISO 14083 method, EN 16258 factors; measured fuel, else vehicle average, else default; cfc2794).
- [x] EU 561/2006 driving and rest time of the chosen vehicle on Dispečing, from position fixes with the shared `DrivingRules` (0bcee0b).
- [x] Polish SENT automation (see below): `/sent` (dispatch.manage, link under OPERACIJE), `SentAutomationService` every minute, SENT_202/102 built from the trip, resent on a truck/trailer/locator/date change, SENT_211/111 confirm, SENT_500 -> `SentRejected` alert on the alert board. 21 tests (`SentTests`), the XML validated against the official XSDs. Not yet tried against PUESC: needs the company's PUESC test account (te-ws). SENT_300 (transit through Poland) not built: the carrier files it alone, without a SENT number from a Polish party; add when a transit order comes up.
- [x] Multi-stop order optimisation: "Optimizuj redosled" on the order form (step Ruta) rearranges the stops by road time from our OSRM table, loading before waypoints before unloading, any loading may start; exact Held-Karp up to 15 stops (`StopOrderOptimizer`, 7 tests). A stop OSRM snaps more than 2 km (outside the server graph) gets straight-line x 1.3 at 65 km/h, and the message says so. Saves nothing: the dispatcher checks and saves. New endpoint (announced): `POST api/business/orders/stop-order` (orders.manage / dispatch.manage, rate limit `routing`); `IRoutingService.TableAsync`.
- [x] Company toll rates: `/settings/tolls` (orders/dispatch/finance; tile in Podešavanja), EUR/km per country, optionally per axles (2/3/4/5+) and emission class; "Kalkulacija ture" picks the most specific rate for the chosen vehicle (`TollRates.ForVehicle`, 12 tests), countries without one keep the server estimate. New table `toll_rates` (migration `CompanyTollRates`, announced). The rate is typed as text and read with a dot or a comma (the Windows sr culture would read 0.15 as 15).
- [ ] Driving style score (harsh braking/acceleration, speeding, idling) from iTrack and the phone. Measured 2026-12-14 (local DB, last 2 days): iTrack positions come every 20 s (median, 90 % within 29 s); a hard braking lasts 2-5 s, so the server cannot see it from these positions. Speeding is already in the report `Ponašanje u vožnji`; idling needs the RPM sensor. Proposal: the phone detects hard braking/acceleration from its 1-s GPS (and accelerometer) during a trip and sends events; the score = speeding + those events per 100 km. Needs the developer's go-ahead (app + new endpoint).
- [x] Public API + webhooks for customers' TMS/ERP: `/settings/integrations` (Administrator / users.manage) makes API keys (shown once, SHA-256 stored, optionally one customer's orders only) and webhook addresses (https, public addresses only, checked on the resolved IP at connect time, no redirects; HMAC-SHA256 signature). `GET api/public/v1/orders[?updatedSince]`, `/orders/{number}`, `/orders/{number}/proofs/{fileId}` (X-Api-Key, 120/min per key) return the customer tracking view (`OrderTrackingService.BuildViewAsync`, shared with /t/{token}). `WebhookService` (30 s) sends `order.updated` when status, stops or proofs change, retries ~1 day. 4 new tables (migration `PublicApiAndWebhooks`, announced), 27 tests. Verified locally 2026-12-15 with a key made in the DB the way the page makes it (2 orders listed, order 3 with stops, wrong key 401); the key was revoked afterwards. A real webhook call to an outside receiver not tried (would send order data out).
- [ ] App in English as well as Serbian (`loc:T`); no other languages. 2026-12-15: the mechanism (`Localization/Loc.cs`, `Resources/Raw/i18n/en.json`, Podešavanja · Jezik) was there; now every XAML text goes through `loc:T` (Mail pages and the start screen were not) and en.json has every wrapped text (282). Still open: ~730 Serbian strings in C# (view models: status lines, toasts, dialogs, many with values put in), which stay Serbian in English mode; and the voice/maneuver texts from `OfflineRouting` (shared with the server). Needs a careful pass per file: interpolated texts become `string.Format(Loc.T("… {0} …"), value)`.
- [ ] Needs the developer: FCM push (a Firebase project + google-services.json), receipt OCR on the phone (Google ML Kit, on device), Android Auto, e-CMR/eFTI (legal format and a platform), truck parking/fuel POIs (rebuild of the offline packages = road data, explicit go-ahead).
- [ ] Reliability: off-site backup, strict CSP, CI when GitHub billing is fixed, OpenTelemetry.

- (2026-12-15) `/sent` had no styles (the session ran out before its CSS): fields now use the `vehicle-field` look, plus a small `.pm-page--sent` block in promap.css. Identity type hint was "VAT", which the PUESC glossary does not have: now "INNY" (non-EU carrier), with the list.

SENT (Poland), from the official PUESC specs (messages v. 20210118, DIRECT channel spec 2021):
- Import into PL: the Polish recipient files SENT_200 and gets SENT number + carrier key (SENT_210); the carrier completes it with **SENT_202** (answer SENT_211 / SENT_500). Export from PL: sender SENT_100, carrier **SENT_102**. Transit (EU -> EU/third country through PL): the carrier files **SENT_300** itself (answer SENT_310 with the reference number, update SENT_301, cancel SENT_304).
- Carrier data (`MeansOfTransport`): TruckOrTrainNumber, TrailerOrWagonNumber, PermitRoad, GeoLocatorNumber (registered locator: e-TOLL OBU / ZSL / SENT GEO app), FailoverGeoLocatorNumber (mobile), FailoverCarrierEmail, NotificationSMSPhone, DriverKey; `Transport`: StartTransportDate, EndTransportDate, EntranceToPoland (border crossing); `Carrier`: company data.
- Channel: SOAP 1.1 + WS-Addressing, WS-Security UsernameToken (PasswordDigest) of the company's PUESC account; `AcceptDocument` on https://ws.puesc.gov.pl/seap_wsChannel_direct/DocumentHandlingPort (test: te-ws.puesc.gov.pl); answers via `GetDocuments` (https://ws.puesc.gov.pl/seap_wsChannel/DocumentHandlingPort).
- Plan: SENT fields on the order (number, carrier key, goods monitored yes/no), GPS locator numbers on the vehicle, PUESC login per company (encrypted), automatic SENT_202/102 when a trip with SENT goods gets its vehicle/driver (update on change), SENT_300 for transit; status and errors on Dispečing and the trip, alert on SENT_500. Test against te-ws first (needs a PUESC test account). To confirm with PUESC: whether newer message versions replaced 20210118 (2026 clothing/footwear extension).

### The audit (before the fixes)

Server: API build 0 errors / 0 warnings, 48/48 tests. Probe = throwaway console in `%TEMP%\promap-probe` over `wwwroot/offline-bundles` (read only).

Guidance (phone)
- N1 Motorway exits are not announced. `OfflineRouter.BuildManeuvers`/`Collapse`: an unnamed `Continue` leg (motorway_link) is merged into the previous step (`SameRoad` treats an empty name as the same road). Probe Beograd -> Inđija (serbia): nothing at the A1 exit, then "Skrenite levo na 126" at the end of the ramp (exit is on the right). Fix in code only: angle over ~25 m instead of the first/last two points, slight/sharp/U-turn types, `RoadClass` 2/4 = exit/entry ("Izađite desno ka ...", "Uključite se na A1"), never merge a change of road class. Server `Routing/ManeuverBuilder.cs` to be checked the same way.
- N2 No arrival: after the destination guidance goes on and the off-route check reroutes back to it every 10 s. Fix: within ~30 m of the end (or the last maneuver passed) -> "Stigli ste", stop reroute/voice, keep the route until the driver closes it.
- N3 Speed while standing: `ResolveSpeedKph` treats a GPS speed of 0 as missing and derives one from position jitter (bubble shows a few km/h at a red light). Fix: `speedMps is >= 0`.
- N4 GPS accuracy is ignored: fixes of 50-200 m (city canyons, tunnels) count towards "van rute" and trigger reroutes. Fix: pass `Location.Accuracy`, skip fixes worse than ~40 m for off-route and progress.
- N5 Off-route distance is to the whole route line, not the part ahead: on a route that comes back near itself (out and back, opposite carriageway) a wrong turn is not seen. Fix: measure from the matched segment onward.
- N6 Map camera: `routeBearingAt` (navigation.js) loops over every route point with haversine on every animation frame (60/s; 20-30k points on a long route: stutter, battery, heat) and picks the nearest vertex of the whole route (can turn the camera to a parallel/opposite pass). Fix: bearing from `mobileRoutePointAt(s)` -> `(s + 25 m)` (binary search, right pass).
- N7 Heading sent to the map comes from consecutive pushes (`NavigationMapState`), jittery when slow; `Location.Course` is ignored. Fix: send the receiver's course when moving > ~5 km/h, keep the last heading when standing.
- N8 (postponed 2026-11-29: developer does not need voice for now) Voice says the threshold, not the distance: a new maneuver 700 m ahead is announced "Za 1 kilometar". Fix: first prompt of a maneuver with the rounded real distance.
- N9 Lane ribbon (`UpdateLaneRibbon`) shows three invented lanes: there is no lane data. Hide it until turn:lanes exist.
- N10 Leaving the navigation tab (`OnDisappearing` -> `StopGpsTracking`) stops guidance, voice and reroute while e.g. Poruke is open. Keep the navigation GPS holder while a route is active.
- N11 Trip opened before the first GPS fix: `ApplyRequestAsync` skips the approach leg (truck -> loading) and routes from the loading place; no reroute until the truck touches that line. Fix: wait for a fix (a few s) before deciding, or decide again on the first fix.
- N12 English leftovers on the navigation screen: "Step x/y", "GPS: waiting for fix", diagnostics "states/traversals/graph/fallback active".
- N13 To decide: mode "Auto" asks the server first whenever it answers in 4 s, while the rule is "routing on the phone stays on the phone". Offline first (server only when no package covers the route)?

Search (phone and server share `PlaceIndex`)
- P-S1 No countries: "Nemačka", "Srbija", "Hrvatska" find no country (companies/streets instead); results do not show the country ("Zagreb, grad" / "Zagreb, mesto"). Code fix: static country table (Serbian/English/local names) as a filter word + country shown per result (from the coordinates; borders file exists in `wwwroot/data`). Country per entry in the index needs a places rebuild.
- P-S2 A house number or "ulica" kills the search: "Knez Mihailova 5" 0, "Nemanjina 4, Beograd" 0, "ulica Nemanjina" 0. Fix: drop number and filler tokens ("ulica", "ul", "br", "bb") when the full query finds nothing; result = the street.
- P-S3 Country/town without a comma: "Novi Sad Srbija" 0, "Sarajevo Bosna" 0. Fix: retry with the last word(s) as context / country.
- P-S4 A context that matches nothing is dropped silently: "Knez Mihailova, Beograd" lists the street in other towns. Fix: say "nije pronađeno u Beogradu" and show the others below it.
- P-S5 Same-named places merged: de-duplication by (name, context) keeps one village of each name ("selo"): 2,448 name groups in zapadni-balkan. Fix: de-duplicate by name + rounded position.
- P-S6 Streets only from roads the default truck may use: pedestrian streets and truck-restricted centres are missing (Knez Mihailova and Kralja Petra in Belgrade not found). Fix in the builder (all named streets, route to the nearest truck road): places rebuild = package data, go-ahead first.
- P-S7 `OfflinePlaceGeocodingService.ReverseAsync` scans every entry (hundreds of thousands) per call; iTrack calls it per vehicle every 15 s. Fix: grid index.
- P-S8 "Bez veze sa serverom" is shown when the server answered but found nothing.

Packages
- `rusija-zapad` and `skandinavija` have no `.sha256`: the phone downloads them without a checksum check. Run `scripts/write-checksums.ps1` (sidecar files only).

Skills (done)
- [x] `.claude/skills/promap-project`, `promap-dotnet`, `promap-maui`, `promap-navigation`, `promap-search`, `promap-routing`, `promap-web-maps`, `promap-review`, written from the current code.
- To decide: the 91 `syncfusion-*` skills and the `syncfusion-maui-ui-builder` agent in `.claude/` (Syncfusion is used nowhere in the solution) and `implementing-interactive-viewer`; the `.github/*/SKILL.md` Copilot skills are stale (Blazor, Web/Core/Contracts projects, "never Leaflet"). Remove or keep?

## MAUI review 2026-11-13 (not committed; built 0 errors / 0 warnings, not yet tried on a phone)

Fixed on request ("proveri i unapredi Maui"):
- [x] C5 NU1608: Lifecycle, ViewModel, SavedState and Collection packages lifted to the versions WorkManager brings (csproj).
- [x] Expenses queued offline were deleted on 401/403/429/5xx; now only a refusal (400/404/409/422) drops one. Receipt upload limit 12 s -> 3 min.
- [x] Token refresh used the caller's token: a cancelled refresh lost the rotated refresh token and signed the driver out mid-trip.
- [x] Sign-out or a session ended by the server left GPS, the location service, arrival watching and chat retries running; unread badge carried over.
- [x] Atomic writes (`AtomicFile`) for map/routing manifests (also serialized, a broken manifest no longer breaks every screen), expense, GPS and error queues, trip cache, truck bans, web cache.
- [x] Location service stopped before it reached the foreground crashed the app (Android "did not call startForeground"): stop goes through the service.
- [x] GPS listener ended by the system (location off/on) left the app "running" with no fixes: falls back to polling.
- [x] Two quick taps started two map downloads sharing one CancellationTokenSource.
- [x] Chat reconnect: every failure started its own endless 30-s retry chain; one pending retry now.
- [x] Expenses page leaked (subscribed to the queue forever); tab badge counts changed off the UI thread.
- [x] Navigation: an older route (e.g. slow offline reroute) could replace a newer trip's route; unexpected exceptions in route commands ended the app; a new trip got the previous trip's saved route; GPS taken after leaving the page; offline router could route on another region's graph (load and route now under one lock); last-known fix older than 2 min ignored; remaining distance/ETA on one measure; voice could read out double.MaxValue.
- [x] Auto-arrival at a stop needs < 25 km/h (passing a stop on the motorway counted as arrival); GPS no longer released after an auto-completion (restart from the background is refused on Android 12+).
- [x] App update: a download cut short is no longer installed as a broken APK.

## Restructuring 2026-11-14 evening (committed step by step: f4588fd .. 5db529f)

- [x] R2 Services by area (folder = namespace), one class per file; BusinessService split into Vehicle/Driver/Order/Trip/FleetDashboard services on `CompanyScopedService`; BusinessController split into five controllers (21 routes unchanged); `Models/BusinessModels.cs` split into six files; hub in `Hubs/`, filters in `Infrastructure/Web`.
- [x] One page Dispečing instead of Dispatch + Praćenje + web navigation (`/monitoring` and `/navigation` without the app's parameters redirect; the phone keeps `/navigation?embedded=1&mobile=1`). Shows every iTrack value and all sensors, driver, running trip, actions. Position: the truck's tracking while it reports, the phone only when it is silent for 30 min.
- [x] R3 so far: Dispečing, Vozači, Ture and trip details are rendered by .NET (typed board models, Razor partials, `DisplayFormat`, `TripLabels`, `CostLabels`); their scripts only filter, open panels and draw the map.
- [x] iTrack no longer creates a second profile for a driver it names differently; duplicates merged into "RALE" (backup `%USERPROFILE%\promap-backups\drivers-vehicles-2026-11-14.sql`).
- [x] Region `rusija-zapad` built (143 MB routing, 15 MB places, 3.0 GB map). `skandinavija` rebuilding after a builder fix (grid index past the outermost node).
- [x] EES: the 13 stays from the paper list (109 days) are in `ees_manual_stays` for RALE; one was entered as 27.04 instead of 23.04, corrected. Today: 65 used, 25 left.
- [x] (2026-11-14 night) Driver details (/drivers/details/{id}) rendered by .NET and compact: header with status, phone and actions; three columns (Sada + Kontakt, Dozvole, EES) as label/value rows; one list of Schengen stays (manual with delete, GPS-only without); trips one row each, costs on opening. One screen at 1500 px (was about four). Script only adds/deletes stays.
- [x] (2026-11-14 night) R3 Vozila rendered by .NET (`VehicleService.VehicleBoardAsync`, `Pages/Vehicles/_VehiclePanel.cshtml`): counters, table, panel with document states and the assignment form; script 980 -> 110 lines (filter, panel, save assignment). Fixed on the way: GPS was always "Offline" (the script read a `lastGpsAt` the vehicle list never had; now the newest position of the vehicle) and the trip came from the stale `current_trip_id` (now the open trip). Table fits beside the panel (was 980 px wide, GPS column hidden).
- Vozila counter "Dokumenta" leaves trailers out (as before); a trailer with an expired registration shows only in its row. Decide whether to count trailers.
- Vozači table still has `min-width: 940px` (same sideways scroll beside the panel as Vozila had).
- [x] (2026-11-14 night) Dispečing map-first: the map fills the page under the top bar (no page margins), one panel on the right (search, state chips with counts, vehicle list, running trips, alerts). A chosen vehicle opens downwards in the list; sensors/trips/alerts are sections that keep their open state across the 15-s refresh; the panel can be hidden (remembered), a marker click brings it back. Map share at 1500 px: 17 % -> 51 % (74 % with the panel hidden). The six KPI cards became the filter chips; dispatchers/border counts moved to the panel foot.
- [x] (2026-11-14 21:30) App 1.1 build 9 signed and published (`app-releases/`), installed on the SM-S928B (over build 8, data kept) and the SM-T290 tablet (clean install after the Debug build was removed). Updates did not arrive because builds 3-8 were installed over adb and never published: the server still offered build 2. Publish every release (`-Publish`).
- A Debug build from Visual Studio (1.0 build 1, debug key) cannot be updated from the server (other signing key) and blocks the release install: uninstall it first. Consider a separate application id for Debug so both can live on one device.
- NullReferenceException in Visual Studio on tapping the Profil tab on the tablet (Debug, administrator): not reproduced outside the debugger (server up or down), nothing reported to the server. Needs the Call Stack; suspect `Platforms/Android/BadgeShellRenderer.cs` (runs on every tab change, catches its own exceptions).
- Phone: "Flota uživo" with the vehicle list under the map and details that open in place, like the web Dispečing (Finansije on the web postponed by the developer).
- [x] (2026-11-14 21:50) App 1.1 build 10 published and installed on both devices: screen stays on in the whole app (tablet: system timeout 1 min, phone 10 min), full AOT (APK 49 -> 71 MB; start on the tablet 4.0 s), one account on up to five devices (a sign-in revoked every other session of the account). Still to be judged by hand: button response on the tablet.
- [x] (2026-11-15) App 1.1 build 13 published (not installed over adb): "Nova tura" on the phone (`NewTripPage`, sends the web order request, nothing changed on the server) and "Flota uživo" with the vehicle list under the map (`FleetVehicleItem`). Compiled only: not tried on a device yet.
- [x] (2026-11-14/15) App builds 11-12: a toast no longer blanks the screen it is shown on (`MobileNotifier.EnsureToastHost` left the page content without a parent: blank bindings, "Prijavi se" for a signed-in user, dead buttons; the likely cause of the NullReferenceException on Profil too); an offline region too large for the device's memory is refused instead of crashing the app (Istočna Evropa 257 MB on the 2 GB tablet). Not confirmed on a device.
- [x] (2026-11-15) App 1.1 build 14: "Istorija" for the driver (home tile instead of the second "Zabrane"; the card "Zabrane vožnje" stays): list of trips, a tap opens country, loading - unloading place, earning and average earning; summary on top. New endpoint `GET api/driver/history` (`DriverTripHistoryBuilder`, 4 tests): finished trips plus the running one (marked, in no total), earnings and average per currency. Checked against the database for RALE (trip 2, Srbija -> Švedska, 1,056 EUR, in progress); the screen itself only compiled. The dispatcher's and signed-out home still have the tile "Zabrane".
- [x] (2026-11-15) Debug builds are `rs.promapcargo.mobile.debug` ("ProMap Cargo (debug)"): a Visual Studio run replaced the release on the phone and the server update could not be installed over it. The version lives in `ProMapCargo.Mobile.csproj` (ApplicationDisplayVersion / ApplicationVersion); raise ApplicationVersion and run `build-release.ps1 -Publish`.
- Offline graph is read whole into memory (`GraphBundle.Read`): memory-map it so large regions work on 2 GB devices.
- Phone: "Nova tura" needs a connection (not queued); all sensors and the 12-h track exist only on the web.
- Phone: "Ekran uvek uključen" was not seen as set on the SM-S928B right after the install of build 10 (screen may have been locked); check by hand.
- [x] (2026-11-15) R3 Finansije rendered by .NET (`FinanceQueries.BoardAsync`, `Services/Finance/FinanceBoard.cs`, 5 tests): totals per currency (were all added up as EUR), script 600 -> 163 lines, `/api/finance/overview` unchanged byte for byte. The database has 0 costs: rows and totals are covered by tests and injected rows only; a real save/approve was not run.
- Finansije, to decide: a dispatcher who has sent no dispatch yet sees every driver's costs (filter applies only when his driver list is non-empty; API too); only the newest 1000 costs are loaded; no driver picker for an administrator in "Moj pregled"; English kickers (LEDGER, FUEL CONTROL) and the label "Dispatch".
- [x] (2026-11-15) R3 Transportni nalozi (`/orders` list) rendered by .NET (`OrderService.OrderBoardAsync`, `Services/Transport/OrderBoard.cs`, `OrderLabels`, `_OrderPanel.cshtml`, 4 tests): money per currency, a Cena column, Serbian statuses and priorities, Belgrade times, script 400 -> 113 lines; the table no longer overflows its card at 1500 px (Status and Akcije were off-screen). `/api/business/orders*` unchanged byte for byte. One order in the database: several currencies, delayed, cancelled and delivered orders are covered by tests only. The order form (`New.cshtml`) stays on the JSON API.
- Transportni nalozi, to decide: English headings (Selected order, Transport route, Cargo, Order, Pickup / Delivery); `costsAmount` in `/api/business/orders/overview` still adds costs of different currencies (changing it changes the contract); the order of a running trip still reads "Planirano" (order status Assigned).
- Phone SM-S928B could not be reached on 2026-11-15 (USB enumeration error VID_0000, wireless debugging refused): still on build 13, build 14 waits on the server.
- [x] (2026-11-15) Identity (`e2d1f08`): an account without a role sees nothing (default + fallback policy ask for a role; pages go to `/Account/Pending`, APIs answer 403, phone sign-in 403 `PendingApproval`); administration lists such accounts with "Odobri kao ..." and the first role takes the account into the administrator's company. Role **Master** above Administrator (`Identity/AppRoles.cs`; a Master also carries the Administrator claim; only a Master gives or takes Master or changes a Master). Seeded in development: master@master.com, admin@admin.com, dispatch@dispatch.com, vozac@vozac.com. Checked in the browser end to end: register -> pending on 12 pages and 8 APIs -> approve as driver -> role removed -> shut out again -> Master rule -> deactivate.
- [x] (2026-11-15) Moj nalog: photo upload no longer crashes (the storage refused WEBP and the page did not catch it; WEBP accepted, refusals are messages), photo can be removed; cards by role (driver profile with documents and vehicle; company numbers and pending approvals for Administrator/Master); phones signed in + "Odjavi sve", sign-out of other web sessions.
- [x] (2026-11-15) Administration, two old bugs: every action ended on an error page after it was done (route value `Page` in the redirect; the page number is now `?p=`), and "Dodaj" for a role or permission never added anything (bool in `value="..."` rendered as `value="value"`).
- [x] (2026-11-15) Sign-in screens: the web one no longer names ASP.NET Identity; the app (build 15) has no "Nastavi bez prijave" and no server block, and without a session only sign-in opens (five taps on the logo open the server address).
- [x] (2026-11-15) Moj nalog photo, second fix (`1382bad`): PNG, JPG, WEBP and GIF are recognised by content, not by name; the browser shrinks the picture to 640 px before sending (a large photo was over the 5 MB limit).
- [x] (2026-11-15) Administration (`94fe962`): tab "Dozvole" picks one user and gives or takes each permission from the full list (`AspNetUserClaims`, type `permission`); tab "Audit" filters by user.
- [x] (2026-11-16) Notifications with the app closed (`151474f`, app build 16): `GET api/mobile/notifications?after=` (`Services/Communication/NotificationFeed.cs`) gives what is new by role (driver: trip, route, message from dispatch; dispatch: open alerts, drivers' messages, costs to approve; administrator: accounts waiting for a role); the app asks every 15 min from WorkManager (`NotificationSyncWorker`) and on resume, and shows pop-up notifications (new "-hi" channels). Update check every hour instead of three.
- Notifications, not seen: the feed answered 200 with an empty list for all four roles (nothing new in the database in the last 24 h), so no item was seen end to end and no notification was seen on a device. No push service (FCM): up to about 15 min late, more in battery saving; instant delivery needs FCM (external service: developer decides). Web users get nothing while the browser is closed.
- [x] (2026-11-16) Visual Studio Debug build: the whole solution builds with Visual Studio's MSBuild (0 errors). Causes were stale generated output, not code: the API's `obj/Debug` file list still named a removed `artifacts/...` folder (path too long, then the tests could not find the API), and the app's `obj/Debug` was half-cleaned. Two builds at once in the same `obj` (Visual Studio and the command line) give the same kind of error.
- [x] (2026-11-16) Security S1, S3, S4. S1: a chat message goes to the driver's group and to `company:{id}:chat`, which only dispatch joins (`ChatService.IsDispatchUser`: Administrator, Dispatcher, Moderator or `dispatch.manage`); other drivers' phones no longer receive it. S3: a user without dispatch/vehicles/trips rights posts GPS only for a vehicle he is on (or one of his trips used) and only for his own trip; refused as 404 so the phone's queue drops it (no app change). S4: `JoinTrip` only for dispatch or the trip's own driver (no client calls it today). Checked on the Docker API as vozac@vozac.com: foreign vehicle 404, own vehicle with a foreign trip 404, nothing written. Not seen: live chat on the web after the change (needs a real message).
- A driver signed in on the web no longer gets a live chat badge (he was in the company group); the badge still refreshes when a page loads. The phone is unaffected (driver group).
- [x] (2026-11-16) Private messages (app 1.1 build 18, published and installed on both devices): "Poruke" opens the list of everyone in the company with a role (search, role, last message, unread on top); a tap opens a private conversation. New table `user_messages` (migration `UserMessages`, nothing else changed), `api/messages` (contacts, conversation, send, read, unread), SignalR group `user:{id}` joined on connect ("userMessage", "userMessagesRead" for "pročitano"). The older driver-dispatch chat is read only on the phone under "Ranije poruke (dispečing)" (with the trip alerts); its data and the web Poruke page are unchanged. Notifications: private messages live and in the background feed; a driver now also gets alerts on his own trips. Checked on the devices: tablet (Rados) -> phone (Administrator) and back, notification shown, "pročitano" live, a message that arrives with the app in the background stays unread and is in the feed. 3 tests (contact order, role label).
- Web Poruke page still shows only the older driver-dispatch chat: a driver can no longer answer there from the phone (read only). Decide: web on private messages too.
- [x] (2026-11-16, build 19) Notifications did not show: Android froze the app ~10 s after it left the screen ("freezing ... rs.promapcargo.mobile"), the SignalR connection stopped and messages waited for the 15-min poll. Developer chose a foreground service over FCM: `LiveMessagesService` (type specialUse, silent minimal notification "Poruke i obaveštenja stižu odmah"), started while signed in and the app is in front, stopped on sign-out; the log now shows "stop trying to freeze". Alerting channels renamed `-v2` with vibration and pattern (old `promap-x`/`-hi` deleted, Android never changes an existing channel); the update notice uses the same helper. Not yet seen by me: a message arriving with the app in the background on build 19 (the phone was in use, conversation open).
- [x] (2026-11-16, build 20-21) Poruke conversation header: the app's usual back button (ic_back, as on the other pages) on the left, the person's name and profile photo on the right (instead of the page title "Poruke"); photos also in the list. `api/messages/contacts` gained `photoUrl` (added field only); the app downloads photos with the token (`ProfilePhotoCache`, kept on the phone, initials until then). Seen on the tablet.
- Tablet SM-T290 (LineageOS): pop-up notifications are off system-wide (`heads_up_notifications_enabled=0`) and the notification volume is 0 (silent): turn both on in the tablet's settings, the app cannot.
- `LiveMessagesService` has no `PROPERTY_SPECIAL_USE_FGS_SUBTYPE` in the manifest: needed only for a Play Store review (the app is distributed from the company server).
- With the app swiped away / after a reboot the service is not running until the app is opened; then only the 15-min poll delivers.
- Test account `proba.odobrenje@promapcargo.rs` (password Proba12345!) was registered to test the approval path; it is left deactivated and without a role. There is no delete in the UI: remove it or keep it for trying the approval.
- Identity, not done: two-factor sign-in (TOTP) for Administrator and Master (S13), real e-mail for password reset (S8), last sign-in time and a list of web sessions per device (only phones are listed; a phone signed out this way keeps working until its access token ends, up to 8 h), deleting an account, self-registration choosing a company (a registration now joins the company of the administrator who approves it).
- [x] (2026-11-15) R3 finished: Usklađenost (`ComplianceQueries.BoardAsync`, `Services/Fleet/ComplianceBoard.cs`, 5 tests; every modal sends the same request as before, checked by interception) and Upozorenja (`AlertQueries.BoardAsync`, `Services/Dispatch/AlertBoard.cs`, 5 tests; page 1188 -> 226 lines, no inline script). Dispečing, Nalozi, Ture, Vozila, Vozači, Usklađenost, Upozorenja and Finansije are all rendered by .NET. All 11 main pages load at 1500 and 390 px with no console error and no sideways overflow; 40 tests.
- [x] (2026-11-15) Nalozi and Finansije: English headings translated; an order whose trip is running shows "Utovar" / "U transportu" instead of "Planirano" (the order's own status stays Assigned).
- Not seen with real data (database has none; unit tests and injected rows only): cost rows on Finansije, alert rows and panel on Upozorenja, service/repair/fault/note rows on Usklađenost, several currencies on Nalozi. Check each page when the first real record appears. No real save was let through on any converted page.
- To decide: counters "Blokirano" (Usklađenost) and "Dokumenta" (Vozila) leave trailers out while the filters count them (AB-490-PŽ is blocked, the counter says 0); an older document of the same type stays listed with its own state (mark as "zamenjen"?); "Odloži" on an alert has no end (needs a column); Upozorenja and its feed read the newest 500 alerts while the bell counts all open ones; the compliance API computes "today" in UTC, the page in Belgrade time.
- Not converted (plain forms and admin): Vozila/Novo, Vozači/Novi, Nalozi/Novi (stay on the JSON API by decision), Poruke, Izveštaji, Moderacija, Revizija, iTrack linkovi.
- R1 projects into `src/` (Dockerfile, compose, scripts, CLAUDE.md paths) and root clean-up.
- R4 MAUI: files by feature, commands instead of code-behind clicks, measure start-up and the navigation screen. Which buttons do not react on the first tap: still to be named by the developer.
- `/driver` for a non-driver account still logs a 404 from `api/driver/portal`.
- [x] (2026-11-14 night) Compact EES lists on driver details committed. Fixed in them: the summary called a removed `dateOnly` (page showed "EES podaci trenutno nisu dostupni"); deleting a manual stay was gone (now "×" per stay, note as tooltip); both lists labelled. pmtiles excluded from static web assets: Docker serves `/maps` from the bind mount (checked 206 after rebuild).
## Done 2026-11-14 afternoon (not committed; API rebuilt in Docker, app 1.1 build 8 on the SM-S928B)

- [x] Vozači: GPS "Offline" and "Nema aktivne ture" for a driver on a trip sending GPS. `drivers.last_gps_at` / `current_trip_id` were never written. GPS intake now writes the driver's last fix; list and details take trip, vehicle and last fix from trips and positions (`ApplyLiveStateAsync`). Checked: RALE shows trip 2, PŽ 047-BV, GPS a minute old.
- [x] Trip money: one calculation (`Services/Business/TripFinance.cs`) for the web trip details and the phone (two copies before). Only costs in the order's currency are summed, other currencies listed apart (`otherCurrencies`, added to the API answer); "vozač platio" = his own expenses (allowances and payouts no longer counted), the same amount the advance is settled against. Trip 2: earning 1,056 EUR (16 % of 6,600), advance 250, balance 250.
- [x] Phone search: the phone's place index and the server start together, the phone's results show at once (was: up to 6 s waiting for the server on a weak signal); 200 ms pause after typing.
- Data (decide): three driver profiles for one person ("RALE" linked to the account, "Rados Rajcic" from iTrack holding PŽ 047-BV, "Rados Rale Rajcic"). Merge into the linked one.
- Map: no Scandinavia/Russia packages. `europe.pmtiles` covers up to 45°E/72°N, so the map part can be cut; routing needs Geofabrik norway, sweden, denmark, russia/northwestern + central (several GB, hours of build).

## Restructuring proposal 2026-11-14 (developer decides, nothing moved yet)

R1 Repo: API out of the repo root into `src/ProMapCargo.Api`; `src/ProMapCargo.Mobile`, `src/ProMapCargo.OfflineRouting`, `src/ProMapCargo.OsmImporter`, `tools/`, `tests/`. Root keeps sln, compose, Dockerfile, README, CLAUDE.md, `Directory.Build.props`. Tool clutter (`.agents`, `apm_modules`, `apm.yml`, `skills-lock.json`, `session-state`, `logs`) out of the root (ignored or deleted).
R2 Services by area (namespace = folder): Fleet (vehicles, drivers, compliance, iTrack), Orders (orders, trips, TripFinance), DriverApp (portal, app actions, stops), Finance, Dispatch (dispatch, operations, alerts), Communication (chat, hubs), Accounts (account admin, tokens, current user, presence), Geo (geocoding, OSRM, restrictions, IP location), TruckBans, Ees, Background (hosted services). Filters, attributes and exceptions to `Infrastructure/Web`; `NavigationHub` to `Hubs/`; `Models/BusinessModels.cs` split per area with `IEntityTypeConfiguration`.
R3 Pages: server-rendered by the .NET page models (lists, details, forms with OnPost + validation); JavaScript only for maps, live updates (SignalR) and small interactions. The JSON API stays for the phone. Page by page, Vozila/Vozači/Ture/Finansije first. No calculations in JavaScript.
R4 Mobile: Views/ViewModels/Services by feature (Navigation, Trip, Expenses, Maps, Account); commands instead of code-behind clicks, one busy guard per command so a tap is never lost; profile start-up and navigation page.
## Form audit 2026-11-14 (not committed; API rebuilt in Docker, app 1.1 build 7 on the SM-S928B)

Read from the code, no test records written to the database.
- [x] Vehicles and drivers could not be changed after saving (only the vehicle assignment): `PUT api/business/vehicles/{id}` and `PUT api/business/drivers/{id}` (company check, `vehicles.manage`/`drivers.manage`, audit `Vehicle.Update`/`Driver.Update`); the "Novo vozilo"/"Novi vozač" forms open filled at `?id=`; "Izmeni podatke" in the detail panel on /vehicles and /drivers. A linked driver keeps the account's name and e-mail. Deleting still not offered (trips keep the vehicle/driver: status Inactive/OutOfService instead).
- [x] Driver form: phone and e-mail format, hire date checked on the server (new and edit).
- [x] Finance web form had no currency (a cost in dinars was stored as EUR): currency picker (EUR, RSD, BAM, MKD, ALL, HUF, RON, BGN, CZK, PLN, CHF); list and pending show the stored currency.
- [x] S2 deactivating/locking a user now renews the security stamp, web sessions end within 1 min (`ValidationInterval`); refresh was already refused for inactive/locked users.
- [x] S7 phone sign-in uses the Identity lockout; the phone shows "Nalog je privremeno zaključan..." instead of "Pogrešna e-pošta ili lozinka".
- [x] S12 `RequireUniqueEmail = true` (checked: no duplicate e-mails among the 3 accounts).
- [x] P1-0 user admin was already scoped to the company (`CompanyUsers()`).
- Checked and fine: orders (required fields, lengths, negative amounts, percent, currency), compliance fields, CSRF on every POST/PUT (`csrf.js`).
- [x] Usklađenost: no modal saved (document, service, repair, fault, note). The global double-submit guard in `app.js` disabled the submit button in the capture phase, before the page's handler, which then saw a busy button and returned. The guard now runs after the page's handlers and only for forms the browser really posts. Verified in headless Chrome (requests intercepted, nothing written).
- KPI totals on Finance add amounts of every currency as EUR (server sums); needs conversion rates or totals per currency (decide).
- Not yet audited field by field: iTrack links, truck ban moderation, messages, the /driver page.
- Try on the web: change a vehicle and a driver, save a cost in RSD.
## Done 2026-11-14 (not committed; tested on the SM-S928B with release 1.1 build 5 unless noted)

- [x] Navigation search (phone and web): `/api/geocode` takes `lat`/`lon` (nearer place first); recent destinations on an empty field; coordinates "44.81, 20.46"; icon, kind and distance per result (pumpa, parking za kamione, granični prelaz...); "Tražim…" / "Nema rezultata"; no autocorrect; "Kreni" on the keyboard; web drops stale answers.
- [x] Map style v19: fuel, charging, police, car wash/repair POIs (icons already existed, no layer used them); wider calmer streets, street names upright and larger at the driving tilt, quieter 3D buildings.
- [x] "Duž rute" on the phone: fuel, truck stops/parking, border crossings ahead from the offline place index (up to 6/6/4), a pick drives there.
- [x] Truck bans on the route: country and local time when the ETA there falls inside a ban (web banner, phone warning). The red countries on the map were already there.
- [x] Dispatch: "Flota uživo" map on the phone; receipt viewable before approving a cost (approving already existed).
- [x] Driving time tile (today, since the last 15-min stop, standing now), no 561 rules by request.
- [x] Stop arrive/complete without signal: queued with the phone's time (`StopActionQueue`, server accepts `{ at }`); not yet tried on the phone (build 6).
- [x] Expense client id (`transport_costs.client_id`, migration `DriverExpenseClientId`): a resend finds the stored expense; not yet tried on the phone.
- [x] App update: server sends the APK SHA-256, the phone checks it; background check uses the default server and waits for notifications to be allowed; complete `.part` no longer downloaded again; map lookup once per km instead of every fix.
- [x] Server: `POST api/driver/stops/{id}/proof` (photos, signature, recipient) on the existing `delivery_confirmations` table.
- Proof of delivery screen on the phone (photos, signature pad, name) and showing the proof in the web trip details.
- Day map style; lane arrows (needs turn:lanes in the tiles); speed limits per road (importer and packages: road data, go-ahead given 2026-11-13, rebuild is long).
- Web security items S1-S14 above, tests for phone logic, CI.

Proposals 2026-11-13 (MAUI, nothing done; developer chooses):
- P1 Proof of delivery on "Završi stanicu": photo of CMR/delivery note + recipient signature (new upload on the stop: API + DB).
- P2 Driving and rest time (EU 561/2006) from GPS speed: 4.5 h / 45 min, daily 9/10 h, warning on screen and by voice (phone only; server copy later).
- P3 Dispatch on the phone: approve/reject expenses (`POST api/finance/costs/{id}/status` exists, the app never calls it); live fleet map from `api/dispatch/vehicles`.
- P4 Driver actions without signal (arrive/complete queued with their own time): needs a client timestamp on the API.
- P5 Messages with the app closed: today only while the process runs (SignalR). Push (FCM) is an external provider: decide first.
- P6 Pre-trip check (tyres, lights, damage photos) per vehicle: API + DB.
- P7 Tests for phone logic (ExpenseQueue, StopArrivalMonitor, route selection): move pure logic to a net10.0 library the test project can reference.

Open (need a decision):
- Duplicate expenses when the server saved one but the answer was lost: needs a client id on `POST /api/finance/costs` (API change).
- Background update notice: `UpdateCheckWorker` skips installs that never saved a server address and marks a version as announced even when notifications are off.
- `ResumableDownload`: a complete `.part` left after an interrupted SHA check is downloaded again (416).
- Navigation page looks up the map file on every GPS fix on the UI thread (`SelectMapFor`).
- [x] Release 1.1 (build 4, release key) installed on the SM-S928B 2026-11-13 23:04: starts without a crash, sign-in screen and location prompt shown. Not published to the server yet (`-Publish`); screens still to be tried by hand.

## Full review 2026-11-01 (web, API, MAUI, security, engineering): nothing fixed yet, go-ahead first

Security (high)
- [x] S1 (done 2026-11-16) Chat leak: `DriverChatService.cs:58` sends every driver's chat message to `company:{id}`, which every driver phone joins (`ChatClient` → JoinCompany). Send to `driver:{id}` + the fleet group only.
- [x] S2 (done 2026-11-14) Deactivating or locking a user ends nothing: `ToggleActiveAsync`/`ToggleLockAsync` do not call `UpdateSecurityStampAsync`; the 8 h sliding cookie keeps working, the phone's access token until it expires. Update the stamp, revoke refresh tokens, set `SecurityStampValidatorOptions.ValidationInterval` (e.g. 1 min) and check `IsActive` in cookie validation.
- [x] S3 (done 2026-11-16) GPS spoofing: `POST /api/navigation/gps` accepts any vehicle and trip of the company from any signed-in user (a driver can move another truck). Restrict drivers to their own vehicle/trip.
- [x] S4 (done 2026-11-16) `NavigationHub.JoinTrip`: any company user (a driver) can follow any trip's live GPS. Require dispatch permission or the trip's own driver.
- S5 Base `docker-compose.yml` on the LAN: Postgres 5432 published with the password in git, OSRM 5001 published, `ASPNETCORE_ENVIRONMENT=Development` (developer exception page), `Seed__Enabled` with admin@admin.com / Admin123! and vozac@vozac.com / Vozac123!, a fixed `MobileAuth__SigningKey` in git. Bind 5432/5001 to 127.0.0.1, run Production on the LAN, rotate the signing key and the seeded passwords.
- S6 Open self-registration (`/Account/Register`, anonymous): anyone gets an account (EmailConfirmed=true, no company). Fleet software: invitation by an administrator only, or off by default.
- [x] S7 (done 2026-11-14) Mobile sign-in has no lockout (`MobileAuthController`: `lockoutOnFailure: false`); only 20 attempts/min per IP. Use `lockoutOnFailure: true`.
- S8 Password reset does not work and leaks: `LoggingIdentityEmailSender` writes the reset link into the log. Real e-mail (SMTP/provider) or admin-only reset; never log the token.
- S9 Cleartext HTTP to the phones (`usesCleartextTraffic`, passwords, tokens and APK updates over the LAN). HTTPS (reverse proxy, local CA or public name), then a network security config; `Cookie.SecurePolicy = Always`.
Security (medium)
- S10 No security headers: CSP, X-Content-Type-Options, X-Frame-Options/frame-ancestors, Referrer-Policy, Permissions-Policy; no `UseHttpsRedirection`.
- S11 `promap-truck-bans.js:162` puts truckban.eu text (`p.name`, `p.summary`) into innerHTML unescaped (external data → XSS).
- [x] S12 (done 2026-11-14) `RequireUniqueEmail = false` while sign-in is by e-mail; set true (the forms already check).
- S13 No 2FA for administrators (`RequiresTwoFactor` only shows a message). Add TOTP (Identity supports it) at least for Administrator.
- S14 Anonymous `POST /api/mobile-errors` (512 KB) without a rate limit: database spam. Add a limiter and a daily cap per IP.
- S15 iTrack tokens stored in clear in `telematics_links`; protect with ASP.NET Data Protection (keys already persisted).
- S16 App update: the APK is installed without a hash check (Android's signature check is the only guard); compare SHA-256 from `api/mobile/app/latest`.
Correctness
- C1 `ITrackSyncService.sessions` is a plain Dictionary used by the 15-s loop and by `CheckAsync` from the page at the same time: ConcurrentDictionary.
- C2 `/Account/AccessDenied` answers 200 (should be 403), ignores `returnUrl`, "Prijavi se drugim nalogom" goes to the logout confirmation and then to `/` instead of `/login?returnUrl=`.
- C3 `/settings` is a static info page open to every signed-in user (drivers too); its "Administracija" link points to `/Admin/Index` (does not exist); permission `settings.manage` is used nowhere.
- C4 `vehicle_position_events` grows without limit (iTrack every 15 s + phones): retention or monthly partitions.
- [x] C5 (done 2026-11-13) MAUI: 7 × NU1608 AndroidX version conflicts (Lifecycle 2.9 vs 2.11, Collection 1.5 vs 1.6): runtime crash risk; align the packages.
Engineering
- E1 No CI (no `.github/workflows`): build, tests, `dotnet list package --vulnerable`, Android build on every push.
- E2 No `Directory.Build.props` / `Directory.Packages.props` / `global.json`: one SDK, central package versions, `TreatWarningsAsErrors`, `AnalysisLevel latest-recommended` for all 5 projects.
- E3 Tests: 16 (EES, bans). None for authorization (who may call what), services, the router, iTrack parsing, the mobile app. Start with integration tests (WebApplicationFactory + Testcontainers Postgres) for S1-S4.
- E4 Logging: plain console, no structured logs or tracing; OpenTelemetry (or Serilog) with request id, user, company.
- E5 Size: `promap.css` 20,009 lines, `navigation.js` 5,096, `monitoring-index.js` 2,088, `RoutingController.cs` 852 (logic in a controller), `DashboardViewModel.cs` 987.
- E6 Several pages are still demo mock-ups like the old profile (check each page against the database before using it).

## Mobile: done 2026-10-17 (not committed), tested on the emulator (Pixel 7, API 36)

- [x] One start-up screen: the system splash is only the background colour; `MainPage` shows the web truck-on-route animation, the truck follows the real 0-100 % start-up. Old `Views/StartupPage` removed.
- [x] No page keeps its own `Resources`: shared styles in `Resources/Styles/Styles.xaml`, converters in `App.xaml`.
- [x] Sign-in screen (show/hide password, "Nastavi bez prijave", server address); token refresh before expiry and after a 401 (`ApiAuthHandler`, `MobileSessionService`); logout in Podešavanja.
- [x] Home screen with the driver's trip from `/api/driver/portal`: next stop (navigate, arrived, complete), all stops, start trip, break, incident, route from dispatch (accept/reject), call dispatcher. Saved on the phone for no signal. The demo Belgrade-Novi Sad route request is gone.
- [x] GPS for dispatch: `GpsTracker` (one shared listener), `LocationTrackingService` (foreground service, works with the screen off), `GpsTelemetryUploader` (10 s driving / 60 s standing, queue on the phone without signal). Verified: positions arrive in `vehicle_position_events`, also with the screen off and after the server was down.
- [x] Offline maps: installed part shown without signal, delete, sizes, free space, cancel download; navigation page and map style stored at start-up for dead zones.
- [x] Settings that work (location for dispatch, voice, screen on), server connection test, cache clear, version.
- [x] Manifest: `allowBackup=false`, `POST_NOTIFICATIONS`, dialer query. App icon and web favicon: the truck tile from the web home page.
- [x] Server (needed by the phone): `CookieOrBearer` scheme in `Program.cs`, extra fields in `/api/driver/portal`.
- [x] Installed on the real phone (Galaxy SM-S928B, Debug build): sign-in, trip and tracking service work. Release build still to do (nothing to lose now: the app was not installed).
- `ViewModels/NavigationViewModel.cs` (about 2100 lines): split into route guidance, voice and offline routing (GPS already moved to `GpsTracker`).
- Driver actions (arrive, complete) need a connection; queueing them offline would need a server-side timestamp field (API change).

## Driver, vehicle, trip and order logic: done 2026-10-19 (not committed)

- [x] Driver and trailer are put on a vehicle in one place only: /vehicles, "Dodela vozača i prikolice" (`PUT /api/business/vehicles/{id}/assignment`). Removed from Novo vozilo, Novi vozač and the user admin. Open trips and orders of the driver follow him to the new vehicle.
- [x] A driver profile linked to an account takes name and e-mail from the account (Novi vozač: account picker, `?userId=`); admin edits keep the linked profile in sync.
- [x] Every order creates its trip (and an older order without one gets it on save); the trip follows the order's driver, vehicle and planned times.
- [x] Order: transport price, currency, driver's share (%), cash advance (`Sql/10-order-finance.sql`, adds columns only). Trip details show earning and advance settlement (advance minus the driver's own business expenses, cash or own card); the phone shows them too.
- [x] Click on a trip row opens the details again (`core/modal.js` never added `.open`). A driver sees only his own trips, without price, budget, driver notes or vehicle history.
- Data: account vozac@vozac.com was linked to the profile "Stefan Ilić" through the old admin form (audit 2026-10-18 23:36 UTC), Stefan's e-mail was overwritten with vozac@vozac.com. Fix only with the developer's go-ahead: unlink, restore stefan.ilic@promapcargo.rs, create the profile from the account on Novi vozač.
- [x] Driver view checked as vozac@vozac.com (seed password): only his trip, no price/percent/budget/vehicle history, assignment refused (409).
- "Dodaj trošak" from the trip details (Finance expense form preset to the trip) not done.

## Mobile and orders: done 2026-10-19 morning (not committed)

- [x] Trip route on the phone starts at the loading address of the order (`TripRoutePoints`); after loading it runs from the GPS position to the next open stop. Stops without coordinates are looked up by address.
- [x] "Novi nalog": route tabs Utovar | Dodaj tačku | Istovar, location search per stop (`api/geocode`) that fills the coordinates; 0/0 refused in the form and on the server.
- [x] Orders page: the `--orders-*` colour variables were missing (everything bright white); restored on the project tokens, type weights like the other lists.
- [x] Administrator / dispatcher on the phone: chat with every driver (Poruke), all company trips with details (Tura), account info (Profil), unread badge for drivers' messages.
- Order "4" (2026-10-19) was saved with 0/0 coordinates for both stops: open it, pick the locations from the search and save.
- Start-up exception on the phone not reproduced (logcat clean on the installed Debug build); waiting for the message or a screenshot.
- New mobile features not yet tried on the phone (needs a build and install from Visual Studio).

## Navigation fixes: 2026-10-19 afternoon, finished 2026-10-30 (not committed)

- [x] Driver role keeps only `navigation.live` (`finance.manage`, `vehicles.manage` removed in the DB and in `Data/DemoDataSeeder.cs`).
- [x] Reroute: a route that starts at the truck (or within 300 m of it) is watched for deviations right away; off route = 50 m for 3 fixes, 10 s cooldown (phone and web).
- [x] Trip not yet at loading: route truck → loading first, then loading → unloading on its own (within 150 m of loading).
- [x] Distance to the turn: maneuver positions measured along the drawn line (same measure as progress), not the server's edge lengths.
- [x] Speed: the GPS (Doppler) speed is shown unsmoothed. A truck speedometer reads a few km/h high by design, so a small difference remains.
- [x] Map style no longer caps tiles at zoom 12 (`promap-dark3.json`, style cache `v13`): each map uses its own max zoom.
- [x] River drawn too wide: the five `*-nav.pmtiles` were cut again at zoom 14 from Protomaps build 20261029 (2026-10-30, ~8 GB, checksums rewritten). Routing packages untouched. Phones must update their maps in "Offline mape".
- `Data/DemoDataSeeder.cs` is not in git: `.gitignore` `/data/` matches `Data/` on Windows. Ask before changing the ignore rule.
- [x] `nav-fixes.diff` and `web-nav-fix.diff` deleted (2026-10-30).
- Phone crash reported 2026-10-20 not reproduced (no crash in logcat); waiting for when it happens.

## Done 2026-10-30 (not committed)

- [x] Phone navigation camera: the map was created with `maxPitch: 0` (`promap-map-layers.js`), so the 60° tilt never applied. Navigation now passes `maxPitch: 72`, camera tilt 68°, zoom 17.6 / 17.1 / 16.5 by speed, 17.8 before a turn. Fleet maps stay flat (`touchPitch: false`).
- [x] Map style v21 (cache `v14`): roads wider from zoom 16 (stop added at 19) so they read at the navigation zoom; 3D buildings darker and 0.7 opacity; landcover 0.46.
- [x] Disk: deleted `osm/europe-latest.osm.pbf` (35 GB, only used by the old `build-europe-osrm-truck.sh`), the old `osm/serbia-latest.osrm*` (Docker serves `srbija-zapadni-balkan.osrm`), `rebuild.log`, the applied `.diff` files; untracked `dummy`, `claude`, `trip-network.txt`, `account-admin-users-form.png`, `.playwright-mcp/`. `osm/` 45 → 12 GB.
- [x] `Program.cs` 893 → 40 lines: `Infrastructure/` (`DotEnvFile`, `DatabaseServiceCollectionExtensions`, `DatabaseInitializer`, `ServiceCollectionExtensions`, `WebApplicationExtensions`) and `Identity/` (`ApplicationUser`/`ApplicationRole`/`RolePermission` out of `Models/BusinessModels.cs`, `IdentityClaimsFactory`, `IdentityEmailSender`, `IdentityServiceCollectionExtensions`, `IdentitySeeder`). Permission policies come from `AccountAdminService.PermissionCatalog` (was a second copy).
- [x] Bug: `SeedAdministratorUserAsync` had `previousEmail == email`, so every start **deleted admin@admin.com and created it again** with a new Id (lost roles links, audit/user references). Removed in `IdentitySeeder`.
- [x] EF Core logged every SQL command to the console in every environment; now only in Development.

## Done 2026-10-30 evening (not committed; developer accepted every proposal)

- [x] Security: global `FallbackPolicy` (sign-in required); `[AllowAnonymous]` only on login/register/reset, public home, the phone's navigation shell, map/package catalogs, truck bans, geocode, restrictions, routing, mobile-auth, `/health`. Rate limits (`Infrastructure/RateLimits.cs`): routing 30/min, search 120/min, sign-in 20/min per user or IP. CSRF for cookie API calls (`ApiAntiforgeryFilter` + `wwwroot/js/core/csrf.js`, verified: no token 400, token 200; bearer calls unaffected). Refresh tokens stored as SHA-256 (old plain tokens accepted once), refresh refused for inactive or locked users. Upload content checked by file signature. Forwarded headers only from private networks / `ForwardedHeaders:KnownProxies`.
- [x] Production: `docker-compose.prod.yml` (Production, secrets from env, no seed, Postgres/OSRM not published), `Dockerfile` no longer forces Development and has a `HEALTHCHECK`; `/health` (Postgres, OSRM degraded). Unused `Microsoft.SemanticKernel*` and `Itinero` removed from the API.
- [x] Loading: Brotli/Gzip response compression, `Cache-Control` (versioned assets a year immutable, `/lib` `/fonts` a week, the rest revalidated), output cache 60 s for the map and package catalogs.
- [x] Truck bans: all 278 bans were `pending`, so web map and phones showed **none**. Bans from truckban.eu now go live automatically (`TruckBans:AutoApprove`, default on; an administrator can still reject), and a ban cancelled at the source stops showing.
- [x] EES / Schengen 90-180 (`Services/Ees`, `Sql/11-ees.sql`, `api/ees`): days per driver and country from the phone's GPS (`driver_country_days`, positions now carry `driver_id`), days without a fix between two Schengen days count, manual stays, rolling 180-day window, score 0-100, "can stay until", "next entry from", days that free up. Web: driver details; phone: EES page and home tile; driver portal "EU 90/180" now uses it (was EU instead of Schengen list and planned routes instead of driven days).
- [x] Phone: system splash is empty (only one start-up screen, MainPage); home screen "Brzi pristup" tiles per role (driver, dispatcher/administrator, not signed in); old Upravljanje block, menu grid and Troškovi card replaced by tiles.
- [x] Architecture: `BusinessService` split by area (`Services/Business/BusinessService.*.cs`) behind `IVehicleService`, `IDriverService`, `IOrderService`, `ITripService`, `IFleetDashboardService`; pages and `BusinessController` depend on the interfaces. EES uses `IEesRepository` (Dapper) + `IEesService`.
- [x] Tests: `Tests/ProMapCargo.Tests` (xUnit, 12 tests: EES rule, truck ban time zones).

## Next sprint (2026-10-31)

Phone / navigation
- Release signing on the phone: uninstall the debug build once (offline maps and sign-in are lost), install the release APK; from then on updates come from the server ("Ažuriraj").
- Offline maps on the phones: "Ažuriraj" to the zoom-14 maps (rivers, detail); check rivers and lakes on the road.
- Drive test with real GPS: snapping of the arrow to the route, reroute, voice timing, speed (indoors the GPS drifts).
- Speed limits per road: the graph has no maxspeed; needs maxspeed in the importer and the offline packages (road data: only with a go-ahead). Today the sign shows the truck's maximum speed from its profile.
- Truck ban on the route itself: warn when the ETA in a country falls inside a ban (calendar and country locator exist).
- Night/day map style, lane arrows from OSM turn:lanes, junction view for motorway exits, POI icons (fuel, truck parking) along the route.

Server / web
- Forms Vehicles/New, Drivers/New, Orders/New stay on the JSON API (shared with the phone); add server-side paging to lists over 500 rows.
- Health of the offline packages: a test that routes Beograd-Budimpešta on koridor-10 and Beograd-Sarajevo on zapadni-balkan after every rebuild.
- Production run on the server: HTTPS (reverse proxy), `docker-compose.prod.yml` secrets, backups of Postgres, then remove `usesCleartextTraffic`.
- Tests for the services (DriverAppService, FinanceService, EesService with a test database).

## Not used: removed 2026-10-31
- `wwwroot/maps/serbia.pmtiles` (232 MB, OpenMapTiles schema: blank with the Protomaps style; Monitoring now uses `serbia-nav.pmtiles`), `wwwroot/maps/belgrade.mvt`.
- `scripts/build-serbia-pmtiles.*`, `scripts/build-europe-osrm-truck.*`, `scripts/apply-local-map.ps1`; README updated.
- Stale `Pages\Fleet` and `tmp\` entries in `ProMapCargo.Api.csproj`; `copy-lucide.cjs` moved to `scripts/` where `npm run icons:build` looks for it.

## Not used: decide before removing
- Shrinking `.git` (2.9 GB, old `.github/.tools` and the Notepad++ installer are still in history) needs `git filter-repo` and a force push: only on an explicit go-ahead.
- `osm/serbia-latest.osm.pbf` (Sep 22) is an older copy of `osm/geofabrik/serbia-latest.osm.pbf` (Oct 11) but still the default `-Pbf` of `Tools/OfflineBundleBuilder/build-offline-package.ps1`; switching the default changes the Serbia package data (road data: go-ahead first).
- `.vs/` (212 MB) and `bin/obj` folders are local build output (ignored, can be deleted any time).

## Done 2026-10-31 evening (not committed)
- [x] Profile (`/Account/Manage`) was a static mock: "Sačuvaj profil" only showed a toast, name/phone/user id/sessions/2FA/activity were made up. Now a real form (`OnPostAsync`, `[BindProperty]`, validation, antiforgery): name, e-mail (also the user name), phone via `IAccountAdminService.UpdateOwnProfileAsync` (unique e-mail, linked driver follows, audit `User.UpdateOwnProfile`), cookie refreshed so the header shows the new name at once. Photo uploads on choosing it. Security: change password, e-mail confirmed or not, sign-out; access: real roles and permissions.
- [x] Header: the user chip always said "Administrator" (`IsAuthenticated ?? true && ...` precedence bug). Now full name + role, photo or initials, and a menu with Moj nalog, Administracija and Greške sa telefona (administrator), Podešavanja, Odjava (POST). The sidebar "SISTEM" block is gone; signed-out users keep Prijava/Registracija there.
- [x] Removed from git, kept on disk and ignored: `.github/.tools`, `.agents`, `apm.yml`, `apm.lock.yaml`, `skills-lock.json` (1,031 files). Deleted the old local OSRM setup (`scripts/start-osrm.*`, `start-dev.*`, `install-osrm-service.ps1`, `prepare-local-map-assets.*`, `profiles/osrm/truck.lua`) and `osm/balkans-hungary-slovakia.*`; README OSRM line fixed.
- [x] iTrack, final shape (2026-10-31 evening): links are stored in the database (`telematics_links`, migration `ITrackTelematics`) and added on `/vehicles/itrack` (button "iTrack linkovi" on Vozila and Dispatch): the pasted share link is checked against iTrack, its vehicles are created or matched by registration, the driver named in the description ("/AB490PZ, Rados Rajcic - Programer") is created and put on the vehicle. Every 15 s the latest state goes to `vehicle_telematics` (address, coordinates, speed, time, FMS odometer, battery, fuel 1, fuel 2, total fuel, engine temperature, all sensors as JSON), the odometer also to `vehicles.odometer_km`, every new path point to `vehicle_position_events` (source Telematics). The share link sends no address: street from OSRM nearest (100 m), settlement from the offline place index. Several vehicles: add each link (or one link sharing several vehicles).
- [x] Dispatch rebuilt on the database: KPI, fleet map and the vehicle list (`/api/dispatch/vehicles`, 15 s); clicking a vehicle zooms the map, shows the 10 fields and draws the path of the last 12 h (`/api/dispatch/vehicles/{id}/track`). Removed: Aktivne ture panel, Operativni događaji, Fleet status, Border watch (own pages exist). Fixed on the way: dispatch chip colours, every Leaflet popup (a zoom-button rule forced 30x30 px).
- [x] Demo data deleted on request (backup `C:\Users\rale_\promap-backups\demo-data-2026-10-31.sql`): 8 vehicles, 4 drivers, trips, orders, stops, alerts, compliance documents, costs, logs, positions of the deleted vehicles. Kept: company, user accounts, road data. `DemoDataSeeder` runs only with `Seed:DemoData=true` (it used to run in every Development start).
- iTrack share link expires 2026-12-31 (login reply `expiry`): make a new link in iTrack, add it on /vehicles/itrack and remove the old one.
- Run the iTrack sync in one API only: Docker and a Visual Studio run at the same time both read the links.
- User accounts vozac@vozac.com and others still exist without driver profiles (only the profiles were deleted): decide whether to remove them.

## Done 2026-10-31 night (not committed)

- [x] Every API controller is thin: data access and rules moved to services with interfaces (`IDriverAppService`, `IComplianceService`, `IFinanceService`, `IAlertService`, `IChatService`, `IOperationsService`, `IModerationService`, `IMobileErrorService`, `ITripRouteService`, `IGpsTelemetryService`, `IStoredFileService`, `IRestrictionAdminService`). Outcomes are exceptions (`Services/ServiceExceptions.cs`) mapped once by `ServiceExceptionFilter` to 400/401/404/409. No controller takes `ProMapCargoDbContext` any more.
- [x] Fixed on the way: `api/operations` bound the entity from the body (a client could post an already approved cost or another company's driver/trip); `api/driver/trips/{id}/start` restarted completed/cancelled trips; driver route accept/reject ran a synchronous query inside LINQ.
- [x] EF Core migrations: `Data/Migrations/*_Baseline` (32 tables, matches the database). An existing database is recorded as baseline on start, an empty one is created by `MigrateAsync`; schema changes from now on: `dotnet ef migrations add <Name>`.
- [x] Minified scripts and styles outside Development (`scripts/minify-assets.mjs`, `MinifiedAssetsMiddleware`, Docker `assets` stage): navigation.js 42 -> 22.6 KB, promap.css 101 -> 80 KB (Brotli).
- [x] `NavigationViewModel` split into partial files (Search, Simulation, Gps, Routing, Guidance, Geometry); main file 2,351 -> 788 lines, no logic change.
- [x] Local start from Visual Studio: database host `postgres`/`localhost` -> `127.0.0.1` (localhost resolved to [::1], Docker publishes IPv4 only); `Routing:OsrmBaseUrl` -> `127.0.0.1:5001`.
- [x] Out-of-coverage routes (driver report 2026-10-30, Beograd - Budimpešta): the offline catalog carries each package's bounds; the app names the region to download ("Koridor 10") instead of a generic message.
- [x] App 1.1 (build 2) signed and published (`app-releases/`, now mounted into the API container): phones offer "Ažuriraj".
- Phone over adb: TLS refused, the phone must be paired again (Bežično otklanjanje grešaka -> Upari uređaj kodom).
- Rivers on the phone: maps were rebuilt at z14; check after "Ažuriraj" in Offline mape (headless Chrome cannot render the WebGL map for a screenshot).
- Forms (Vehicles/New, Drivers/New, Orders/New) stay on the JSON API: the same endpoints serve the phone, validation and CSRF are on the server; moving them to OnPost would duplicate the rules.

## Architecture (2026-10-30 review, discuss first)

A1. **Data access is mixed.** 13 controllers and `Pages/MobileErrors` take `ProMapCargoDbContext` or `NpgsqlDataSource` directly and hold business rules (Alerts, Chat, Compliance, Driver, Files, Finance, MobileErrors, Moderation, NavigationTelemetry, Operations, Reports, RestrictionAdmin, TripRouting). Proposal: controllers and page models call only services; services own the rules and validation.
A2. *(partly done 2026-10-30: area interfaces over BusinessService)* **Repository.** EF Core `DbContext` is already a unit of work with `DbSet` repositories; a generic `IRepository<T>` over it adds nothing. Proposal: per area a service with an interface (`ITripService`, `IOrderService`, `IVehicleService`, `IDriverService`) that uses the `DbContext`; Dapper/SQL stays in the existing repositories (`PostGisRoutingRepository`, `PostgresRestrictionRepository`, `TruckBanRepository`). `BusinessService` (1,604 lines) splits along those areas.
A3. *(partly done 2026-10-30)* **Interfaces.** Only routing, geocoding, restrictions and account admin have one. Add them for the services above and the `*Queries` classes, so pages and controllers are testable.
A4. **Razor Pages.** 19 of 30 page models only seed the first load (`InitialDataPageModel.Seed`) and every write goes through `/api/...` with JavaScript; `OnPost` exists only in Account pages and MobileErrors. Either choice is valid, the mix is the problem. Proposal: keep the API + JS for live screens (Monitoring, Navigation, Dispatch), move plain forms (Vehicles/New, Drivers/New, Orders/New, Account) to `OnPostAsync` with `[BindProperty]`, validation and anti-forgery; shared form markup into partials.
A5. **Feature folders.** `Models/BusinessModels.cs` (619 lines) holds every entity and DTO; split per area (`Fleet/`, `Orders/`, `Trips/`, `Finance/`) with entity configuration in `IEntityTypeConfiguration<T>` classes instead of one `OnModelCreating`.
A6. *(done 2026-10-30)* **Unused packages:** `Microsoft.SemanticKernel`, `Microsoft.SemanticKernel.Agents.Core` and `Itinero` are referenced by the API but not used by its code (publish size, attack surface).
A7. **Schema:** no EF migrations; `DatabaseInitializer` runs `Sql/07..10` on every start. Proposal: baseline migration once, then migrations for every schema change.
A8. **Mobile:** `NavigationViewModel` 2,351 lines, `DashboardViewModel` 909; split into services (guidance, voice, rerouting). Views use code-behind for clicks where commands would do.
A9. *(2026-12-15 review, needs a decision)* **Roles and permissions.**
  - Production roles start empty. `IdentitySeeder.BootstrapAdministratorAsync` creates the roles (Driver, Dispatcher, Accountant, Administrator, Master) without permissions; the defaults (Dispatcher = dispatch/trips/drivers/vehicles/orders/navigation/alerts/finance/mail) exist only in `Data/DemoDataSeeder.cs`, which runs only with `Seed:DemoData`. On the VPS a new dispatcher sees nothing until the admin ticks each permission in Administracija → Dozvole. Proposal: one default permission set per role in `AppRoles`, applied once when a role is created (never overwriting the admin's later choices).
  - `settings.manage` and `navigation.live` are checkboxes with no check behind them. `roles.manage` and `permissions.manage` are read only by the phone. The settings pages check `users.manage` or Administrator. Proposal: either enforce them (settings pages → `settings.manage`) or remove them from `PermissionCatalog`.
  - Access is checked in three places: `RolePageFilter` by folder, `[Authorize(Policy)]` on some page models, and `Require(...)` in services. `DemoDataSeeder` also has a "Moderator" role that is not in `AppRoles.Assignable`. Proposal: one table of page → permissions.
A10. *(2026-12-15)* **Two form styles.** The `vehicle-field` blocks (Company, Customers, Sent) and the `pm-field`/`pm-input` blocks from tailwind.css (Reports, Audit, Orders/New, Calculate) look different. Dialogs too: each one (admin, mail, chat, mail accounts) has its own CSS. Proposal: one form-field style and one dialog style. **Done 2026-12-15** (`7134100`, `328edac`): one rule each for buttons (`pm-btn`), fields (`pm-input`/`pm-select`/`vehicle-field`), tables (`pm-table`), cards (`pm-card*`), tabs (`pm-tabs`/`pm-tab`), dialogs (`pm-dialog`), empty states (`pm-empty`) and inner tiles (`pm-tile`); badges and KPI cards untouched. Still per page: navigation map overlays (`nav-*`), the bottom-sheet app-install dialog.
A11. *(2026-12-15)* **Exports.** CSV/Excel/PDF exist on Izveštaji (all ten report types), Finansije (CSV), Audit (CSV) and the invoice (PDF through print). The lists Nalozi, Ture, Vozila, Vozači, Klijenti, Fakture, Usklađenost, Upozorenja and SENT have none. Proposal: one shared "Izvoz" (CSV/Excel through `ReportQueries.Csv/Xlsx`, PDF through the print sheet `.pm-print-sheet`) on each list.
A12. *(2026-12-15)* **SENT gaps** (checked against puesc.gov.pl). Import and export: the Polish recipient or sender registers the notification and passes the SENT number and carrier key to the carrier; the app supplements it (SENT_202/102), so that part matches. Transit (SENT_300): the carrier registers it and gets the SENT number itself; the app does not do this. RMPD_100: since 1 Nov 2024 every non-EU carrier (Serbia included) must register each international carriage into Poland done under a permit, get a reference number and send GPS for the whole trip. This is separate from the SENT goods list and is not in the app. Proposal: SENT_300 and RMPD_100 on /sent, each with an explicit go-ahead. The developer sent a real PUESC confirmation (2026-12-15): it is an **RMPD_110** ("confirmation of the notification of the carriage and assigning the number"), not a SENT document, and it has **no QR code**. Its fields: reference number (RMPD...), status, carrier key, registration/modification time and user, carrier/sender/recipient (identification type and number, address), carriage start/end, loading/unloading country, goods yes/no, transport document (CMR no.), transport type (bilateral), permit (type, number, country, validity), journey direction, place of start (address, province, lat/lon), place of exit (border crossing, road), vehicle and trailer plates, GPS locator id. Proposal: an RMPD carriage record on /sent with these fields, entered by the carrier and filled from the confirmation; automatic submission needs the RMPD_100 XSD/web service from a PUESC test account.
  - **RMPD done (2026-12-15), not proven against PUESC.** /sent has the RMPD list and the permit register, /sent/rmpd/{id} the notification (order, truck, trailer, locator and dates come from the trip). `Services/Rmpd`: RMPD_100/101/104, answers 110/111/500, an automatic notification for an order that touches Poland, an alarm within 20 km of Poland without a number (phone GPS or iTrack). The driver sees the number on /driver and on the phone (new field `trip.rmpd` in api/driver/portal; the phone shows it from the next release). XML is validated against the official XSD in `RmpdTests`.
  - **RMPD open:** (1) no message has been exchanged with PUESC: needs a test account entered on /sent; the target system `SENT` fits the closed list in WS_CHANNEL.xsd (it has no RMPD), still to be proven by a real answer. (2) The Poland outline, crossings and roads in `PolandGeo` were written from memory: the dispatcher must check the crossing and voivodeship, or the list must be replaced with an official one. (3) Transit is recognised only from the route; the server graph does not cover Poland, so such an order may need the notification opened by hand. (4) RMPD_406 (status query) is not sent. (5) SENT_300 is still not done.
  - **RMPD PDF file (2026-12-15):** `/sent/rmpd/{id}/pdf?handler=File` ("Preuzmi PDF") gives the confirmation as a real PDF, drawn on the server by `Services/Rmpd/RmpdPdf.cs` from the stored RMPD_110. PDFsharp-MigraDoc must stay on 6.2.x (MIT; 6.5 is AGPL with a licence key). Tested on Linux with a sample answer; not yet with one from PUESC.
  - **Carrier key (2026-12-15):** KD-… belongs to one notification (RMPD_110 gives a new one each time), so the company-wide default key is no longer copied to notifications. `transporter_profiles.carrier_key` is left unused; proposal: drop the column in a migration.
  - Failing test, not from this work: `ValidationMessagesTests.Message(Email)`: `[EmailAddress]` without its own text still answers in English. Proposal: handle that attribute separately in `ValidationMessages`.

## Production checklist (2026-10-30)

- Security: global `FallbackPolicy` (item 2), rate limiter on routing/geocoding/login/mobile-auth (item 3), prod compose and secrets (item 4), hashed refresh tokens (item 5), HTTPS on the server then drop `usesCleartextTraffic` (item 6), `Cookie.SecurePolicy = Always` behind HTTPS, anti-forgery on cookie-authenticated `POST /api/...` (SameSite=Lax is the only CSRF guard now), `Dockerfile` sets `ASPNETCORE_ENVIRONMENT=Development` (remove), upload type check by content not only extension, map/bundle downloads are anonymous (bandwidth abuse).
- Reliability: health checks (`/health` with Postgres + OSRM) for Docker/load balancer, structured logs with request id, `IHttpClientFactory` resilience (retry/timeout) for OSRM, graceful shutdown of hosted services.
- Loading: response compression (Brotli) for HTML/JSON/JS, long `Cache-Control` for `asp-append-version` assets, styles, fonts and PMTiles (immutable per file name), `navigation.js` (5,095 lines) and `promap.css` (19,400 lines) bundled and minified, `AsNoTracking` on read queries, output cache for catalogs (`/api/map-packages`, `/api/offline-routing-bundles`).
- Networking: SignalR with WebSockets only behind the proxy, `ForwardedHeaders` limited to the real proxy (now trusts any), OSRM and Postgres not published on the host in production.
- Data: Postgres backups (the routing graph can be rebuilt, users and orders cannot), DataProtection keys persisted (done in compose).

## P1: security and correctness

0. **User admin (`Services/AccountAdminService.cs`), new 2026-10-17:**
   - `GetDashboardAsync` lists the users of **every company** (no `CompanyId` filter); `ToggleActiveAsync`, `ToggleLockAsync`, `SetRoleAsync` load the target user without the company check, so an administrator of one firm can lock or change users of another.
   - `CreateUserAsync` / `UpdateUserAsync` assign `RoleNames` with only `users.manage`: a user manager can still make someone (or himself) Administrator. Role changes there must need `roles.manage`, and Administrator only from an Administrator.
   - Role permissions are global (roles are shared), so `permissions.manage` in one company changes every company.
1. ~~Handlers without permission checks~~: fixed, each handler now checks its permission.
2. *(done 2026-10-30, FallbackPolicy)* **Pages and APIs without sign-in.** 14 pages (Alerts, Audit, Compliance, Dispatch, Driver, Drivers, Finance, Moderation, Monitoring, Orders, Reports, Trips, Trips/new, Vehicles) and the controllers Alerts, Business, TruckBans have no `[Authorize]`. Fix: global `FallbackPolicy` (authenticated user), `[AllowAnonymous]` on Login/Register/ForgotPassword/ResetPassword/Lockout/AccessDenied, public files, map packages, offline bundles and mobile-auth. The developer asked on 2026-10-13 to leave `[Authorize]` off for now: ask before changing.
3. *(done 2026-10-30, rate limiter)* **`POST /api/routing/route` is anonymous and can run up to 300 s.** Fix: ASP.NET rate limiter on routing (and geocoding).
4. *(done 2026-10-30, docker-compose.prod.yml)* **docker-compose is a dev setup:** `ASPNETCORE_ENVIRONMENT=Development`, `MobileAuth__SigningKey` and `POSTGRES_PASSWORD` in git, `Seed__Enabled=true` (admin@admin.com / Admin123!). Fix: `docker-compose.prod.yml` with secrets from `.env`, no seed.
5. *(done 2026-10-30)* **Refresh tokens stored in plain text** (`Services/MobileTokenService.cs:44`, lookup at :72). Fix: store the SHA-256 hash. Schema unchanged (same column), existing phones sign in again once.

## P2: mobile

6. `usesCleartextTraffic="true"` stays: the server is on the company LAN over HTTP at an address the driver types in. With HTTPS on the server it can go.
7. Remaining `async void`: `SafeUi.Run`, `NavigationPage.OnOpenServerSettingsClicked`, `TripDetailsViewModel.OpenReceipt`.
8. **Voice guidance talks every few seconds:** `NavigationViewModel.SpeakNextPromptAsync` runs on every GPS fix and speaks whenever the distance bucket changes (every 50 m below 1 km, every 250 m above): at 50 km/h that is every 3-4 s. Fix: speak at fixed points (2 km, 1 km, 400 m, 150 m, at the turn) once per maneuver; the voice button becomes on/off (mute), stored in `AppSettings.VoiceGuidance`.
9. **Expense receipt from the camera never works:** `MediaPicker.CapturePhotoAsync` needs `android.permission.CAMERA` and the `IMAGE_CAPTURE` query in the manifest; the exception is swallowed, so the expense goes without a receipt. "Galerija/PDF" only offers images (`FilePickerFileType.Images`). Amount is always EUR. The 7 dialogs in a row should be one form page; expenses could queue offline (they carry their own `IncurredAt`).
10. **Receipt opens in the system browser** (`TripDetailsViewModel.OpenReceipt`): `api/files/{id}` needs the app's token, the browser gets 401. Fix: download with `ApiClient` and open the local file (`Launcher.OpenAsync`).
11. Requested 2026-10-17, not done yet: arrival at a stop automatic at 200 m; `splash.svg` with a 0-100 % bar; one icon set across web and mobile; voice on/off (item 8); all proposals from the 2026-10-17 list (truck profile from the trip vehicle, bans in routing, route through all stops, proof of delivery, push for new routes, driving-time rules, speed limits, night map, error log, update check, HTTPS, battery saving).

## P2: web (browser pass 2026-10-17, admin, 1600 px and 390 px)

- All 30 pages load, no script errors, no text under 12 px.
- `/` (public home) is wider than a phone (429 px at 390 px): the decorative `.pm-bg-glow`, `.pm-routing-orbit`, `.pm-route-river` stick out. Fix: `overflow-x: clip` on the page wrapper.
- Role names in English in user admin ("Dodaj Dispatcher", "Driver", "Moderator") and "Status"/"Loading" labels on Trips, Orders, Vehicles/New, Drivers/New, Compliance.
- `/driver` for a non-driver account logs a 404 in the console (the page handles it; the API could answer 200 with `isDriver:false`).
- Build is broken repeatedly by a second API started from `bin\Debug` (`dotnet run` on :8090 by Copilot): run it with `-c Release`.

## P3: maintenance

10. *(started 2026-10-30: Tests/ProMapCargo.Tests)* **No test project.** Candidates: `PostGisAStarRouter`, `TruckEdgeEvaluator`, `OfflineRouter` with a small test graph (xUnit).
11. **`.git` is 3 GB.** History has `pmtiles.exe`, a Notepad++ installer under `Pages/`, `.github/.tools/.store`. Still tracked: `.github/.tools/dotnet-script.exe` and `.playwright-mcp/*` (already in `.gitignore`, needs `git rm -r --cached`). History rewrite (`git filter-repo`) only with explicit consent.
12. **Local `dotnet run` does not match CLAUDE.md:** `.env` uses `Host=postgres`, `appsettings.json` has `OsrmBaseUrl` `:5090` while OSRM runs on `:5001`. Fix: `appsettings.Development.json` with localhost values.
13. **Build warnings:** `IndexModel.Page` hides `PageModel.Page()`, CS8602 in `RoutingController.cs:564`, `IpAddressLocationService.cs:58`, `OsrmRoutingService.cs:30`, unused `hub` in `BusinessServices.cs:9`.
14. **npm dev tooling:** 7 advisories (5 high, 2 moderate: `braces`, `postcss-selector-parser`) in the Tailwind build chain. Not shipped to users; update Tailwind/PostCSS. GitHub Dependabot alert #2 not readable with the current token.

## Refactoring candidates (larger, discuss first)

15. `wwwroot/js/navigation.js` (5003 lines) and `wwwroot/js/pages/monitoring-index.js` (2088): split into ES modules (map, route panel, telemetry).
16. `wwwroot/css/promap.css` still 19,400 lines: split per page or component, drop duplicates (`.pm-kpi` variants).
17. `Pages/Account/Manage/Index.cshtml` (1808), `Pages/Alerts/Index.cshtml` (1188), `Pages/Vehicles/New.cshtml` (1151): move repeated markup into partials.
18. `Routing/PostGisAStarRouter.cs` (1012): separate graph loading, search and path assembly; covered by tests from item 10 first.
