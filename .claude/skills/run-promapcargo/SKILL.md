---
name: run-promapcargo
description: Run, start, drive and screenshot ProMap Cargo - the web UI/API (headless browser driver, signed in as admin) and the Android app on the connected phone (adb driver). Use to check a page renders, click through a flow, read console/HTTP errors, verify a fix in the running app, take a screenshot of the web or the phone, or deploy a change to the local docker API.
---

# Run ProMap Cargo

Windows, PowerShell, from the repo root. Paths below are relative to the repo root.
The web/API runs in docker (`promap-api` on http://localhost:8080, with `promap-postgres`, `promap-osrm`).
Drive it with `driver.mjs` (Playwright, headless Edge/Chromium); drive the phone with `phone.ps1` (adb).
Screenshots and the saved session go to `.claude/skills/run-promapcargo/out/` (git-ignored). Look at the PNGs.

## Web: agent path

```powershell
$D = '.claude/skills/run-promapcargo/driver.mjs'
node $D health                                   # 200 Healthy
node $D shot /dispatch dispatch                  # -> out/dispatch.png + {url,title,signedOut,errors[]}
node $D do /dispatch finance-via-nav "click=a[href='/finance']" "waitfor=main"
node $D eval /vehicles/itrack "document.querySelector('main').innerText.slice(0,500)"
node $D fetch /vehicles/itrack                   # status + body, with the session cookie
node $D sweep 390x844 /dispatch /trips /finance  # per page: errors, overflowX, elements past the edge, English words; out/sweep-390-*.png
```

- `errors` lists console errors, page errors and every HTTP response >= 400. `signedOut: true` means
  the page redirected to `/login` or the 2FA page: run `login` again.
- `do` steps: `click=<css>`, `fill=<css>=<value>`, `press=<key>`, `wait=<ms>`, `waitfor=<css>`, `goto=<path>`.
- Nav links (for `click=`): `/dispatch /orders /trips /clients /Vehicles /Drivers /messages /alerts
  /moderation /audit /compliance /finance /invoices /reports /vehicles/itrack /orders/new`.
- Other base URL: `$env:PROMAP_URL='http://...'`.

### Signing in (once; the admin has authenticator 2FA)

```powershell
$env:HEADED='1'; node .claude/skills/run-promapcargo/driver.mjs login
```

A visible Edge window opens on the 2FA page; **the developer types the code from their phone**
(the driver waits up to 5 min). It ticks "remember me / remember this computer" and saves
`out/state.json`; later commands start signed in, and the session survives API container restarts
(the data-protection keys are in a docker volume). Without `HEADED`, `PROMAP_2FA_CODE=<6 digits>`
fills the code. Never read the authenticator secret from the database to get around 2FA.

## Phone: agent path

```powershell
pwsh .claude/skills/run-promapcargo/phone.ps1 launch          # force-stop + start rs.promapcargo.mobile
pwsh .claude/skills/run-promapcargo/phone.ps1 shot phone-start # -> out/phone-start.png + focused window
pwsh .claude/skills/run-promapcargo/phone.ps1 log 60           # the app's logcat
```

The script also has `tap <x> <y>`, `text <s>`, `key <BACK|HOME|...>`, `stop` (not exercised yet).
Building/installing the APK: the `release` command and `promap-maui` skill.

## Deploying a server change (ask the developer first)

The container runs an **image**, not the working tree. To see a C#/Razor/JS change on :8080:

```powershell
dotnet build ProMapCargo.Api.csproj -nologo -v q
docker compose up -d --build api
docker logs promap-api --since 5m 2>&1 | Select-String 'fail:|Exception|iTrack link'
```

This restarts the live server the phones use and ships **every uncommitted change**. Ask first.

## Gotchas

- **Never run `dotnet run` of the API while `promap-api` is up.** Both run the hosted services (iTrack
  sync, geofence, data retention, truck-ban sync) on the same and only database `promapcargo`:
  duplicate positions/alerts. No config switch turns them off. Startup also runs `MigrateAsync()`
  on that DB. The launch profile is `ProMapCargo` (http://localhost:8090); with a wrong
  `--launch-profile` it starts outside Development and dies on `MobileAuth:SigningKey`.
- Use PowerShell. Git Bash rewrites `/login` arguments to `C:/Program Files/Git/login` (MSYS path
  conversion), so `shot /dispatch` opens a nonsense URL that redirects to /login.
- Playwright is not a repo dependency (don't add it). The driver loads the one bundled in the global
  `@playwright/mcp`; that build wants a Chromium revision missing from `%LOCALAPPDATA%\ms-playwright`,
  so it falls back to the system Edge (`msedge`), then Chrome. `$env:PROMAP_BROWSER` forces a channel.
- `dotnet test Tests/ProMapCargo.Tests` aborts inside Claude Code's shell here (even unsandboxed):
  `testhost` gets `Win32Exception (5): Access is denied` opening its parent process. Ask the developer to
  run the tests in their own terminal.
- Phone screenshots are 1440x3120; when a viewer scales them down, convert coordinates back before
  `tap` (e.g. shown at 1189 wide -> multiply by 1.21).
- Samsung Secure Folder (user 150): some `adb shell pm/dumpsys` calls print a SecurityException for that
  user; the output for user 0 still follows. Do not `adb exec-out screencap -p > x.png` in PowerShell:
  the pipe corrupts the PNG (phone.ps1 pulls the file instead).
- The server place index (`OfflinePlaceGeocodingService`) loads every `wwwroot/offline-bundles/*.places`
  into memory: with all European regions that is ~1.75 GB heap (peak ~2.9 GB) and fails in the 4 GB
  container. iTrack then runs without the settlement name; `api/geocode` search fails.

## Troubleshooting

| Symptom | Fix |
|---|---|
| `browserType.launch: Executable doesn't exist ... chromium_headless_shell-1246` | Handled by the Edge fallback; if Edge is missing, set `PROMAP_BROWSER=chrome`. |
| `Assertion failed: !(handle->flags & UV_HANDLE_CLOSING)` after a command | `process.exit()` right after `fetch` on Windows; the driver sets `exitCode` instead. |
| `login` ends on `/Account/LoginWith2fa`, "2FA required" | Rerun with `$env:HEADED='1'` and let the developer type the code. |
| iTrack link shows GREŠKA `OutOfMemoryException` | Place index load (see Gotchas). `docker logs promap-api` shows `Place index load failed`. |
