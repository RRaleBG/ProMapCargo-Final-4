# Builds the signed Release APK of the mobile app with the release key
# (see create-signing-key.ps1) and optionally installs it on a connected device.
#
# Every release goes live on the VPS by default (server + APK for the phones, see -Deploy);
# -NoDeploy builds only on this PC. The Play variant as an APK (-PlayStore without -Aab) is a
# test build and is never deployed.
#
#   pwsh Tools/release/build-release.ps1                    # APK in ProMapCargo.Mobile/bin/release-publish + VPS
#   pwsh Tools/release/build-release.ps1 -NoDeploy -Install # only build and install via adb, nothing goes live
#   pwsh Tools/release/build-release.ps1 -Version 1.1 -Build 2
#   pwsh Tools/release/build-release.ps1 -Aab -Build 35 -ServerUrl https://server.example
#                                                           # .aab for Google Play (implies -PlayStore)
#   pwsh Tools/release/build-release.ps1 -PlayStore -ServerUrl https://... -Install
#                                                           # the Play variant as an APK, to test it on a phone
#   pwsh Tools/release/build-release.ps1 -Version 1.1 -Build 2 -Publish -Notes "Šta je novo"
#                                                           # the server offers it to the phones
#   pwsh Tools/release/build-release.ps1 -Build 34 -Deploy -Notes "Šta je novo"
#                                                           # release goes live on the VPS: server + APK
#                                                           # (Tools/release/deploy-vps.ps1, %USERPROFILE%\.promap\vps.json)
#
# The password is decrypted only for this build and passed via a restricted temporary
# file (the Android AAB signer does not support the env: MSBuild password prefix).
param(
    [string]$KeystorePath = (Join-Path $env:USERPROFILE ".promap\promapcargo-release.keystore"),
    [string]$Version,
    [int]$Build,
    [switch]$Install,
    [switch]$Aab,
    [string]$Device,
    # Copies the APK to app-releases/ on this server: the phones see the new version
    # (api/mobile/app/latest) and offer the update. -Build must be higher than the installed one.
    [switch]$Publish,
    [string]$Notes,
    # Google Play variant: no self-update from the company server (Play forbids it) and
    # -ServerUrl, the public HTTPS address of the API, as the app's default server.
    [switch]$PlayStore,
    [string]$ServerUrl,
    # Release to the VPS: the pushed commit goes live on the server (deploy-vps.ps1) and the
    # APK (implies -Publish) is offered to the phones from there. With -Aab only the server.
    # Default since 2026-12-13 (the developer: every release goes to the VPS); kept so older
    # calls with -Deploy still work.
    [switch]$Deploy,
    # Build only on this PC: nothing is deployed or committed.
    [switch]$NoDeploy
)

$ErrorActionPreference = "Stop"
# An app bundle only ever goes to Google Play.
if ($Aab) { $PlayStore = [switch]::new($true) }
if ($NoDeploy) { $Deploy = [switch]::new($false) }
elseif (-not ($PlayStore -and -not $Aab)) { $Deploy = [switch]::new($true) }
if ($PlayStore) {
    if (-not $ServerUrl -or -not $ServerUrl.StartsWith("https://")) {
        throw "Play verzija traži javnu HTTPS adresu servera: -ServerUrl https://..."
    }
    if ($Publish) {
        throw "-Publish je za ažuriranje sa firminog servera; Play verziju ažurira Google Play."
    }
}
if ($Deploy) {
    if (-not $PlayStore) { $Publish = [switch]::new($true) }
    $vpsConfig = Join-Path $env:USERPROFILE ".promap\vps.json"
    if (-not (Test-Path $vpsConfig)) {
        throw "-Deploy traži $vpsConfig (adresa i SSH pristup VPS-u, vidi Tools/release/deploy-vps.ps1)."
    }    # Phones that install the APK from the VPS talk to the VPS (public HTTPS address in vps.json).
    if (-not $ServerUrl) { $ServerUrl = (Get-Content $vpsConfig -Raw | ConvertFrom-Json).publicUrl }
    # Only committed code goes live (deploy-vps.ps1): stop now, not after the long app build.
    # The csproj is left out: this script writes the version into it and commits it itself.
    $dirty = git -C (Resolve-Path (Join-Path $PSScriptRoot "../..")) status --porcelain --untracked-files=no |
        Where-Object { $_ -notmatch 'ProMapCargo\.Mobile/ProMapCargo\.Mobile\.csproj$' }
    if ($dirty) {
        $dirty | Select-Object -First 15 | ForEach-Object { Write-Host "  $_" -ForegroundColor Yellow }
        throw "Izdanje ide na VPS, a ima necommit-ovanih izmena. Prvo commit (ili -NoDeploy za izdanje samo na ovom računaru)."
    }
}
if (-not (Test-Path $KeystorePath)) {
    throw "Ključ ne postoji ($KeystorePath). Prvo: pwsh Tools/release/create-signing-key.ps1"
}

