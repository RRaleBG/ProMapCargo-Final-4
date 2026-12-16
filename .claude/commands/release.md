---
description: Build the signed Android release (APK or AAB) of ProMapCargo.Mobile and put it live on the VPS (server + APK), optionally install it
argument-hint: "[apk|aab] [-PlayStore -ServerUrl https://...] [-Install] [-NoDeploy] [-Version x.y] [-Build n] [-Notes \"...\"]"
allowed-tools: PowerShell, Read, Grep
---

Build a signed release of the ProMap Cargo phone app with `Tools/release/build-release.ps1`.
Arguments from the developer: `$ARGUMENTS` (empty = signed APK that goes live on the VPS, no install).

**Every release goes to the VPS** (the developer, 2026-12-13): the script deploys by default
(`Tools/release/deploy-vps.ps1`: the committed code goes live on the server, the APK is offered to the phones
from there). No extra confirmation is needed for that. Only `-NoDeploy` (the developer asks for a build on
this PC only) or the Play variant as an APK (`-PlayStore` without `aab`, a test build) stay off the VPS.

Steps:

1. Check prerequisites and stop with a short Serbian message if one is missing:
   - the key `%USERPROFILE%\.promap\promapcargo-release.keystore` exists
     (if not: tell the developer to run `pwsh Tools/release/create-signing-key.ps1`; never create a key yourself);
   - `%USERPROFILE%\.promap\keystore-password.dpapi` exists. Without it the script asks for the password
     interactively, which this session cannot answer: tell the developer to run the build with `! pwsh Tools/release/build-release.ps1 ...`.
   - for `-Install`: `adb devices` shows a device.
   - unless `-NoDeploy`: `%USERPROFILE%\.promap\vps.json` exists (if not, point to the header of `deploy-vps.ps1`),
     and `git status` shows no uncommitted change of tracked files (the script stops on it before building).
     If there are some, list them and ask the developer to commit (never commit or push on your own).
2. Read `ApplicationDisplayVersion` and `ApplicationVersion` from `ProMapCargo.Mobile/ProMapCargo.Mobile.csproj`.
   - no `-Build` given (every release reaches the phones or Google Play): propose the next build number (current + 1) and ask before building,
     because Google Play and the in-app updater both require a higher build number.
   - Pass versions through `-Version` / `-Build`: the script writes them into the csproj as well (commit that change with the release), so the repository always shows the last released build.
3. Run the script (timeout 600000 ms):
   `pwsh Tools/release/build-release.ps1 [-Aab] [-Install] [-NoDeploy] [-Version ..] [-Build ..] [-Notes ".."]`
   Since `-Build` must grow for the phones to take the update, always settle the build number first (step 2).
   `-Install` applies only to APK; ignore it with a note if `aab` was requested.
   `aab` is always the Google Play variant (`-PlayStore`): it needs `-ServerUrl https://...` (the public API address);
   ask for it if missing. `-PlayStore` with an APK builds the Play variant for testing on a phone; never with `-Publish`.
   Play Console steps and texts: `docs/google-play.md`.
   Deploy (default): the committed code goes live on the VPS (backup, new API version, `/health`, automatic
   rollback; the release commit is pushed afterwards) and the APK is published there for the phones. With `aab`
   only the server goes live. The script itself commits the version it writes into the csproj.
4. Report in Serbian, briefly: the result (uspeh/greška), package path and size, version and build,
   whether it was installed, whether it went live on the VPS (`/health`, version on the server). On failure show the relevant error lines,
   not the whole log, and suggest the fix.

Never print, log or store the keystore password, and never commit anything from `bin/`, `app-releases/` or `%USERPROFILE%\.promap\`.
