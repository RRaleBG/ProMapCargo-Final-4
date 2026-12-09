---
description: Build the signed Android release (APK or AAB) of ProMapCargo.Mobile, optionally install or publish it
argument-hint: "[apk|aab] [-Install] [-Publish] [-Version x.y] [-Build n] [-Notes \"...\"]"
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
   - Do not edit the csproj; versions go through `-Version` / `-Build`.
3. Run the script (timeout 600000 ms):
   `pwsh Tools/release/build-release.ps1 [-Aab] [-Install] [-Publish] [-Version ..] [-Build ..] [-Notes ".."]`
   `-Install` and `-Publish` apply only to APK; ignore them with a note if `aab` was requested.
4. Report in Serbian, briefly: the result (uspeh/greška), package path and size, version and build,
   whether it was installed or published (`app-releases/version.json`). On failure show the relevant error lines,
   not the whole log, and suggest the fix.

Never print, log or store the keystore password, and never commit anything from `bin/`, `app-releases/` or `%USERPROFILE%\.promap\`.
