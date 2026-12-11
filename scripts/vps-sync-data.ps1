<#
  Sends the map and routing data from this PC to the VPS (docs/vps.md), after
  scripts/update-all.ps1 (or by itself). Only what changed is sent.

  pwsh scripts/vps-sync-data.ps1             # files + routing graph
  pwsh scripts/vps-sync-data.ps1 -WhatIf     # only lists what would be sent
  pwsh scripts/vps-sync-data.ps1 -SkipGraph  # only maps, offline packages, OSRM
  pwsh scripts/vps-sync-data.ps1 -SkipFiles  # only the routing graph

  Files (wwwroot/maps, wwwroot/offline-bundles, osm/<server>.osrm*): compared by size and time,
  sent with one scp per folder into data/<folder>/.incoming (the server blocks many quick SSH
  connections), then moved into place (data before its .sha256: phones check downloads
  against it). OSRM is restarted only when its files changed.

  Routing graph: the active PostGIS graph version of this PC (newest activated_at, the same rule
  the router uses). When the VPS has another one, only the rows of this version are exported
  (COPY binary), imported on the VPS in ONE transaction with a row-count check and activated
  there; on any error nothing changes. Then older versions are deleted on the VPS and the API is
  restarted (graph cache, place search). The local database is only read.

  Access: %USERPROFILE%\.promap\vps.json (Tools/release/deploy-vps.ps1).
#>
param(
    [switch]$SkipFiles,
    [switch]$SkipGraph,
    [switch]$WhatIf,
    # Send the graph even when the VPS has the same version (repairs a damaged one).
    [switch]$ForceGraph,
    [string]$ConfigPath = (Join-Path $env:USERPROFILE ".promap\vps.json"),
    [string]$LocalContainer = "promap-postgres"
)

$ErrorActionPreference = "Stop"
$repo = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if (-not (Test-Path $ConfigPath)) { throw "Nema $ConfigPath (vidi Tools/release/deploy-vps.ps1)." }
$vps = Get-Content $ConfigPath -Raw | ConvertFrom-Json
$port = if ($vps.port) { [string]$vps.port } else { "22" }
$target = "$($vps.user)@$($vps.host)"
$common = @("-i", $vps.key, "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=accept-new", "-o", "ConnectTimeout=20")
$sshArgs = $common + @("-p", $port)
$scpArgs = $common + @("-P", $port)
$path = $vps.path.TrimEnd('/')
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$serverName = (Get-Content (Join-Path $repo "Tools/OfflineBundleBuilder/regions.json") -Raw | ConvertFrom-Json -AsHashtable)["_server"].name

function Invoke-Remote([string]$command) {
    $output = ssh @sshArgs $target $command
    if ($LASTEXITCODE -ne 0) { $output | ForEach-Object { Write-Host "  $_" }; throw "Komanda na VPS-u nije uspela (izlaz $LASTEXITCODE)." }
    $output
}

# A bash script for the VPS: written as a file with LF ends and run with sudo (one connection).
function Invoke-RemoteScript([string]$name, [string]$body) {
    $file = Join-Path $env:TEMP "promap-$name-$stamp.sh"
    [IO.File]::WriteAllText($file, ($body -replace "`r`n", "`n"), [Text.UTF8Encoding]::new($false))
    try {
        scp @scpArgs -q $file "${target}:$path/incoming/$name-$stamp.sh"
        if ($LASTEXITCODE -ne 0) { throw "Slanje skripte nije uspelo." }
        Invoke-Remote "sudo bash '$path/incoming/$name-$stamp.sh'; rc=`$?; rm -f '$path/incoming/$name-$stamp.sh'; exit `$rc"
    }
    finally { Remove-Item $file -Force -ErrorAction SilentlyContinue }
}

$restartApi = $false

