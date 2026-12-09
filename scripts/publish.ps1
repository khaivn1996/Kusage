# Publishes KhaiUSAGE (framework-dependent, win-x64) to a folder. No admin, no ExecutionPolicy changes.
# Usage: powershell -File scripts\publish.ps1 [-Destination <folder>]
param([string]$Destination = "$env:LOCALAPPDATA\Programs\KhaiUSAGE")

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

Write-Host "== dotnet test =="
dotnet test KhaiUSAGE.sln -c Release
if ($LASTEXITCODE -ne 0) { Fail "dotnet test failed (exit $LASTEXITCODE)." }

Write-Host "== dotnet publish -> $destFull =="
dotnet publish src/KhaiUSAGE.App -c Release -r win-x64 --self-contained false -o $destFull
if ($LASTEXITCODE -ne 0) { Fail "dotnet publish failed (exit $LASTEXITCODE)." }

Write-Host "== SHA-256 =="
foreach ($name in 'KhaiUSAGE.exe', 'KhaiUSAGE.Collector.exe') {
    $file = Join-Path $destFull $name
    if (-not (Test-Path -LiteralPath $file)) { Fail "$name missing from $destFull." }
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    Write-Host ("{0}  {1}" -f $hash, $file)
}
Write-Host "Done: $destFull"
exit 0
