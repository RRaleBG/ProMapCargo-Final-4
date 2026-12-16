<#
  Puts the current release live on the VPS: the web/API (built on this PC) and, optionally,
  the new Android APK for the in-app updater.

  pwsh Tools/release/deploy-vps.ps1                         # web/API only (committed HEAD)
  pwsh Tools/release/deploy-vps.ps1 -Apk <file> -VersionJson <file>
  pwsh Tools/release/build-release.ps1 -Build 35 -Deploy -Notes "..."   # APK + web/API in one step
  pwsh Tools/release/deploy-vps.ps1 -Check                  # only tests the access and the live server
  pwsh Tools/release/deploy-vps.ps1 -Rollback               # puts the previous web/API version back

  Layout on the VPS (docs/vps.md):
    /var/www/promapcargo/publish        the API (systemd service promapcargo.service, 127.0.0.1:5090)
    /var/www/promapcargo/publish.prev   the version before the last release (for -Rollback)
    /var/www/promapcargo/data/...       maps, offline packages, app-releases, uploads, keys, OSRM:
                                        never touched by a release (linked into publish/)
    /var/www/promapcargo/docker-compose.yml + compose.env   PostgreSQL and OSRM (docker)
    nginx + Let's Encrypt in front (https://promapcargo.rajcicrados.rs)

  Access never goes in git: %USERPROFILE%\.promap\vps.json
    { "host": "45.159.230.132", "user": "vpsadmin", "port": 2222,
      "key": "C:\\Users\\...\\.ssh\\id_ed25519", "path": "/var/www/promapcargo",
      "publicUrl": "https://promapcargo.rajcicrados.rs" }
  The user needs sudo without a password.

  What happens:
    on this PC  1. the commit must be clean (only committed code goes live); minified JS/CSS;
                2. dotnet publish for linux-x64 (the server has the .NET 10 runtime);
                3. one upload (one SSH connection: the server blocks many quick ones);
    on the VPS  4. backup of the company data (graph rows left out);
                5. new version beside the old one, data links set, swap, service restart;
                6. /health within 4 min, otherwise the previous version goes back by itself;
                7. APK first, version.json last (phones read version.json).
#>
param(
    [string]$Apk,
    [string]$VersionJson,
    [string]$ConfigPath = (Join-Path $env:USERPROFILE ".promap\vps.json"),
    [switch]$Check,
    [switch]$Rollback,
    # Only the APK (no web/API build), e.g. a phone-only release.
    [switch]$ApkOnly,
    # Let uncommitted changes of tracked files go live (not recommended).
    [switch]$AllowDirty,
    # Do not push the released commit to GitHub afterwards.
    [switch]$NoPush
)

$ErrorActionPreference = "Stop"
$repo = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path

if (-not (Test-Path $ConfigPath)) {
    throw "Nema $ConfigPath. Napravite ga po uputstvu na vrhu skripte (host, user, port, key, path, publicUrl)."
}
$vps = Get-Content $ConfigPath -Raw | ConvertFrom-Json
foreach ($name in "host", "user", "key", "path") {
    if (-not $vps.$name) { throw "U $ConfigPath nedostaje '$name'." }
}
if (-not (Test-Path $vps.key)) { throw "SSH ključ $($vps.key) ne postoji." }
foreach ($tool in "ssh", "scp", "tar", "dotnet") {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool nije instaliran." }
}

$port = if ($vps.port) { [string]$vps.port } else { "22" }
$target = "$($vps.user)@$($vps.host)"
$common = @("-i", $vps.key, "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=accept-new", "-o", "ConnectTimeout=20")
$sshArgs = $common + @("-p", $port)
$scpArgs = $common + @("-P", $port)
$path = $vps.path.TrimEnd('/')
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"

function Invoke-Remote([string]$command) {
    ssh @sshArgs $target $command
    if ($LASTEXITCODE -ne 0) { throw "Komanda na VPS-u nije uspela (izlaz $LASTEXITCODE)." }
}

function Test-PublicUrl {
    if (-not $vps.publicUrl) { return }
    try {
        $response = Invoke-WebRequest -Uri ($vps.publicUrl.TrimEnd('/') + "/health") -TimeoutSec 20 -UseBasicParsing
        Write-Host "Javna adresa $($vps.publicUrl): HTTP $($response.StatusCode) $($response.Content)" -ForegroundColor Green
    }
    catch {
        Write-Host "Server radi na VPS-u, ali $($vps.publicUrl) se ne otvara spolja: $($_.Exception.Message)" -ForegroundColor Yellow
    }
}

