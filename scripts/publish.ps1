# Publishes KhaiUSAGE (framework-dependent, win-x64) to a folder. No admin, no ExecutionPolicy changes.
# Usage: powershell -File scripts\publish.ps1 [-Destination <folder>] [-Force]
#   -Force  also overwrite a self-contained install made by setup.cmd (otherwise refused)
param(
    [string]$Destination = "$env:LOCALAPPDATA\Programs\KhaiUSAGE",
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

function Fail([string]$message) {
    Write-Host "ERROR: $message" -ForegroundColor Red
    exit 1
}

$destFull = [System.IO.Path]::GetFullPath($Destination).TrimEnd('\')

# Refuse to overwrite files that a running instance has locked.
$running = @()
foreach ($p in @(Get-Process -Name 'KhaiUSAGE' -ErrorAction SilentlyContinue)) {
    $path = $null
    try { $path = $p.Path } catch { }
    if ($path) {
        $procDir = [System.IO.Path]::GetFullPath((Split-Path -Parent $path)).TrimEnd('\')
        if ($procDir -ieq $destFull) { $running += $p }
    }
}
if ($running.Count -gt 0) {
    Fail "KhaiUSAGE is running from $destFull (PID $($running[0].Id)). Exit it from the tray menu first."
}

# A self-contained install (setup.cmd from a release package) carries its own .NET runtime. Mirroring a
# framework-dependent build over it would mix the two; it is upgraded with setup.cmd from a newer package instead.
if ((Test-Path -LiteralPath $destFull) -and -not $Force) {
    $selfContained = Test-Path -LiteralPath (Join-Path $destFull 'hostfxr.dll')
    if (-not $selfContained) {
        foreach ($config in @(Get-ChildItem -LiteralPath $destFull -Filter '*.runtimeconfig.json' -File -ErrorAction SilentlyContinue)) {
            if ((Get-Content -LiteralPath $config.FullName -Raw) -match '"includedFrameworks"') { $selfContained = $true; break }
        }
    }
    if ($selfContained) {
        Fail ("$destFull holds a self-contained KhaiUSAGE install (made by setup.cmd from a release package). " +
              "Upgrade it by running setup.cmd from a newer package (scripts\package.ps1 builds one), or pass -Destination " +
              "<another folder>. Use -Force only if you really want to replace it with this framework-dependent build.")
    }
}

Write-Host "== dotnet test =="
dotnet test KhaiUSAGE.sln -c Release
if ($LASTEXITCODE -ne 0) { Fail "dotnet test failed (exit $LASTEXITCODE)." }

# Read-only plugin check (does not touch the real Claude config). Skipped if the claude CLI is missing.
$modSrc = Join-Path $repo 'mod'
$pluginDir = Join-Path $modSrc 'khaiusage-feed'
if (Get-Command claude -ErrorAction SilentlyContinue) {
    Write-Host "== claude plugin test =="
    claude plugin test $pluginDir
    if ($LASTEXITCODE -ne 0) { Fail "claude plugin test failed (exit $LASTEXITCODE)." }
} else {
    Write-Host "WARNING: 'claude' CLI not found; skipping 'claude plugin test'." -ForegroundColor Yellow
}

# Same program folder as the release zip's app\ (framework-dependent here: the dev machine has the runtime).
& (Join-Path $PSScriptRoot 'build-app.ps1') -Output $destFull
if ($LASTEXITCODE -ne 0) { Fail "build-app.ps1 failed (exit $LASTEXITCODE)." }

$modVersion = (Get-Content -LiteralPath (Join-Path $pluginDir '.claude-plugin\plugin.json') -Raw | ConvertFrom-Json).version
Write-Host "Mod khaiusage-feed version $modVersion"

Write-Host "== SHA-256 =="
foreach ($name in 'KhaiUSAGE.exe', 'KhaiUSAGE.Collector.exe') {
    $file = Join-Path $destFull $name
    if (-not (Test-Path -LiteralPath $file)) { Fail "$name missing from $destFull." }
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    Write-Host ("{0}  {1}" -f $hash, $file)
}
Write-Host "Done: $destFull"
Write-Host "Open Claude Code sessions: run /reload-plugins"
exit 0
