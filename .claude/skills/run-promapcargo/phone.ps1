# ProMap Cargo phone driver (adb). Run from the repo root in PowerShell:
#   pwsh .claude/skills/run-promapcargo/phone.ps1 launch            # (re)start the app
#   pwsh .claude/skills/run-promapcargo/phone.ps1 shot [name]       # screenshot -> out/<name>.png
#   pwsh .claude/skills/run-promapcargo/phone.ps1 tap <x> <y>       # tap in device pixels
#   pwsh .claude/skills/run-promapcargo/phone.ps1 text <string>     # type into the focused field
#   pwsh .claude/skills/run-promapcargo/phone.ps1 key <BACK|HOME|ENTER|...>
#   pwsh .claude/skills/run-promapcargo/phone.ps1 log [lines]       # app's logcat lines (crashes, MAUI errors)
#   pwsh .claude/skills/run-promapcargo/phone.ps1 stop
# Needs one device in `adb devices`. Building/installing the APK is promap-maui / release's job.
param([Parameter(Position = 0)][string]$Command = 'shot', [Parameter(Position = 1, ValueFromRemainingArguments)][string[]]$Rest)
$ErrorActionPreference = 'Stop'
$App = 'rs.promapcargo.mobile'
$Out = Join-Path $PSScriptRoot 'out'
New-Item -ItemType Directory -Force $Out | Out-Null

switch ($Command) {
    'launch' {
        adb shell am force-stop $App
        # monkey resolves the launcher activity, so the MAUI-generated activity name is not needed.
        adb shell monkey -p $App -c android.intent.category.LAUNCHER 1 | Out-Null
        Start-Sleep -Seconds 6
        "pid: $(adb shell pidof $App)"
    }
    'shot' {
        $name = if ($Rest) { $Rest[0] } else { 'phone' }
        # Never `adb exec-out screencap -p > file` in PowerShell: the pipe re-encodes the bytes.
        adb shell screencap -p /sdcard/promap-shot.png
        adb pull /sdcard/promap-shot.png (Join-Path $Out "$name.png") | Out-Null
        adb shell rm /sdcard/promap-shot.png
        "screenshot: $(Join-Path $Out "$name.png")"
        "focus: $((adb shell dumpsys window | Select-String 'mCurrentFocus' | Select-Object -First 1).Line.Trim())"
    }
    'tap' { adb shell input tap $Rest[0] $Rest[1] }
    'text' { adb shell input text (($Rest -join ' ') -replace ' ', '%s') }
    'key' { adb shell input keyevent "KEYCODE_$($Rest[0])" }
    'log' {
        $n = if ($Rest) { $Rest[0] } else { 60 }
        $appPid = adb shell pidof $App
        if ($appPid) { adb logcat -d --pid=$appPid -t $n } else { adb logcat -d -t $n '*:E' }
    }
    'stop' { adb shell am force-stop $App }
    default { Get-Content $PSCommandPath -TotalCount 10 }
}
