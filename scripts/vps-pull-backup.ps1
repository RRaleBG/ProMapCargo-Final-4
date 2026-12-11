<#
  Copies the newest server backup (deploy/vps-backup.sh, 02:30 on the VPS) to this PC, so the
  company data also exists outside the server. Task Scheduler runs it every morning
  ("ProMap Cargo backup sa servera", scripts/install-automation.ps1).

  pwsh scripts/vps-pull-backup.ps1
  Kept: %USERPROFILE%\promap-backups\vps, KeepDays days (default 30).
  Restore: see scripts/backup-db.ps1 (pg_restore into an empty database).
#>
param(
    [string]$ConfigPath = (Join-Path $env:USERPROFILE ".promap\vps.json"),
    [string]$Destination = (Join-Path $env:USERPROFILE "promap-backups\vps"),
    [int]$KeepDays = 30
)

$ErrorActionPreference = "Stop"
$vps = Get-Content $ConfigPath -Raw | ConvertFrom-Json
$port = if ($vps.port) { [string]$vps.port } else { "22" }
$target = "$($vps.user)@$($vps.host)"
$common = @("-i", $vps.key, "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=accept-new", "-o", "ConnectTimeout=20")
$path = $vps.path.TrimEnd('/')
New-Item -ItemType Directory -Force $Destination | Out-Null

$newest = ssh @common -p $port $target "cd '$path/backups' && ls -1t promapcargo-*.dump | head -n 1 && ls -1t uploads-*.tar.gz | head -n 1"
if ($LASTEXITCODE -ne 0 -or -not $newest) { throw "Na serveru nema backup-a." }
$missing = @($newest | Where-Object { $_ -and -not (Test-Path (Join-Path $Destination $_)) })
if ($missing.Count -gt 0) {
    # One connection for all files (the server blocks many quick SSH connections).
    scp @common -P $port -q -p ($missing | ForEach-Object { "${target}:$path/backups/$_" }) $Destination
    if ($LASTEXITCODE -ne 0) { throw "Preuzimanje backup-a nije uspelo." }
}
Get-ChildItem $Destination -File | Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-$KeepDays) } | Remove-Item -Force
$newest | ForEach-Object { $f = Get-Item (Join-Path $Destination $_); "{0}  {1:N1} MB" -f $f.Name, ($f.Length / 1MB) }
