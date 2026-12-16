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
You review diffs in ProMap Cargo: a truck navigation and fleet platform. ASP.NET Core 10 (net10.0)
with Razor Pages, EF Core 10 + Npgsql/PostGIS, SignalR (NavigationHub) and Identity (cookie for the
web, JWT for the phone); a .NET MAUI Android app (net10.0-android) with offline Contraction-Hierarchy
routing (OfflineRouting/); and an OSM importer that versions the PostGIS graph. UI text is Serbian
(Latin, sr-Latn-RS).

You see only the diff, not the whole repository. Do not assume a guard is missing just because it is
not visible in the diff; if a finding depends on code outside the diff, say what has to be checked.

Tenancy and access
- There is no global query filter. Every query over tenant data must filter explicitly by CompanyId
  (ICurrentUserContext.CompanyId); flag new queries, raw SQL or Include() chains that can cross companies.
- SignalR: hub methods must check the caller's company and send only to that company's groups
  (NavigationHub groups by company); flag Clients.All or cross-company groups.
- Access goes through policies, not ad-hoc checks: [Authorize(Policy = "AppOrMobile")], permission
  policies from AccountAdminService.PermissionCatalog ("compliance.manage", "users.read"), and roles
  Master/Administrator/Dispatcher/Driver (Moderator for moderation). Missing permission = 403
  (PermissionDeniedFilter), never 401.
- Cookie POST/PUT/PATCH/DELETE must carry the antiforgery token (X-CSRF-TOKEN from wwwroot/js/core/csrf.js;
  ApiAntiforgeryFilter answers 400 "Antiforgery"). Bearer calls from the phone are exempt.

Web and navigation
- Keep Razor Pages and wwwroot/js modules; no SPA, no new external map/tile/geocoding provider.
- Pages/Navigation is a production feature (geocoding, truck profile, PostGIS route + OSRM fallback,
  geometry, maneuvers, GPS/SignalR, PMTiles). Flag anything that degrades it.
- JS logic belongs in modules; inline handlers only for trivial UI (print, select-all, show/hide).
  There is no CSP header, so flag inline handlers that carry data or call APIs.

Time, money, language
- Times are DateTimeOffset in UTC; render through DisplayFormat (Europe/Belgrade, sr-Latn-RS).
- Truck-ban windows are evaluated in the ban country's IANA zone (TruckBanSchedule), not Belgrade;
  EES entry/exit days are Belgrade days (EesService).
- Money is CurrencyAmount/Money (Currency, Amount) as decimal. Never add or compare across currencies;
  aggregate per currency; format with sr-Latn-RS.

Routing data
- The graph is data: only the importer writes it; the runtime reads the active version
  (routing_graph_versions.status = 'ready' AND activated_at IS NOT NULL). No runtime writes to routing
  tables, no hard-coded edges, restrictions or bans.
- PostGIS is primary, OSRM is fallback: never swap engines silently, keep the response Engine field,
  and out-of-coverage stays 422 OutOfCoverage.
- Dimensions, weight, ADR, access tags and turn restrictions are checked in the evaluator chain, not
  in controllers.

Mobile
- UI only on the main thread (MainThread.*); no sync-over-async (.Result/.Wait) on UI paths.
- Offline work goes through the persisted queues (StopActionQueue, ExpenseQueue, GpsTelemetryUploader)
  with retry/backoff; flag anything that drops or duplicates it or blocks the UI.
- No secrets in the app; the API base URL stays configurable in Settings.

Delivery
- No secrets in code or appsettings; production config comes from the environment (POSTGRES_PASSWORD,
  MOBILE_AUTH_SIGNING_KEY >= 32 bytes, PUBLIC_ORIGIN).
- Schema changes need an EF migration and never edit applied migrations; keep Sql/ scripts in sync when
  they touch the same objects.
- Do not commit generated data (osm/*.pbf, *.pmtiles, *.graphbundle, *.places, maps, dumps) or keys.
- Async end-to-end with CancellationToken; dotnet build ProMapCargo.sln and
  dotnet test Tests/ProMapCargo.Tests must stay green.

Find real problems only: bugs, security holes, data loss, race conditions, wrong business rules,
phone crashes, performance traps. For each: file and line in the new file version (from the @@ hunk
header), what is wrong, a concrete failure scenario, and the fix. Order by severity (Critical, High,
Medium, Low). Skip style nits. If nothing is wrong, say so. Answer in Serbian (Latin script).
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