$repo = Resolve-Path (Join-Path $PSScriptRoot "../..")
$project = Join-Path $repo "ProMapCargo.Mobile/ProMapCargo.Mobile.csproj"
$output = Join-Path $repo "ProMapCargo.Mobile/bin/release-publish"

# -Version / -Build are written into the csproj too, so the repository always states the
# version that was last released (a Visual Studio build then shows the same number).
if ($Version -or $Build) {
    $csprojText = [IO.File]::ReadAllText($project)
    $currentBuild = [int]([regex]::Match($csprojText, '<ApplicationVersion>(\d+)</ApplicationVersion>').Groups[1].Value)
    if ($Build -and [int]$Build -lt $currentBuild) {
        throw "Build $Build je manji od trenutnog ($currentBuild) u csproj-u; telefoni ne bi prihvatili ažuriranje."
    }
    if ($Version) {
        $csprojText = [regex]::Replace($csprojText, '<ApplicationDisplayVersion>[^<]*</ApplicationDisplayVersion>',
            "<ApplicationDisplayVersion>$Version</ApplicationDisplayVersion>")
    }
    if ($Build) {
        $csprojText = [regex]::Replace($csprojText, '<ApplicationVersion>\d+</ApplicationVersion>',
            "<ApplicationVersion>$Build</ApplicationVersion>")
    }
    [IO.File]::WriteAllText($project, $csprojText, [Text.UTF8Encoding]::new($true))
    Write-Host "csproj: verzija $(if ($Version) { $Version } else { '(ista)' }), build $(if ($Build) { $Build } else { $currentBuild })" -ForegroundColor Cyan
}

# Password: from the DPAPI-protected file next to the key (only this Windows user can
# decrypt it, see create-signing-key.ps1 -GeneratePassword), otherwise asked for.
$passwordFile = Join-Path (Split-Path $KeystorePath) "keystore-password.dpapi"
$secure = if (Test-Path $passwordFile) {
    Get-Content $passwordFile | ConvertTo-SecureString
} else {
    Read-Host "Lozinka ključa" -AsSecureString
}
# The incremental Release build keeps the generated AndroidManifest, so a -Version or
# -Build and a switch between the Play and the company variant would be ignored:
# every release build starts clean.
$releaseIntermediate = [IO.Path]::GetFullPath((Join-Path $repo "ProMapCargo.Mobile/obj/device-release"))
if (-not $releaseIntermediate.StartsWith(([string]$repo + [IO.Path]::DirectorySeparatorChar), [StringComparison]::OrdinalIgnoreCase)) {
    throw "Release intermediate directory must be inside the repository."
}
Remove-Item -LiteralPath $releaseIntermediate -Recurse -Force -ErrorAction SilentlyContinue

