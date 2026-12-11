<#
  Copies the data that is not in git from this PC to the VPS (docs/vps.md, step 3).
  Uses the same access as Tools/release/deploy-vps.ps1 (%USERPROFILE%\.promap\vps.json).

  pwsh scripts/vps-sync-data.ps1                 # files: maps, offline packages, OSRM, app release
  pwsh scripts/vps-sync-data.ps1 -Database       # also the whole database (with the routing graph), once
  pwsh scripts/vps-sync-data.ps1 -Uploads        # also the uploaded files (photos, PDF, videos)
  pwsh scripts/vps-sync-data.ps1 -WhatIf         # only lists what would be sent

  Files: only missing or changed ones (size) are sent, so an interrupted copy just continues.
  ~33 GB maps + ~6 GB packages + ~2.5 GB OSRM: hours on a home upload; run it in your own terminal.

  -Database: pg_dump of the local "promapcargo" (read only here), restore on the VPS into an EMPTY
  database (the script refuses if the VPS database already has accounts). The API on the VPS
  is stopped during the restore. Nothing on this PC is changed or deleted.
#>
param(
    [switch]$Database,
    [switch]$Uploads,
    [switch]$WhatIf,
    [string]$ConfigPath = (Join-Path $env:USERPROFILE ".promap\vps.json")
)

$ErrorActionPreference = "Stop"
$repo = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if (-not (Test-Path $ConfigPath)) { throw "Nema $ConfigPath (vidi Tools/release/deploy-vps.ps1)." }
$vps = Get-Content $ConfigPath -Raw | ConvertFrom-Json
$port = if ($vps.port) { [string]$vps.port } else { "22" }
$target = "$($vps.user)@$($vps.host)"
$sshArgs = @("-i", $vps.key, "-p", $port, "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=accept-new")
$scpArgs = @("-i", $vps.key, "-P", $port, "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=accept-new")
$path = $vps.path

function Invoke-Remote([string]$script) {
    $output = ($script -replace "`r`n", "`n") | ssh @sshArgs $target "bash -se"
    if ($LASTEXITCODE -ne 0) { throw "Komanda na VPS-u nije uspela (izlaz $LASTEXITCODE)." }
    $output
}

# What goes where (relative to the repository on both sides).
$sets = @(
    @{ Local = "wwwroot/maps"; Filter = "*" },
    @{ Local = "wwwroot/offline-bundles"; Filter = "*" },
    @{ Local = "osm"; Filter = "srbija-zapadni-balkan.osrm*" },
    @{ Local = "app-releases"; Filter = "*" }
)

# Sizes of the files already on the VPS: "relative/path<TAB>size".
$remote = @{}
$listing = Invoke-Remote "cd '$path' && find wwwroot/maps wwwroot/offline-bundles osm app-releases -type f -printf '%p\t%s\n' 2>/dev/null || true"
foreach ($line in $listing) {
    $parts = $line -split "`t"
    if ($parts.Count -eq 2) { $remote[$parts[0]] = [long]$parts[1] }
}

