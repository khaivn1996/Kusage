# Builds the KhaiUSAGE program folder: dotnet publish of the App (win-x64; the Collector comes with it) plus mod\.
# Shared by publish.ps1 (dev install) and package.ps1 (release zip). No admin, no ExecutionPolicy changes.
# Usage: powershell -File scripts\build-app.ps1 -Output <folder> [-SelfContained] [-Configuration Release]
# Writes into <folder> without deleting other files there; callers that want a clean folder clear it first.
param(
    [Parameter(Mandatory = $true)][string]$Output,
    [switch]$SelfContained,
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot

function Fail([string]$message) {
    Write-Host "ERROR: $message" -ForegroundColor Red
    exit 1
}

$outFull = [System.IO.Path]::GetFullPath($Output).TrimEnd('\')
$sc = if ($SelfContained) { 'true' } else { 'false' }
# Self-contained only: drop the runtime's satellite resource folders (cs, de, ja, ...). The app's UI is not
# localized through them, and English exception text is what crash.log should hold anyway.
$extra = @()
if ($SelfContained) { $extra += '-p:SatelliteResourceLanguages=en' }

Write-Host "== dotnet publish ($Configuration, win-x64, self-contained $sc) -> $outFull =="
dotnet publish (Join-Path $repo 'src\KhaiUSAGE.App') -c $Configuration -r win-x64 --self-contained $sc -o $outFull @extra
if ($LASTEXITCODE -ne 0) { Fail "dotnet publish failed (exit $LASTEXITCODE)." }

function Test-SelfContainedConfig([string]$runtimeConfig) {
    if (-not (Test-Path -LiteralPath $runtimeConfig)) { return $false }
    $json = Get-Content -LiteralPath $runtimeConfig -Raw | ConvertFrom-Json
    return $null -ne $json.runtimeOptions.includedFrameworks
}

if ($SelfContained) {
    if (-not (Test-SelfContainedConfig (Join-Path $outFull 'KhaiUSAGE.runtimeconfig.json'))) {
        Fail 'KhaiUSAGE.runtimeconfig.json is not self-contained (no includedFrameworks).'
    }
    # The Collector normally comes self-contained through the project reference. If the SDK ever builds it
    # framework-dependent there, publish it on its own into the same folder (same runtime files).
    if (-not (Test-SelfContainedConfig (Join-Path $outFull 'KhaiUSAGE.Collector.runtimeconfig.json'))) {
        Write-Host '== Collector not self-contained via the reference; publishing it separately =='
        dotnet publish (Join-Path $repo 'src\KhaiUSAGE.Collector') -c $Configuration -r win-x64 --self-contained true -o $outFull @extra
        if ($LASTEXITCODE -ne 0) { Fail "dotnet publish (Collector) failed (exit $LASTEXITCODE)." }
        if (-not (Test-SelfContainedConfig (Join-Path $outFull 'KhaiUSAGE.Collector.runtimeconfig.json'))) {
            Fail 'KhaiUSAGE.Collector.runtimeconfig.json is still not self-contained.'
        }
    }
}

# The mod's register.ts finds the Collector relative to the plugin folder: mod\ must sit next to the exes.
$modSrc = Join-Path $repo 'mod'
$modDest = Join-Path $outFull 'mod'
Write-Host "== mod -> $modDest =="
# /MIR syncs in place (no delete-then-copy window in which the install has no mod) and purges stale files.
robocopy $modSrc $modDest /MIR /XF *.test.ts *.test.tsx /XD node_modules /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { Fail "Copying mod failed (robocopy exit $LASTEXITCODE)." }

foreach ($rel in 'KhaiUSAGE.exe', 'KhaiUSAGE.Collector.exe', 'mod\.claude-plugin\marketplace.json', 'mod\khaiusage-feed\hooks\register.ts') {
    if (-not (Test-Path -LiteralPath (Join-Path $outFull $rel))) { Fail "$rel missing from $outFull." }
}
exit 0