if ($Check) {
    Invoke-Remote "systemctl is-active promapcargo; cat '$path/publish/release.txt' 2>/dev/null; curl -fsS http://127.0.0.1:5090/health; echo; sudo docker ps --filter name=promapcargo --format '{{.Names}} {{.Status}}'; df -h '$path' | tail -n 1; free -m | sed -n 2p"
    Test-PublicUrl
    return
}

if ($Rollback) {
    Write-Host "Vraćam prethodnu verziju web/API-ja..." -ForegroundColor Cyan
    Invoke-Remote "set -e; cd '$path'; test -d publish.prev || { echo 'Nema publish.prev.'; exit 3; }; sudo mv publish publish.rollback-$stamp; sudo mv publish.prev publish; sudo systemctl restart promapcargo; for i in `$(seq 1 48); do curl -fsS -o /dev/null http://127.0.0.1:5090/health && { echo 'Vraćeno:'; cat publish/release.txt 2>/dev/null; exit 0; }; sleep 5; done; echo 'Ni prethodna verzija ne prolazi /health.'; exit 4"
    Test-PublicUrl
    return
}

if ($Apk -and (-not $VersionJson -or -not (Test-Path $VersionJson))) { throw "Uz -Apk treba i -VersionJson." }
if ($Apk -and -not (Test-Path $Apk)) { throw "APK $Apk ne postoji." }
if ($ApkOnly -and -not $Apk) { throw "-ApkOnly traži -Apk i -VersionJson." }

$work = Join-Path $env:TEMP "promap-release-$stamp"
$upload = Join-Path $work "upload"
New-Item -ItemType Directory -Force $upload | Out-Null