$signingDirectory = Join-Path ([IO.Path]::GetTempPath()) ("promap-signing-" + [Guid]::NewGuid().ToString('N'))
$signingPasswordFile = Join-Path $signingDirectory 'password.txt'
$signingKeyPasswordFile = Join-Path $signingDirectory 'key-password.txt'
try {
    New-Item -ItemType Directory -Path $signingDirectory | Out-Null
    $acl = [System.Security.AccessControl.DirectorySecurity]::new()
    $acl.SetAccessRuleProtection($true, $false)
    $sid = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
    $acl.AddAccessRule([System.Security.AccessControl.FileSystemAccessRule]::new(
        $sid, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
    Set-Acl -LiteralPath $signingDirectory -AclObject $acl
    [IO.File]::WriteAllText($signingPasswordFile,
        [System.Net.NetworkCredential]::new("", $secure).Password, [Text.UTF8Encoding]::new($false))
    # apksigner consumes successive lines when both passwords name the same file.
    # Separate files also work with jarsigner for AAB packages.
    Copy-Item -LiteralPath $signingPasswordFile -Destination $signingKeyPasswordFile
    $arguments = @("publish", $project, "-f", "net10.0-android", "-c", "Release", "-nologo", "-v", "q",
        "-m:1", "-nr:false", "-p:UseSharedCompilation=false", "-p:PromapDeviceRelease=true",
        "-p:AndroidPackageFormat=$(if ($Aab) { 'aab' } else { 'apk' })", "-p:PromapKeystore=$KeystorePath",
        "-p:AndroidSigningStorePass=file:$signingPasswordFile", "-p:AndroidSigningKeyPass=file:$signingKeyPasswordFile", "-o", $output)
    if ($Version) { $arguments += "-p:ApplicationDisplayVersion=$Version" }
    if ($Build) { $arguments += "-p:ApplicationVersion=$Build" }
    if ($PlayStore) { $arguments += "-p:PlayStore=true" }
    # The app's default server: the public HTTPS address (Play, VPS); without it the office LAN.
    if ($ServerUrl) { $arguments += "-p:DefaultApiBaseUrl=$ServerUrl" }
    dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "Build nije uspeo." }
}
finally {
    Remove-Item -LiteralPath $signingPasswordFile -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $signingKeyPasswordFile -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $signingDirectory -Force -ErrorAction SilentlyContinue
}

$apk = Get-ChildItem $output -Filter "*-Signed.$(if ($Aab) { 'aab' } else { 'apk' })" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
Write-Host "Potpisan paket: $($apk.FullName)" -ForegroundColor Green

if ($Publish -and -not $Aab) {
    [xml]$csproj = Get-Content $project
    $versionName = if ($Version) { $Version } else { @($csproj.Project.PropertyGroup.ApplicationDisplayVersion | Where-Object { $_ })[0] }
    $versionCode = if ($Build) { $Build } else { [int]@($csproj.Project.PropertyGroup.ApplicationVersion | Where-Object { $_ })[0] }
    $releases = Join-Path $repo "app-releases"
    New-Item -ItemType Directory -Force $releases | Out-Null
    Copy-Item $apk.FullName (Join-Path $releases "promap-cargo.apk") -Force
    [ordered]@{
        versionCode = $versionCode
        versionName = $versionName
        notes = $Notes
        publishedAt = (Get-Date).ToUniversalTime().ToString("o")
    } | ConvertTo-Json | Set-Content (Join-Path $releases "version.json") -Encoding utf8
    Write-Host "Objavljeno na serveru: verzija $versionName (build $versionCode) u $releases" -ForegroundColor Green
}

if ($Deploy) {
    # The version written into the csproj above goes into git with the release (deploy-vps.ps1
    # publishes committed code only).
    if (git -C $repo status --porcelain -- $project) {
        $label = "Release $(if ($Version) { $Version } else { 'app' }) build $(if ($Build) { $Build } else { '' })".Trim()
        git -C $repo add -- $project
        git -C $repo commit -q -m $label -m "Version written by build-release.ps1." -- $project
        if ($LASTEXITCODE -ne 0) { throw "Commit verzije u csproj-u nije uspeo." }
    }
    $deployArgs = @{}
    if ($Publish -and -not $Aab) {
        $deployArgs.Apk = Join-Path $repo "app-releases/promap-cargo.apk"
        $deployArgs.VersionJson = Join-Path $repo "app-releases/version.json"
    }
    & (Join-Path $PSScriptRoot "deploy-vps.ps1") @deployArgs
}

if ($Install -and -not $Aab) {
    $adb = "C:/Program Files (x86)/Android/android-sdk/platform-tools/adb.exe"
    $target = if ($Device) { @("-s", $Device) } else { @() }
    & $adb @target install -r --no-incremental $apk.FullName
    if ($LASTEXITCODE -ne 0) {
        Write-Host ""
        Write-Host "Instalacija nije uspela. Ako piše INSTALL_FAILED_UPDATE_INCOMPATIBLE, na uređaju je" -ForegroundColor Yellow
        Write-Host "verzija potpisana drugim (debug) ključem: deinstalirajte je jednom, pa ponovite." -ForegroundColor Yellow
        Write-Host "Pažnja: deinstalacija briše preuzete mape i pakete na uređaju." -ForegroundColor Yellow
        throw "Instalacija APK-a nije uspela; postojeća aplikacija nije obrisana."
    }
}
