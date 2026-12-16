<#
  Daily backup of the ProMap Cargo database (company data: accounts, vehicles, drivers, orders,
  trips, costs, documents, messages, positions, audit). The routing graph (osm_*, road_edges,
  turn restrictions, routing_*: ~25 GB) is left out: it is rebuilt from the OSM extracts with
  scripts/build-server-graph.ps1 -Import. Its tables (schema) are in the dump, their rows are not.

  pwsh scripts/backup-db.ps1                  # one backup now
  pwsh scripts/backup-db.ps1 -Register        # also every day at 02:30 (Windows Task Scheduler)

  Backups: %USERPROFILE%\promap-backups\db\promapcargo-YYYYMMDD-HHMM.dump, kept 14 days.
  Uploaded files (photos, PDF, videos) are in the Docker volume "uploads": copied next to it.

  Restore (into the running container, after stopping the API):
    docker compose stop api
    docker cp <file>.dump promap-postgres:/tmp/restore.dump
    docker exec promap-postgres pg_restore -U promap -d promapcargo --clean --if-exists --no-owner /tmp/restore.dump
    docker compose start api
  then rebuild the graph if it was lost: pwsh scripts/build-server-graph.ps1 -Import
#>
param(
    [int]$KeepDays = 14,
    [string]$Folder = (Join-Path $env:USERPROFILE "promap-backups\db"),
    [switch]$Register
)

$ErrorActionPreference = "Stop"
$stamp = Get-Date -Format "yyyyMMdd-HHmm"
New-Item -ItemType Directory -Force -Path $Folder | Out-Null

$graphTables = @("osm_nodes", "osm_ways", "osm_way_nodes", "road_edges", "turn_restrictions", "compiled_turn_restrictions", "routing_*")
$exclude = $graphTables | ForEach-Object { "--exclude-table-data=$_" }

$target = Join-Path $Folder "promapcargo-$stamp.dump"
docker exec promap-postgres pg_dump -U promap -d promapcargo -Fc @exclude -f /tmp/promap-backup.dump
if ($LASTEXITCODE -ne 0) { throw "pg_dump failed ($LASTEXITCODE)." }
docker cp promap-postgres:/tmp/promap-backup.dump $target | Out-Null
docker exec promap-postgres rm -f /tmp/promap-backup.dump | Out-Null

# Uploaded files: a tar of the volume (small: receipts, documents, message files).
$files = Join-Path $Folder "uploads-$stamp.tar"
docker run --rm -v promapcargo-final-4_uploads:/data:ro -v "${Folder}:/backup" alpine tar -cf "/backup/uploads-$stamp.tar" -C /data . | Out-Null

Get-ChildItem $Folder -File | Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-$KeepDays) } | Remove-Item -Force
$size = "{0:N1} MB" -f ((Get-Item $target).Length / 1MB)
Write-Host "Backup: $target ($size)$(if (Test-Path $files) { ", files: $files" })"

if ($Register) {
    $script = (Resolve-Path $PSCommandPath).Path
    $action = New-ScheduledTaskAction -Execute "pwsh.exe" -Argument "-NoProfile -File `"$script`""
    $trigger = New-ScheduledTaskTrigger -Daily -At "02:30"
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -DontStopIfGoingOnBatteries
    Register-ScheduledTask -TaskName "ProMap Cargo backup baze" -Action $action -Trigger $trigger -Settings $settings -Force | Out-Null
    Write-Host "Registered: every day at 02:30 (Task Scheduler: ProMap Cargo backup baze)."
}