# ---------------------------------------------------------------- files
if (-not $SkipFiles) {
    $sets = @(
        @{ Name = "maps"; Local = Join-Path $repo "wwwroot/maps"; Filter = "*"; Exclude = @("pmtiles.exe") },
        @{ Name = "offline-bundles"; Local = Join-Path $repo "wwwroot/offline-bundles"; Filter = "*"; Exclude = @() },
        @{ Name = "osrm"; Local = Join-Path $repo "osm"; Filter = "$serverName.osrm*"; Exclude = @() }
    )
    # name<TAB>size<TAB>mtime (seconds) of every file on the VPS.
    $remote = @{}
    $listing = Invoke-Remote "cd '$path/data' && find maps offline-bundles osrm -maxdepth 1 -type f -printf '%p\t%s\t%T@\n'"
    foreach ($line in $listing) {
        $p = $line -split "`t"
        if ($p.Count -eq 3) { $remote[$p[0]] = @{ Size = [long]$p[1]; Time = [long][math]::Floor([double]::Parse($p[2], [Globalization.CultureInfo]::InvariantCulture)) } }
    }

    $changed = @{}
    foreach ($set in $sets) {
        if (-not (Test-Path $set.Local)) { continue }
        $files = Get-ChildItem $set.Local -File -Filter $set.Filter | Where-Object { $set.Exclude -notcontains $_.Name -and $_.Name -notlike "*.part" -and $_.Name -notlike "*.lock" }
        $changed[$set.Name] = @($files | Where-Object {
            $r = $remote["$($set.Name)/$($_.Name)"]
            $time = [DateTimeOffset]::new($_.LastWriteTimeUtc).ToUnixTimeSeconds()
            -not $r -or $r.Size -ne $_.Length -or [math]::Abs($r.Time - $time) -gt 2
        })
    }
    $all = @($changed.Values | ForEach-Object { $_ })
    $total = ($all | Measure-Object Length -Sum).Sum
    Write-Host ("Fajlovi za slanje: {0}, {1:N1} GB" -f $all.Count, ($total / 1GB)) -ForegroundColor Cyan
    foreach ($name in $changed.Keys) { $changed[$name] | ForEach-Object { Write-Host ("  {0}/{1}  {2:N0} MB" -f $name, $_.Name, ($_.Length / 1MB)) } }

    if (-not $WhatIf -and $all.Count -gt 0) {
        foreach ($name in $changed.Keys) {
            if ($changed[$name].Count -eq 0) { continue }
            Invoke-Remote "mkdir -p '$path/data/$name/.incoming'" | Out-Null
            # -p keeps the file times: the next run compares them.
            scp @scpArgs -q -p $changed[$name].FullName "${target}:$path/data/$name/.incoming/"
            if ($LASTEXITCODE -ne 0) { throw "Slanje u $name nije uspelo; pokrenite ponovo (šalje samo ono što fali)." }
        }
        $osrmChanged = $changed["osrm"].Count -gt 0
        Invoke-RemoteScript "files" @"
set -euo pipefail
cd '$path/data'
for d in maps offline-bundles osrm; do
  [ -d "`$d/.incoming" ] || continue
  # data first, checksums last (phones verify downloads against the .sha256)
  find "`$d/.incoming" -maxdepth 1 -type f ! -name '*.sha256' -exec mv -f {} "`$d/" \;
  find "`$d/.incoming" -maxdepth 1 -type f -name '*.sha256' -exec mv -f {} "`$d/" \;
  rmdir "`$d/.incoming"
done
if [ '$osrmChanged' = 'True' ]; then
  cd '$path' && docker compose --env-file compose.env --profile osrm restart osrm >/dev/null
  echo 'OSRM restartovan.'
fi
echo 'Fajlovi na mestu.'
"@
        $restartApi = $true
    }
}

