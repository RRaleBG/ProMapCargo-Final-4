<#
  Registers the scheduled jobs of this PC (run once; safe to run again):

    "ProMap Cargo update mapa i ruta"   first Sunday of the month 01:00 (wakes the PC):
                                        scripts/update-all.ps1 -> fresh OSM data, packages, maps,
                                        server graph, checks, publish here, then the same data on
                                        the VPS (scripts/vps-sync-data.ps1). Log: logs/update-all-*.log
    "ProMap Cargo backup sa servera"    every day 04:00: newest VPS backup to this PC
                                        (scripts/vps-pull-backup.ps1)
    "ProMap Cargo backup baze"          already there (scripts/backup-db.ps1, local database)

  The jobs run as this Windows user while it is signed in (Docker Desktop must be running for
  update-all). A missed run starts as soon as possible (StartWhenAvailable).

  pwsh scripts/install-automation.ps1
  pwsh scripts/install-automation.ps1 -Remove
#>
param([switch]$Remove)

$ErrorActionPreference = "Stop"
$repo = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$pwsh = (Get-Command pwsh).Source
$jobs = @(
    @{ Name = "ProMap Cargo update mapa i ruta"; Script = "scripts\update-all.ps1"; Hours = 12 },
    @{ Name = "ProMap Cargo backup sa servera"; Script = "scripts\vps-pull-backup.ps1"; Hours = 1 }
)

foreach ($job in $jobs) {
    if (Get-ScheduledTask -TaskName $job.Name -ErrorAction SilentlyContinue) {
        Unregister-ScheduledTask -TaskName $job.Name -Confirm:$false
    }
}
if ($Remove) { Write-Host "Zadaci uklonjeni."; return }

foreach ($job in $jobs) {
    $action = New-ScheduledTaskAction -Execute $pwsh -Argument "-NoProfile -File `"$repo\$($job.Script)`"" -WorkingDirectory $repo
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -WakeToRun -ExecutionTimeLimit (New-TimeSpan -Hours $job.Hours) `
        -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew
    $principal = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited
    if ($job.Name -like "*update*") {
        # Monthly on the first Sunday: the PowerShell module has no such trigger, schtasks does.
        schtasks /Create /TN $job.Name /SC MONTHLY /MO FIRST /D SUN /ST 01:00 /TR "`"$pwsh`" -NoProfile -File `"$repo\$($job.Script)`"" /IT /F | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "schtasks nije uspeo za '$($job.Name)'." }
        Set-ScheduledTask -TaskName $job.Name -Action $action -Settings $settings | Out-Null
    } else {
        $trigger = New-ScheduledTaskTrigger -Daily -At "04:00"
        Register-ScheduledTask -TaskName $job.Name -Action $action -Trigger $trigger -Settings $settings -Principal $principal `
            -Description "ProMap Cargo: $($job.Script) (scripts/install-automation.ps1)" | Out-Null
    }
    $info = Get-ScheduledTask -TaskName $job.Name | Get-ScheduledTaskInfo
    Write-Host ("{0}: sledeće pokretanje {1}" -f $job.Name, $info.NextRunTime) -ForegroundColor Green
}
