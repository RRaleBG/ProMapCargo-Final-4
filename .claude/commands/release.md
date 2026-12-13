---
description: Build the signed Android release (APK or AAB) of ProMapCargo.Mobile, optionally install or publish it
argument-hint: "[apk|aab] [-PlayStore -ServerUrl https://...] [-Install] [-Publish] [-Deploy] [-Version x.y] [-Build n] [-Notes \"...\"]"
allowed-tools: PowerShell, Read, Grep
---

Build a signed release of the ProMap Cargo phone app with `Tools/release/build-release.ps1`.
Arguments from the developer: `$ARGUMENTS` (empty = signed APK only, no install, no publish).

Steps:

1. Check prerequisites and stop with a short Serbian message if one is missing:
   - the key `%USERPROFILE%\.promap\promapcargo-release.keystore` exists
     (if not: tell the developer to run `pwsh Tools/release/create-signing-key.ps1`; never create a key yourself);
   - `%USERPROFILE%\.promap\keystore-password.dpapi` exists. Without it the script asks for the password
     interactively, which this session cannot answer: tell the developer to run the build with `! pwsh Tools/release/build-release.ps1 ...`.
   - for `-Install`: `adb devices` shows a device.
2. Read `ApplicationDisplayVersion` and `ApplicationVersion` from `ProMapCargo.Mobile/ProMapCargo.Mobile.csproj`.
   - `aab` or `-Publish` without `-Build`: propose the next build number (current + 1) and ask before building,
     because Google Play and the in-app updater both require a higher build number.
   - Pass versions through `-Version` / `-Build`: the script writes them into the csproj as well (commit that change with the release), so the repository always shows the last released build.
3. Run the script (timeout 600000 ms):
   `pwsh Tools/release/build-release.ps1 [-Aab] [-Install] [-Publish] [-Version ..] [-Build ..] [-Notes ".."]`
   `-Install` and `-Publish` apply only to APK; ignore them with a note if `aab` was requested.
   `aab` is always the Google Play variant (`-PlayStore`): it needs `-ServerUrl https://...` (the public API address);
   ask for it if missing. `-PlayStore` with an APK builds the Play variant for testing on a phone; never with `-Publish`.
   Play Console steps and texts: `docs/google-play.md`.
   `-Deploy` = the release goes live on the VPS (`Tools/release/deploy-vps.ps1`): the pushed commit is
   deployed to the server (backup, rebuild of the API, `/health`, automatic rollback) and the APK is published
   there for the phones. Before it: the work is committed and pushed (ask the developer; never commit or push
   on your own), and `%USERPROFILE%\.promap\vps.json` exists (if not, point to the header of `deploy-vps.ps1`).
   Deploying restarts the live server: confirm with the developer before running it.
4. Report in Serbian, briefly: the result (uspeh/greška), package path and size, version and build,
   whether it was installed or published (`app-releases/version.json`). On failure show the relevant error lines,
   not the whole log, and suggest the fix.

Never print, log or store the keystore password, and never commit anything from `bin/`, `app-releases/` or `%USERPROFILE%\.promap\`.
