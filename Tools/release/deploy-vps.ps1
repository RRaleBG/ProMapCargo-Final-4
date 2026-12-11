<#
  Puts the current release live on the VPS: server code (the pushed commit) and, optionally,
  the new Android APK for the in-app updater.

  pwsh Tools/release/deploy-vps.ps1                         # server only (HEAD, must be pushed)
  pwsh Tools/release/deploy-vps.ps1 -Apk <file> -VersionJson <file>
  pwsh Tools/release/build-release.ps1 -Build 34 -Deploy -Notes "..."   # APK + server in one step
  pwsh Tools/release/deploy-vps.ps1 -Check                  # only tests the SSH access and the VPS

  The VPS address and access never go in git: %USERPROFILE%\.promap\vps.json
    {
      "host": "203.0.113.10",            // or a DNS name
      "user": "deploy",                  // member of the docker group
      "port": 22,
      "key": "C:\\Users\\...\\.ssh\\promap_vps_ed25519",
      "path": "/opt/promapcargo",        // git clone of this repository on the VPS
      "publicUrl": "https://promapcargo.rs"
    }
  On the VPS, next to docker-compose.yml: .env with POSTGRES_PASSWORD, MOBILE_AUTH_SIGNING_KEY,
  PUBLIC_ORIGIN (see docker-compose.prod.yml). The large data (osm/, wwwroot/maps,
  wwwroot/offline-bundles, the database) is copied once by hand and is never touched here.

  What happens on the VPS:
    1. backup of the company data (the routing graph rows are left out, as in scripts/backup-db.ps1);
    2. git checkout of the released commit, docker compose (prod) rebuilds and restarts only the API;
    3. /health must answer within 4 minutes, otherwise the previous commit is put back and rebuilt;
    4. the APK is uploaded first and version.json last, so phones never see a version without its file.
#>
param(
    [string]$Apk,
    [string]$VersionJson,
    [string]$Commit,
    [string]$ConfigPath = (Join-Path $env:USERPROFILE ".promap\vps.json"),
    [switch]$Check
)

$ErrorActionPreference = "Stop"
$repo = Resolve-Path (Join-Path $PSScriptRoot "..\..")

if (-not (Test-Path $ConfigPath)) {
    throw "Nema $ConfigPath. Napravite ga po uputstvu na vrhu skripte (host, user, key, path, publicUrl)."
}
$vps = Get-Content $ConfigPath -Raw | ConvertFrom-Json
foreach ($name in "host", "user", "key", "path") {
    if (-not $vps.$name) { throw "U $ConfigPath nedostaje '$name'." }
}
if (-not (Test-Path $vps.key)) { throw "SSH ključ $($vps.key) ne postoji." }
foreach ($tool in "ssh", "scp", "git") {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool nije instaliran (Windows: OpenSSH Client)." }
}

$port = if ($vps.port) { [string]$vps.port } else { "22" }
$target = "$($vps.user)@$($vps.host)"
$sshArgs = @("-i", $vps.key, "-p", $port, "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=accept-new")
$scpArgs = @("-i", $vps.key, "-P", $port, "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=accept-new")

function Invoke-Remote([string]$script) {
    # Bash reads the script from stdin; LF line ends, whatever this file was saved with.
    ($script -replace "`r`n", "`n") | ssh @sshArgs $target "bash -se"
    if ($LASTEXITCODE -ne 0) { throw "Komanda na VPS-u nije uspela (izlaz $LASTEXITCODE)." }
}

$path = $vps.path
$compose = "bash deploy/compose.sh"

if ($Check) {
    Invoke-Remote @"
set -e
cd '$path'
test -f .env || { echo 'Nema .env na VPS-u (POSTGRES_PASSWORD, MOBILE_AUTH_SIGNING_KEY, PUBLIC_ORIGIN).'; exit 3; }
echo "Repo: `$(git rev-parse --short HEAD)  `$(git log -1 --format=%s)"
$compose ps --format 'table {{.Name}}\t{{.Status}}'
curl -fsS http://127.0.0.1:8080/health && echo
"@
    Write-Host "VPS je dostupan." -ForegroundColor Green
    return
}

