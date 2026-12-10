# Builds the release zip: dist\KhaiUSAGE-<version>-win-x64.zip (self-contained, spec section 7.1) and dist\SHA256SUMS.txt.
# No admin, no ExecutionPolicy changes, no network beyond what dotnet restore needs.
# Usage: powershell -File scripts\package.ps1 [-OutDir dist] [-SkipTests]
param(
    [string]$OutDir = 'dist',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

function Fail([string]$message) {
    Write-Host "ERROR: $message" -ForegroundColor Red
    exit 1
}

# Version: the single source of truth in Directory.Build.props.
$props = [xml](Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw)
$version = @($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $version) { Fail 'No <Version> in Directory.Build.props.' }
$name = "KhaiUSAGE-$version-win-x64"

$outFull = if ([System.IO.Path]::IsPathRooted($OutDir)) { $OutDir } else { Join-Path $repo $OutDir }
$outFull = [System.IO.Path]::GetFullPath($outFull).TrimEnd('\')
$stagingRoot = Join-Path $outFull '.staging'
$staging = Join-Path $stagingRoot $name
$zipPath = Join-Path $outFull "$name.zip"
$sumsPath = Join-Path $outFull 'SHA256SUMS.txt'

if (-not $SkipTests) {
    Write-Host '== dotnet test =='
    dotnet test (Join-Path $repo 'KhaiUSAGE.sln') -c Release
    if ($LASTEXITCODE -ne 0) { Fail "dotnet test failed (exit $LASTEXITCODE)." }

    # Read-only plugin check (does not touch the real Claude config). Skipped if the claude CLI is missing.
    if (Get-Command claude -ErrorAction SilentlyContinue) {
        Write-Host '== claude plugin test =='
        claude plugin test (Join-Path $repo 'mod\khaiusage-feed')
        if ($LASTEXITCODE -ne 0) { Fail "claude plugin test failed (exit $LASTEXITCODE)." }
    } else {
        Write-Host "WARNING: 'claude' CLI not found; skipping 'claude plugin test'." -ForegroundColor Yellow
    }
}

Write-Host "== staging -> $staging =="
if (Test-Path -LiteralPath $stagingRoot) { Remove-Item -LiteralPath $stagingRoot -Recurse -Force }
New-Item -ItemType Directory -Force -Path (Join-Path $staging 'scripts') | Out-Null

& (Join-Path $PSScriptRoot 'build-app.ps1') -Output (Join-Path $staging 'app') -SelfContained
if ($LASTEXITCODE -ne 0) { Fail "build-app.ps1 failed (exit $LASTEXITCODE)." }

Copy-Item -LiteralPath (Join-Path $repo 'setup.cmd') -Destination $staging
Copy-Item -LiteralPath (Join-Path $repo 'uninstall.cmd') -Destination $staging
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'setup.ps1') -Destination (Join-Path $staging 'scripts')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'uninstall.ps1') -Destination (Join-Path $staging 'scripts')
Copy-Item -LiteralPath (Join-Path $repo 'packaging\README.txt') -Destination $staging
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination $staging

$commit = (git rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or -not $commit) { Fail 'git rev-parse HEAD failed.' }
$dirty = if (@(git status --porcelain).Count -gt 0) { 'true' } else { 'false' }
$builtUtc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ', [System.Globalization.CultureInfo]::InvariantCulture)
$buildInfo = @(
    'Product: KhaiUSAGE'
    "Version: $version"
    "Commit: $commit"
    "Dirty: $dirty"
    "BuiltUtc: $builtUtc"
    'Repository: https://github.com/khaivn1996/Kusage'
) -join "`r`n"
[System.IO.File]::WriteAllText((Join-Path $staging 'BUILDINFO.txt'), $buildInfo + "`r`n", [System.Text.Encoding]::ASCII)

foreach ($rel in 'setup.cmd', 'uninstall.cmd', 'scripts\setup.ps1', 'scripts\uninstall.ps1', 'README.txt', 'LICENSE', 'BUILDINFO.txt',
                 'app\KhaiUSAGE.exe', 'app\KhaiUSAGE.Collector.exe', 'app\mod\khaiusage-feed\hooks\register.ts') {
    if (-not (Test-Path -LiteralPath (Join-Path $staging $rel))) { Fail "$rel missing from the staging folder." }
}
$tests = @(Get-ChildItem -LiteralPath (Join-Path $staging 'app\mod') -Recurse -File |
    Where-Object { $_.Name -like '*.test.ts' -or $_.Name -like '*.test.tsx' -or $_.FullName -like '*\node_modules\*' })
if ($tests.Count -gt 0) { Fail "Test or node_modules files in app\mod: $($tests[0].FullName)" }

Write-Host "== zip -> $zipPath =="
if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
# Entries are written one by one with '/' separators and a "KhaiUSAGE-<ver>-win-x64/" top folder, in a stable order.
$zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    $files = Get-ChildItem -LiteralPath $staging -Recurse -File | Sort-Object FullName
    foreach ($file in $files) {
        $entryName = $name + '/' + $file.FullName.Substring($staging.Length + 1).Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $zip, $file.FullName, $entryName, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally {
    $zip.Dispose()
}
Remove-Item -LiteralPath $stagingRoot -Recurse -Force

$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
# sha256sum format (LF line ending), so `sha256sum -c SHA256SUMS.txt` works too.
[System.IO.File]::WriteAllText($sumsPath, "$hash  $name.zip`n", [System.Text.Encoding]::ASCII)

$sizeMb = [math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 1)
Write-Host "== Done =="
Write-Host ("Zip:     {0} ({1} MB, {2} files)" -f $zipPath, $sizeMb, $files.Count)
Write-Host ("SHA-256: {0}" -f $hash)
Write-Host ("Commit:  {0} (dirty: {1})" -f $commit, $dirty)
exit 0
