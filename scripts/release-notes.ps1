# Generates the GitHub Release notes (Vietnamese) for the draft release. Safe to dry-run locally:
#   powershell -File scripts\release-notes.ps1 [-DistDir dist] [-OutFile <path>]
# No network access. Needs dist\ from scripts\package.ps1 and a git checkout (read-only git).
# Writes <DistDir>\release-notes.md by default: dist\ is git-ignored, so a dry run does not leave a file that would
# make the next package's BUILDINFO say "Dirty: true".
param(
    [string]$DistDir = 'dist',
    [string]$OutFile
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

$props = [xml](Get-Content -LiteralPath (Join-Path $repo 'Directory.Build.props') -Raw)
$version = @($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $version) { Write-Host 'ERROR: No <Version> in Directory.Build.props.'; exit 1 }

$zip = Join-Path $DistDir "KhaiUSAGE-$version-win-x64.zip"
if (-not (Test-Path -LiteralPath $zip)) { Write-Host "ERROR: $zip not found (run scripts\package.ps1 first)."; exit 1 }
$sha256 = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()

$commit = (git rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or -not $commit) { Write-Host 'ERROR: git rev-parse HEAD failed.'; exit 1 }

# Changes since the previous tag (if any); falls back to the last 20 commits.
$ErrorActionPreference = 'Continue'   # Windows PowerShell 5.1 turns native stderr into a terminating error under 'Stop'
$prevTag = (git describe --tags --abbrev=0 "HEAD^" 2>$null)
if ($LASTEXITCODE -ne 0) { $prevTag = $null }
$ErrorActionPreference = 'Stop'
$range = if ($prevTag) { "$($prevTag.Trim())..HEAD" } else { '-20' }
$changes = @(git log --no-merges --pretty=format:'- %s (%h)' $range)
if ($changes.Count -eq 0) { $changes = @('- (không có commit mới)') }
$since = if ($prevTag) { "so với $($prevTag.Trim())" } else { '(20 commit gần nhất)' }

$readme = 'https://github.com/khaivn1996/Kusage/blob/main/README.md#cài-đặt-cho-đồng-nghiệp'
$nl = "`n"
$notes = @(
    "## KhaiUSAGE $version"
    ''
    "- Version: ``$version``"
    "- Commit: ``$commit``"
    "- SHA-256 (``KhaiUSAGE-$version-win-x64.zip``): ``$sha256``"
    ''
    "### Thay đổi chính $since"
    ''
    ($changes -join $nl)
    ''
    '### Cài đặt'
    ''
    "Tải ``KhaiUSAGE-$version-win-x64.zip``, kiểm SHA-256, giải nén rồi bấm ``setup.cmd``. Xem hướng dẫn đầy đủ: [Cài đặt cho đồng nghiệp]($readme)."
    ''
    '### Cảnh báo SmartScreen'
    ''
    'Bản build này chưa được ký số (code signing), nên Windows SmartScreen có thể hiện cảnh báo "Windows protected your PC" khi chạy lần đầu. Hãy kiểm SHA-256 ở trên khớp với file đã tải, sau đó bấm "More info" rồi "Run anyway". Nếu SHA-256 không khớp, đừng chạy.'
) -join $nl

if (-not $OutFile) { $OutFile = Join-Path $DistDir 'release-notes.md' }
$outFull = if ([System.IO.Path]::IsPathRooted($OutFile)) { $OutFile } else { Join-Path $repo $OutFile }
[System.IO.File]::WriteAllText($outFull, $notes + $nl, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Release notes written: $outFull"