# The VPS fetches the code from git: only a pushed commit can go live.
if (-not $Commit) { $Commit = (git -C $repo rev-parse HEAD).Trim() }
git -C $repo fetch --quiet origin
$pushed = git -C $repo branch -r --contains $Commit
if (-not $pushed) {
    throw "Commit $($Commit.Substring(0, 8)) nije na GitHub-u. Prvo: git push (VPS preuzima kod sa origin-a)."
}
if (git -C $repo status --porcelain --untracked-files=no) {
    Write-Host "Napomena: ima necommit-ovanih izmena; na VPS ide samo commit $($Commit.Substring(0, 8))." -ForegroundColor Yellow
}

Write-Host "Server: $($Commit.Substring(0, 8)) -> $target`:$path" -ForegroundColor Cyan
Invoke-Remote @"
set -euo pipefail
cd '$path'
test -f .env || { echo 'Nema .env na VPS-u (POSTGRES_PASSWORD, MOBILE_AUTH_SIGNING_KEY, PUBLIC_ORIGIN).'; exit 3; }
previous=`$(git rev-parse HEAD)

# 1. Backup of the company data before the new version migrates the database.
mkdir -p backups
stamp=`$(date +%Y%m%d-%H%M)
if docker ps --format '{{.Names}}' | grep -qx promap-postgres; then
  docker exec promap-postgres pg_dump -U promap -d promapcargo -Fc \
    --exclude-table-data=osm_nodes --exclude-table-data=osm_ways --exclude-table-data=osm_way_nodes \
    --exclude-table-data=road_edges --exclude-table-data=turn_restrictions \
    --exclude-table-data=compiled_turn_restrictions --exclude-table-data='routing_*' \
    -f /tmp/predeploy.dump
  docker cp promap-postgres:/tmp/predeploy.dump "backups/predeploy-`$stamp.dump"
  docker exec promap-postgres rm -f /tmp/predeploy.dump
  ls -1t backups/predeploy-*.dump | tail -n +11 | xargs -r rm -f
  echo "Backup: backups/predeploy-`$stamp.dump"
fi

# 2. The released code; the API image is rebuilt, the other services only start if they are not running yet.
git fetch --quiet --tags origin
git checkout --quiet --force '$Commit'
$compose up -d --build

# 3. Live check; on failure the previous version goes back.
healthy() {
  for i in `$(seq 1 48); do
    curl -fsS -o /dev/null http://127.0.0.1:8080/health && return 0
    sleep 5
  done
  return 1
}
if healthy; then
  echo "Server je live: `$(git log -1 --format='%h %s')"
else
  echo 'Nova verzija nije prošla /health; vraćam prethodnu.' >&2
  $compose logs --tail 60 api >&2 || true
  git checkout --quiet --force "`$previous"
  $compose up -d --build
  healthy && echo "Vraćena prethodna verzija `$(git rev-parse --short HEAD)." >&2
  exit 4
fi
docker image prune -f >/dev/null
"@

# 4. The phone app: the APK first, version.json last (phones read version.json).
if ($Apk) {
    if (-not (Test-Path $Apk)) { throw "APK $Apk ne postoji." }
    if (-not $VersionJson -or -not (Test-Path $VersionJson)) { throw "Uz -Apk treba i -VersionJson." }
    Write-Host "Aplikacija: $(Split-Path $Apk -Leaf) -> VPS" -ForegroundColor Cyan
    Invoke-Remote "mkdir -p '$path/app-releases'"
    scp @scpArgs $Apk "${target}:$path/app-releases/promap-cargo.apk.upload"
    if ($LASTEXITCODE -ne 0) { throw "Slanje APK-a nije uspelo." }
    scp @scpArgs $VersionJson "${target}:$path/app-releases/version.json.upload"
    if ($LASTEXITCODE -ne 0) { throw "Slanje version.json nije uspelo." }
    Invoke-Remote @"
set -e
cd '$path/app-releases'
mv -f promap-cargo.apk.upload promap-cargo.apk
mv -f version.json.upload version.json
"@
}

if ($vps.publicUrl) {
    try {
        $response = Invoke-WebRequest -Uri ($vps.publicUrl.TrimEnd('/') + "/health") -TimeoutSec 20 -UseBasicParsing
        Write-Host "Javna adresa $($vps.publicUrl): HTTP $($response.StatusCode)" -ForegroundColor Green
    }
    catch {
        Write-Host "Server radi na VPS-u, ali $($vps.publicUrl) se ne otvara spolja: $($_.Exception.Message)" -ForegroundColor Yellow
        Write-Host "Proverite DNS, firewall (80/443) i reverse proxy (HTTPS)." -ForegroundColor Yellow
    }
}

Write-Host "Release je live." -ForegroundColor Green