try {
    $commit = (git -C $repo rev-parse HEAD).Trim()
    $subject = (git -C $repo log -1 --format=%s).Trim()

    if (-not $ApkOnly) {
        # 1. Only committed code goes live, so every release can be found in git.
        $dirty = git -C $repo status --porcelain --untracked-files=no
        if ($dirty -and -not $AllowDirty) {
            $dirty | Select-Object -First 15 | ForEach-Object { Write-Host "  $_" -ForegroundColor Yellow }
            throw "Ima necommit-ovanih izmena. Prvo commit (ili -AllowDirty)."
        }
        if (Get-Command node -ErrorAction SilentlyContinue) {
            Write-Host "Smanjeni JS/CSS (assets:min)..." -ForegroundColor Cyan
            Push-Location $repo
            try { node scripts/minify-assets.mjs | Out-Null; if ($LASTEXITCODE -ne 0) { throw "assets:min nije uspeo." } }
            finally { Pop-Location }
        } else {
            Write-Host "Node nije instaliran: idu originalni JS/CSS (rade, samo su veći)." -ForegroundColor Yellow
        }

        # 2. Build for the server.
        $publish = Join-Path $work "publish"
        Write-Host "dotnet publish (linux-x64)..." -ForegroundColor Cyan
        dotnet publish (Join-Path $repo "ProMapCargo.Api.csproj") -c Release -r linux-x64 --self-contained false -o $publish -nologo -v q
        if ($LASTEXITCODE -ne 0) { throw "Build nije uspeo; ništa nije poslato." }
        # Data lives on the server (data/), never in a release.
        foreach ($dir in "wwwroot/maps", "wwwroot/offline-bundles", "wwwroot/uploads", "app-releases", "App_Data") {
            $full = Join-Path $publish $dir
            if (Test-Path $full) { Remove-Item $full -Recurse -Force }
        }
        "$commit $subject`nbuilt $(Get-Date -Format o) on $env:COMPUTERNAME" | Set-Content (Join-Path $publish "release.txt") -Encoding utf8
        tar -czf (Join-Path $upload "publish.tar.gz") -C $publish .
        if ($LASTEXITCODE -ne 0) { throw "Pakovanje nije uspelo." }
        Write-Host ("Paket: {0:N0} MB" -f ((Get-Item (Join-Path $upload "publish.tar.gz")).Length / 1MB)) -ForegroundColor Cyan
    }

    if ($Apk) {
        Copy-Item $Apk (Join-Path $upload "promap-cargo.apk")
        Copy-Item $VersionJson (Join-Path $upload "version.json")
    }

    # The steps on the server; LF line ends, whatever this file is saved with.
    $remote = @'
#!/usr/bin/env bash
set -euo pipefail
B="__PATH__"
R="$B/incoming/__STAMP__"
cd "$B"
healthy() {
  for i in $(seq 1 48); do
    curl -fs -o /dev/null http://127.0.0.1:5090/health && return 0
    sleep 5
  done
  return 1
}

if [ -f "$R/publish.tar.gz" ]; then
  # Backup of the company data before the new version migrates the database.
  mkdir -p backups
  if docker ps --format '{{.Names}}' | grep -qx promapcargo-postgres; then
    docker exec promapcargo-postgres pg_dump -U promap -d promapcargo -Fc \
      --exclude-table-data=osm_nodes --exclude-table-data=osm_ways --exclude-table-data=osm_way_nodes \
      --exclude-table-data=road_edges --exclude-table-data=turn_restrictions \
      --exclude-table-data=compiled_turn_restrictions --exclude-table-data='routing_*' \
      -f /tmp/predeploy.dump
    docker cp promapcargo-postgres:/tmp/predeploy.dump "backups/predeploy-__STAMP__.dump"
    docker exec promapcargo-postgres rm -f /tmp/predeploy.dump
    ls -1t backups/predeploy-*.dump | tail -n +11 | xargs -r rm -f
    echo "Backup: backups/predeploy-__STAMP__.dump"
  fi

  # The new version beside the running one, with the server's data linked in.
  rm -rf publish.new && mkdir publish.new
  tar -xzf "$R/publish.tar.gz" -C publish.new
  ln -sfn "$B/data/maps" publish.new/wwwroot/maps
  ln -sfn "$B/data/offline-bundles" publish.new/wwwroot/offline-bundles
  ln -sfn "$B/data/app-releases" publish.new/app-releases
  if [ -d publish/App_Data ]; then cp -a publish/App_Data publish.new/; else mkdir -p publish.new/App_Data; fi
  chown -R root:root publish.new
  chown -R promapcargo:promapcargo publish.new/App_Data

  rm -rf publish.prev
  mv publish publish.prev
  mv publish.new publish
  systemctl restart promapcargo
  if healthy; then
    echo "Web/API je live: $(head -n 1 publish/release.txt)"
  else
    echo 'Nova verzija nije prošla /health; vraćam prethodnu.' >&2
    journalctl -u promapcargo --since '-6 min' --no-pager -o cat | tail -n 40 >&2 || true
    rm -rf "publish.failed-__STAMP__"
    mv publish "publish.failed-__STAMP__"
    mv publish.prev publish
    systemctl restart promapcargo
    healthy && echo "Vraćena prethodna verzija: $(head -n 1 publish/release.txt)" >&2
    exit 4
  fi
fi

# The phone app: APK first, version.json last (phones never see a version without its file).
if [ -f "$R/promap-cargo.apk" ]; then
  install -m 644 "$R/promap-cargo.apk" data/app-releases/promap-cargo.apk.upload
  mv -f data/app-releases/promap-cargo.apk.upload data/app-releases/promap-cargo.apk
  install -m 644 "$R/version.json" data/app-releases/version.json.upload
  mv -f data/app-releases/version.json.upload data/app-releases/version.json
  echo "Aplikacija objavljena: $(tr -d '\n' < data/app-releases/version.json | head -c 160)"
fi
rm -rf "$R"
'@
    $remote = $remote.Replace("__PATH__", $path).Replace("__STAMP__", $stamp) -replace "`r`n", "`n"
    [IO.File]::WriteAllText((Join-Path $upload "deploy.sh"), $remote, [Text.UTF8Encoding]::new($false))

    # 3. One connection for the files, one for the steps.
    Write-Host "Šaljem na VPS ($target)..." -ForegroundColor Cyan
    Invoke-Remote "mkdir -p '$path/incoming/$stamp'"
    scp @scpArgs -q (Get-ChildItem $upload -File).FullName "${target}:$path/incoming/$stamp/"
    if ($LASTEXITCODE -ne 0) { throw "Slanje nije uspelo; na serveru se ništa nije promenilo." }
    Invoke-Remote "sudo bash '$path/incoming/$stamp/deploy.sh'"

    Test-PublicUrl
    Write-Host "Release je live." -ForegroundColor Green
    # GitHub keeps the record of what went live (the server does not read it).
    if (-not $NoPush -and -not $ApkOnly) {
        git -C $repo push --quiet origin HEAD 2>&1 | Out-Host
        if ($LASTEXITCODE -eq 0) { Write-Host "Commit $($commit.Substring(0, 8)) je na GitHub-u." -ForegroundColor Green }
        else { Write-Host "git push nije uspeo (release je ipak live): pokrenite git push ručno." -ForegroundColor Yellow }
    }
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
