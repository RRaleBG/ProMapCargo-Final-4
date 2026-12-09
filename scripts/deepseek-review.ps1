# Code review by DeepSeek of the changes of this branch (or of the uncommitted work):
# the diff goes to the DeepSeek API (OpenAI-compatible chat completions) with the project's
# rules, the answer is written to reviews/deepseek-<branch>-<time>.md and shown.
#
#   $env:DEEPSEEK_API_KEY = "sk-..."          # or once: setx DEEPSEEK_API_KEY "sk-..."
#   pwsh scripts/deepseek-review.ps1                     # this branch against main
#   pwsh scripts/deepseek-review.ps1 -Uncommitted        # what is not committed yet
#   pwsh scripts/deepseek-review.ps1 -Base HEAD~3        # the last three commits
#   pwsh scripts/deepseek-review.ps1 -Model deepseek-reasoner   # slower, deeper
#
# The key is never written to the repository. The code of the diff leaves this PC (DeepSeek
# servers); secrets in .env / appsettings.*.local are not part of a diff (git-ignored).
param(
    [string]$Base = "main",
    [switch]$Uncommitted,
    [string]$Model = $(if ($env:DEEPSEEK_MODEL) { $env:DEEPSEEK_MODEL } else { "deepseek-chat" }),
    [string]$BaseUrl = $(if ($env:DEEPSEEK_BASE_URL) { $env:DEEPSEEK_BASE_URL } else { "https://api.deepseek.com" }),
    # Large diffs are cut: the API has a context limit and the price grows with the size.
    [int]$MaxDiffChars = 180000,
    [string[]]$Paths = @()
)

$ErrorActionPreference = "Stop"
$repo = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $repo

$key = $env:DEEPSEEK_API_KEY
if (-not $key) {
    throw "DEEPSEEK_API_KEY is not set. Create a key at https://platform.deepseek.com/api_keys and run: setx DEEPSEEK_API_KEY `"sk-...`" (new terminal afterwards)."
}

# ---- The changes ----
$exclude = @(":(exclude)*.min.js", ":(exclude)*.min.css", ":(exclude)Data/Migrations/*.Designer.cs",
    ":(exclude)Data/Migrations/ProMapCargoDbContextModelSnapshot.cs", ":(exclude)*.json", ":(exclude)wwwroot/lib/*")
$pathArgs = if ($Paths.Count -gt 0) { @("--") + $Paths } else { @("--", ".") + $exclude }
$diff = if ($Uncommitted) {
    (git diff HEAD @pathArgs) -join "`n"
} else {
    $mergeBase = (git merge-base $Base HEAD).Trim()
    (git diff $mergeBase HEAD @pathArgs) -join "`n"
}

if ([string]::IsNullOrWhiteSpace($diff)) {
    Write-Host "Nothing to review." -ForegroundColor Yellow
    return
}

$cut = $false
if ($diff.Length -gt $MaxDiffChars) {
    $diff = $diff.Substring(0, $MaxDiffChars)
    $cut = $true
}

$branch = (git rev-parse --abbrev-ref HEAD).Trim()
$what = if ($Uncommitted) { "uncommitted changes on $branch" } else { "$branch against $Base" }
Write-Host "DeepSeek review ($Model): $what, $([math]::Round($diff.Length / 1024)) KB of diff$(if ($cut) { ' (cut)' })" -ForegroundColor Cyan

# ---- The rules the reviewer checks against ----
$rules = @"
You review changes to ProMap Cargo: a truck navigation and fleet platform. ASP.NET Core 10 API with
Razor Pages, EF Core + Npgsql/PostGIS, SignalR, Identity (cookie + JWT for the phone); a .NET MAUI
Android app with offline truck routing (Contraction Hierarchies over memory-mapped packages).
UI texts are Serbian (Latin). Rules of the project:
- multi-tenant: every query filters by CompanyId; permissions through the policies / Require(...);
- no secrets in code; antiforgery on cookie POSTs; no inline JS handlers (strict CSP);
- the phone: UI only on the main thread, no blocking calls on it, queues for work without signal;
- money is never added across currencies; times are stored in UTC and shown in Europe/Belgrade;
- the routing graph, road restrictions and truck bans are data that must not be changed by code.
Find real problems only: bugs, security holes, data loss, race conditions, wrong business rules,
crashes on the phone, performance traps. For each: file and line (from the diff), what is wrong,
a concrete failure scenario, and the fix. Order by severity (Critical, High, Medium, Low).
Skip style nits. If nothing is wrong, say so. Answer in Serbian (Latin script).
"@

$fence = '```'
$body = @{
    model = $Model
    temperature = 0.1
    max_tokens = 8000
    messages = @(
        @{ role = "system"; content = $rules },
        @{ role = "user"; content = "Review these changes ($what)$(if ($cut) { '; the diff was cut at the end' }):" + "`n`n" + $fence + "diff`n" + $diff + "`n" + $fence }
    )
} | ConvertTo-Json -Depth 6

$response = Invoke-RestMethod -Method Post -Uri "$BaseUrl/chat/completions" -TimeoutSec 600 `
    -Headers @{ Authorization = "Bearer $key" } -ContentType "application/json; charset=utf-8" `
    -Body ([System.Text.Encoding]::UTF8.GetBytes($body))

$review = $response.choices[0].message.content
$usage = $response.usage
New-Item -ItemType Directory -Force "reviews" | Out-Null
$file = "reviews/deepseek-$($branch -replace '[^\w-]', '-')-$(Get-Date -Format 'yyyyMMdd-HHmm').md"
@"
# DeepSeek review: $what

Model: $Model · $(Get-Date -Format 'dd.MM.yyyy. HH:mm') · tokens in/out: $($usage.prompt_tokens)/$($usage.completion_tokens)$(if ($cut) { ' · diff cut' })

$review
"@ | Set-Content -Path $file -Encoding utf8

Write-Host $review
Write-Host "`nSaved: $file" -ForegroundColor Green