$queue = foreach ($set in $sets) {
    $dir = Join-Path $repo $set.Local
    if (-not (Test-Path $dir)) { continue }
    Get-ChildItem $dir -Recurse -File -Filter $set.Filter | ForEach-Object {
        $relative = [IO.Path]::GetRelativePath($repo, $_.FullName).Replace('\', '/')
        if (-not $remote.ContainsKey($relative) -or $remote[$relative] -ne $_.Length) {
            [pscustomobject]@{ File = $_; Relative = $relative }
        }
    }
}
$queue = @($queue)
$total = ($queue | Measure-Object { $_.File.Length } -Sum).Sum
Write-Host ("Za slanje: {0} fajlova, {1:N1} GB" -f $queue.Count, ($total / 1GB)) -ForegroundColor Cyan
if ($WhatIf) { $queue | ForEach-Object { "  $($_.Relative)  {0:N1} MB" -f ($_.File.Length / 1MB) }; return }

$done = 0L
foreach ($item in $queue) {
    $remoteDir = [IO.Path]::GetDirectoryName($item.Relative).Replace('\', '/')
    Invoke-Remote "mkdir -p '$path/$remoteDir'" | Out-Null
    Write-Host ("[{0,5:P0}] {1} ({2:N0} MB)" -f ($(if ($total) { $done / $total } else { 1 })), $item.Relative, ($item.File.Length / 1MB))
    # Uploaded under a temporary name: an interrupted file is never taken for a complete one.
    scp @scpArgs -q $item.File.FullName "${target}:$path/$($item.Relative).part"
    if ($LASTEXITCODE -ne 0) { throw "Slanje $($item.Relative) nije uspelo; pokrenite skriptu ponovo (nastavlja)." }
    Invoke-Remote "mv -f '$path/$($item.Relative).part' '$path/$($item.Relative)'" | Out-Null
    $done += $item.File.Length
}

if ($Uploads) {
    $volume = docker volume ls --format "{{.Name}}" | Where-Object { $_ -like "*_uploads" -and $_ -like "promap*" } | Select-Object -First 1
    if (-not $volume) { throw "Lokalni docker volume *_uploads nije pronađen." }
    $tar = Join-Path $env:TEMP "promap-uploads.tar.gz"
    docker run --rm -v "${volume}:/data:ro" -v "$($env:TEMP):/out" alpine tar -czf /out/promap-uploads.tar.gz -C /data .
    scp @scpArgs -q $tar "${target}:$path/backups/uploads-from-pc.tar.gz"
    Remove-Item $tar -Force
    Invoke-Remote @"
set -e
cd '$path'
project=`$(grep -E '^COMPOSE_PROJECT_NAME=' .env | cut -d= -f2); project=`${project:-promapcargo}
docker volume create "`${project}_uploads" >/dev/null
docker run --rm -v "`${project}_uploads:/data" -v "`$PWD/backups:/in:ro" alpine tar -xzf /in/uploads-from-pc.tar.gz -C /data
echo 'Uploads prebačeni.'
"@
}

if ($Database) {
    $compose = "bash deploy/compose.sh"
    # Refuse to overwrite a VPS database that is already in use.
    $users = Invoke-Remote @"
cd '$path'
$compose up -d postgres >/dev/null 2>&1
for i in `$(seq 1 30); do docker exec promap-postgres pg_isready -U promap -d promapcargo >/dev/null 2>&1 && break; sleep 2; done
docker exec promap-postgres psql -U promap -d promapcargo -tAc "select count(*) from information_schema.tables where table_name='AspNetUsers'" 2>/dev/null
"@
    if ([int]($users | Select-Object -Last 1) -gt 0) {
        $count = Invoke-Remote "docker exec promap-postgres psql -U promap -d promapcargo -tAc 'select count(*) from ""AspNetUsers""'"
        if ([int]($count | Select-Object -Last 1) -gt 0) {
            throw "Baza na VPS-u već ima naloge: ne prepisujem je. (Ako je to namerno, obrišite je ručno na VPS-u.)"
        }
    }

    $dump = Join-Path $env:TEMP "promapcargo-full.dump"
    Write-Host "pg_dump lokalne baze (sa grafom puteva; potraje)..." -ForegroundColor Cyan
    docker exec promap-postgres pg_dump -U promap -d promapcargo -Fc -Z 6 -f /tmp/promapcargo-full.dump
    if ($LASTEXITCODE -ne 0) { throw "pg_dump nije uspeo." }
    docker cp promap-postgres:/tmp/promapcargo-full.dump $dump | Out-Null
    docker exec promap-postgres rm -f /tmp/promapcargo-full.dump | Out-Null
    Write-Host ("Dump: {0:N1} GB, šaljem..." -f ((Get-Item $dump).Length / 1GB)) -ForegroundColor Cyan
    scp @scpArgs -q $dump "${target}:$path/backups/promapcargo-full.dump"
    if ($LASTEXITCODE -ne 0) { throw "Slanje dump-a nije uspelo." }
    Remove-Item $dump -Force

    Invoke-Remote @"
set -e
cd '$path'
$compose stop api >/dev/null 2>&1 || true
docker cp backups/promapcargo-full.dump promap-postgres:/tmp/restore.dump
docker exec promap-postgres pg_restore -U promap -d promapcargo --no-owner --clean --if-exists --jobs 4 /tmp/restore.dump || true
docker exec promap-postgres rm -f /tmp/restore.dump
docker exec promap-postgres psql -U promap -d promapcargo -tAc 'select count(*) from "AspNetUsers"' | sed 's/^/Nalozi na VPS-u: /'
"@
    Write-Host "Baza prebačena. Pokrenite: pwsh Tools/release/deploy-vps.ps1" -ForegroundColor Green
    Write-Host "Važno: nalozi iz razvoja (admin@admin.com, vozac@vozac.com...) imaju poznate lozinke: promenite ih ili ih deaktivirajte odmah posle prijave." -ForegroundColor Yellow
}

Write-Host "Gotovo." -ForegroundColor Green