# ---------------------------------------------------------------- routing graph
if (-not $SkipGraph) {
    $activeSql = "SELECT graph_version FROM routing_graph_versions WHERE status = 'ready' AND activated_at IS NOT NULL ORDER BY activated_at DESC LIMIT 1"
    $local = (docker exec $LocalContainer psql -U promap -d promapcargo -tAc $activeSql | Select-Object -First 1)
    if ($LASTEXITCODE -ne 0 -or -not $local) { throw "Lokalna baza ($LocalContainer) nema aktivnu verziju grafa." }
    $local = $local.Trim()
    $remoteVersion = ((Invoke-Remote "sudo docker exec promapcargo-postgres psql -U promap -d promapcargo -tAc `"$activeSql`"") | Select-Object -First 1)
    $remoteVersion = if ($remoteVersion) { $remoteVersion.Trim() } else { "" }
    Write-Host "Graf: lokalno $local, na VPS-u $(if ($remoteVersion) { $remoteVersion } else { 'nema' })" -ForegroundColor Cyan

    if (($local -ne $remoteVersion -or $ForceGraph) -and -not $WhatIf) {
        # Tables the router reads (osm_nodes/osm_way_nodes are only the importer's staging).
        $tables = "road_edges", "osm_ways", "turn_restrictions", "compiled_turn_restrictions", "routing_cells",
            "routing_boundaries", "routing_cell_adjacency", "routing_edge_cells", "routing_node_cells", "routing_overlay_edges"
        $dir = "/tmp/promap-graph-$local"
        $export = "rm -rf $dir && mkdir -p $dir && chmod 777 $dir"
        foreach ($t in $tables) { $export += " && psql -U promap -d promapcargo -qc ""COPY (SELECT * FROM $t WHERE graph_version = $local) TO '$dir/$t.bin' (FORMAT binary)""" }
        $export += " && psql -U promap -d promapcargo -qc ""COPY (SELECT * FROM routing_graph_versions WHERE graph_version = $local) TO '$dir/routing_graph_versions.bin' (FORMAT binary)"""
        $counts = "SELECT " + (($tables | ForEach-Object { "(SELECT count(*) FROM $_ WHERE graph_version = $local)" }) -join " || ',' || ")
        $export += " && psql -U promap -d promapcargo -tAc ""$counts"" > $dir/counts.txt && tar -czf /tmp/promap-graph-$local.tgz -C $dir . && rm -rf $dir"
        Write-Host "Izvoz grafa $local (samo čitanje lokalne baze)..." -ForegroundColor Cyan
        docker exec $LocalContainer sh -c $export
        if ($LASTEXITCODE -ne 0) { throw "Izvoz grafa nije uspeo." }
        $tgz = Join-Path $env:TEMP "promap-graph-$local.tgz"
        docker cp "${LocalContainer}:/tmp/promap-graph-$local.tgz" $tgz | Out-Null
        docker exec $LocalContainer rm -f "/tmp/promap-graph-$local.tgz" | Out-Null
        Write-Host ("Šaljem graf ({0:N0} MB)..." -f ((Get-Item $tgz).Length / 1MB)) -ForegroundColor Cyan
        scp @scpArgs -q $tgz "${target}:$path/incoming/"
        if ($LASTEXITCODE -ne 0) { throw "Slanje grafa nije uspelo." }
        Remove-Item $tgz -Force

        $copyIn = ($tables | ForEach-Object { "DELETE FROM $_ WHERE graph_version = $local;`nCOPY $_ FROM '/tmp/g/$_.bin' (FORMAT binary);" }) -join "`n"
        $deleteOld = ($tables + "osm_way_nodes", "osm_nodes" | ForEach-Object { "DELETE FROM $_ WHERE graph_version <> $local;" }) -join "`n"
        Invoke-RemoteScript "graph" @"
set -euo pipefail
C=promapcargo-postgres
psql() { docker exec -i `$C psql -U promap -d promapcargo -v ON_ERROR_STOP=1 "`$@"; }
docker exec `$C rm -rf /tmp/g && docker exec `$C mkdir -p /tmp/g
docker cp '$path/incoming/promap-graph-$local.tgz' `$C:/tmp/g.tgz
docker exec `$C sh -c 'tar -xzf /tmp/g.tgz -C /tmp/g && rm -f /tmp/g.tgz'
expected=`$(docker exec `$C cat /tmp/g/counts.txt)
echo "Uvoz grafa $local (jedna transakcija)..."
psql -q <<SQL
BEGIN;
DELETE FROM routing_graph_versions WHERE graph_version = $local;
COPY routing_graph_versions FROM '/tmp/g/routing_graph_versions.bin' (FORMAT binary);
UPDATE routing_graph_versions SET activated_at = NULL WHERE graph_version = $local;
$copyIn
DO \`$\`$ BEGIN
  IF ($counts) <> '`$expected' THEN RAISE EXCEPTION 'broj redova se ne slaže'; END IF;
END \`$\`$;
UPDATE routing_graph_versions SET status = 'ready', activated_at = now() WHERE graph_version = $local;
COMMIT;
SQL
docker exec `$C rm -rf /tmp/g
rm -f '$path/incoming/promap-graph-$local.tgz'
echo "Graf $local aktivan; brišem stare verzije..."
psql -q <<SQL
BEGIN;
$deleteOld
DELETE FROM routing_graph_versions WHERE graph_version <> $local;
COMMIT;
SQL
psql -qc 'VACUUM ANALYZE road_edges' -c 'VACUUM ANALYZE osm_ways' -c 'VACUUM ANALYZE turn_restrictions'
echo 'Graf gotov.'
"@
        $restartApi = $true
    }
}

# ---------------------------------------------------------------- API: reload graph cache and place search
if ($restartApi -and -not $WhatIf) {
    Invoke-Remote "sudo systemctl restart promapcargo; for i in `$(seq 1 48); do curl -fs -o /dev/null http://127.0.0.1:5090/health && { echo 'API radi.'; exit 0; }; sleep 5; done; echo 'API ne odgovara posle restarta.'; exit 4"
    if ($vps.publicUrl) {
        $r = Invoke-WebRequest ($vps.publicUrl.TrimEnd('/') + "/health") -UseBasicParsing -TimeoutSec 20
        Write-Host "Javna adresa: HTTP $($r.StatusCode)" -ForegroundColor Green
    }
}
Write-Host "Podaci na VPS-u su ažurni." -ForegroundColor Green
