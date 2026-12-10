# KhaiUSAGE setup (spec §7.3). Started by setup.cmd: powershell.exe -NoProfile -ExecutionPolicy Bypass -File ...
# Copies app\ to the install folder, then lets KhaiUSAGE.exe --install do the rest (mod, start with Windows).
# No admin. Does not change ExecutionPolicy. Never kills KhaiUSAGE: it asks it to exit.
#   -InstallDir   program folder (default %LOCALAPPDATA%\Programs\KhaiUSAGE)
#   -DataDir      test mode: passed to the app as --data-dir (mod, start with Windows and Start Menu are then left alone)
#   -NoShortcuts  no Start Menu shortcuts      -NoLaunch  do not start KhaiUSAGE at the end
#   -NoPause      no questions, no "press Enter" at the end (for scripted runs)
# Not an advanced script on purpose: unknown arguments land in $args and are reported (with the pause) instead of
# failing before the script runs.
param(
    [string]$InstallDir,
    [string]$DataDir,
    [switch]$NoShortcuts,
    [switch]$NoLaunch,
    [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
$script:ExitCode = 0
$script:UnknownArgs = @($args)
$previousEncoding = $null
try { $previousEncoding = [Console]::OutputEncoding; [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false } catch { }

$StepLabels = @{
    mod        = 'Mod Claude Code'
    autostart  = 'Khởi động cùng Windows'
    statusline = 'statusLine cũ'
    marker     = 'Ghi nhận cài đặt'
}
$OutcomeLabels = @{ Ok = '[OK]'; Skipped = '[Bỏ qua]'; Failed = '[LỖI]' }
$OutcomeColors = @{ Ok = 'Green'; Skipped = 'Yellow'; Failed = 'Red' }

function Write-Step([string]$text) { Write-Host ''; Write-Host "== $text" -ForegroundColor Cyan }
function Write-Note([string]$text) { Write-Host "   $text" }
function Write-Warn([string]$text) { Write-Host "   $text" -ForegroundColor Yellow }

# Full path without a trailing '\'. Relative paths are resolved against the current PowerShell location.
function Get-FullPath([string]$path) {
    $resolved = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($path)
    [System.IO.Path]::GetFullPath($resolved).TrimEnd('\')
}

function Test-SameOrUnder([string]$path, [string]$root) {
    $path -ieq $root -or $path.StartsWith($root + '\', [System.StringComparison]::OrdinalIgnoreCase)
}

# Refuses drive roots and well-known system or profile folders as install or data folder.
function Assert-SafeFolder([string]$raw, [string]$full, [string]$what) {
    $bad = $raw.Trim() -match '^[A-Za-z]:\\?$' -or $full -match '^[A-Za-z]:$' -or
           ([System.IO.Path]::GetPathRoot($full + '\')).TrimEnd('\') -ieq $full
    $protected = @($env:USERPROFILE, $env:LOCALAPPDATA, (Join-Path $env:LOCALAPPDATA 'Programs'), $env:APPDATA,
                   $env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramData, $env:SystemRoot, $env:TEMP) |
                 Where-Object { $_ } | ForEach-Object { [System.IO.Path]::GetFullPath($_).TrimEnd('\') }
    if ($bad -or @($protected | Where-Object { $_ -ieq $full }).Count -gt 0) {
        $shown = if ($raw.Trim().TrimEnd('\') -ieq $full) { $full } else { "'$raw' ($full)" }
        throw "Không dùng $shown làm $what (ổ đĩa gốc hoặc thư mục hệ thống/hồ sơ người dùng). Hãy chọn một thư mục riêng cho KhaiUSAGE."
    }
}

# KhaiUSAGE processes started from one of $dirs (other copies, such as the owner's own install, are left alone).
function Get-AppProcesses([string[]]$dirs) {
    @(Get-Process -Name 'KhaiUSAGE' -ErrorAction SilentlyContinue | Where-Object {
        $path = $null
        try { $path = $_.Path } catch { }
        if (-not $path) { return $false }
        $dir = [System.IO.Path]::GetFullPath((Split-Path -Parent $path)).TrimEnd('\')
        @($dirs | Where-Object { $_ -ieq $dir }).Count -gt 0
    })
}

# Runs a KhaiUSAGE.exe mode and waits for it (the exe is a GUI program: piping makes PowerShell wait).
function Invoke-App([string]$exe, [string[]]$arguments) {
    & $exe @arguments | Out-Null
    $LASTEXITCODE
}

# Asks the running KhaiUSAGE to exit (--exit, sent with this package's exe), waits for the process, then asks the
# user. Never kills it.
function Stop-RunningApp([string]$exitExe, [string[]]$dirs, [string[]]$dataArgs) {
    $procs = Get-AppProcesses $dirs
    if ($procs.Count -eq 0) { return $true }
    Write-Note ("KhaiUSAGE đang chạy (PID {0}); đang yêu cầu thoát..." -f (($procs | ForEach-Object { $_.Id }) -join ', '))
    $code = Invoke-App $exitExe (@('--exit') + $dataArgs)
    if ($code -eq 0) { $procs | Wait-Process -Timeout 15 -ErrorAction SilentlyContinue }
    if ((Get-AppProcesses $dirs).Count -eq 0) { Write-Note 'KhaiUSAGE đã thoát.'; return $true }
    if (-not $NoPause) {
        Write-Warn 'KhaiUSAGE chưa tự thoát được. Hãy bấm chuột phải vào biểu tượng KhaiUSAGE ở khay hệ thống (góc phải thanh tác vụ), chọn Exit, rồi bấm Enter ở đây.'
        Read-Host | Out-Null
        if ((Get-AppProcesses $dirs).Count -eq 0) { Write-Note 'KhaiUSAGE đã thoát.'; return $true }
    }
    return $false
}

# Reads and prints the --install/--uninstall report; $null when it is missing or not a report of $action.
function Show-Report([string]$resultPath, [string]$action) {
    if (-not (Test-Path -LiteralPath $resultPath)) { return $null }
    try { $report = Get-Content -LiteralPath $resultPath -Raw -Encoding UTF8 | ConvertFrom-Json } catch { return $null }
    if (-not $report -or $report.action -ne $action -or @($report.steps).Count -eq 0) { return $null }
    foreach ($s in @($report.steps)) {
        $label = if ($StepLabels.ContainsKey([string]$s.name)) { $StepLabels[[string]$s.name] } else { [string]$s.name }
        $outcome = [string]$s.outcome
        $tag = if ($OutcomeLabels.ContainsKey($outcome)) { $OutcomeLabels[$outcome] } else { "[$outcome]" }
        $color = if ($OutcomeColors.ContainsKey($outcome)) { $OutcomeColors[$outcome] } else { 'Gray' }
        Write-Host ('   {0,-9} {1}: {2}' -f $tag, $label, $s.message) -ForegroundColor $color
    }
    return $report
}

function New-Shortcut([string]$path, [string]$target, [string]$workDir, [string]$icon, [string]$description) {
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($path)
    $link.TargetPath = $target
    $link.WorkingDirectory = $workDir
    $link.IconLocation = "$icon,0"
    $link.Description = $description
    $link.Save()
}

function Invoke-Setup {
    Write-Host 'KhaiUSAGE - cài đặt' -ForegroundColor Cyan

    # 1. Checks.
    if ($script:UnknownArgs.Count -gt 0) {
        throw "Tham số không hợp lệ: $($script:UnknownArgs -join ' '). Dùng: setup.cmd [-InstallDir <thư mục>] [-NoShortcuts] [-NoLaunch] [-NoPause]"
    }
    if (-not [Environment]::Is64BitOperatingSystem) { throw 'KhaiUSAGE cần Windows 64-bit (x64).' }
    $groups = (whoami /groups) -join "`n"
    if ($groups -match 'S-1-16-12288|S-1-16-16384') {
        throw 'Setup đang chạy bằng quyền Administrator. Hãy đóng cửa sổ này và bấm đúp setup.cmd bình thường (không chọn "Run as administrator"): KhaiUSAGE cài cho riêng tài khoản của bạn, không cần quyền quản trị.'
    }

    # The package must be complete: the copy below mirrors app\ and would otherwise leave a broken install.
    $packageRoot = Get-FullPath (Split-Path -Parent $PSScriptRoot)
    $appSrc = Join-Path $packageRoot 'app'
    $newExe = Join-Path $appSrc 'KhaiUSAGE.exe'
    $required = 'app\KhaiUSAGE.exe', 'app\KhaiUSAGE.Collector.exe', 'app\mod\.claude-plugin\marketplace.json',
                'app\mod\khaiusage-feed\hooks\register.ts', 'uninstall.cmd', 'scripts\uninstall.ps1'
    $missing = @($required | Where-Object { -not (Test-Path -LiteralPath (Join-Path $packageRoot $_)) })
    if ($missing.Count -gt 0) {
        throw "Gói cài đặt thiếu file ($($missing -join ', ')). Hãy giải nén toàn bộ file zip (chuột phải → Extract All) rồi chạy setup.cmd trong thư mục đã giải nén; nếu vẫn thiếu, tải lại zip."
    }

    $defaultInstall = Get-FullPath (Join-Path $env:LOCALAPPDATA 'Programs\KhaiUSAGE')
    $installRaw = if ($InstallDir) { $InstallDir } else { $defaultInstall }
    $installFull = Get-FullPath $installRaw
    Assert-SafeFolder $installRaw $installFull 'thư mục cài'
    $dataArgs = @()
    if ($DataDir) {
        if ($installFull -ieq $defaultInstall) {
            throw 'Chế độ thử (-DataDir) không ghi vào thư mục cài thật. Hãy chỉ rõ thư mục cài thử bằng -InstallDir.'
        }
        $dataFull = Get-FullPath $DataDir
        Assert-SafeFolder $DataDir $dataFull 'thư mục dữ liệu'
        $dataArgs = @('--data-dir', $dataFull)
        # Test mode never touches the real Start Menu.
        $script:NoShortcuts = $true
        Write-Warn "Chế độ thử: dữ liệu ở $dataFull; không đụng mod Claude Code, khởi động cùng Windows và Start Menu."
    } else {
        $dataFull = Get-FullPath (Join-Path $env:LOCALAPPDATA 'KhaiUSAGE')
    }
    if ((Test-SameOrUnder $installFull $packageRoot) -or (Test-SameOrUnder $packageRoot $installFull)) {
        throw "Thư mục cài ($installFull) không được trùng hoặc nằm trong thư mục giải nén ($packageRoot)."
    }
    # The install folder is mirrored on every upgrade: data inside it would be wiped.
    if ((Test-SameOrUnder $installFull $dataFull) -or (Test-SameOrUnder $dataFull $installFull)) {
        throw "Thư mục cài ($installFull) không được trùng hoặc lồng với thư mục dữ liệu ($dataFull)."
    }
    if ((Test-Path -LiteralPath $installFull) -and
        @(Get-ChildItem -LiteralPath $installFull -Force).Count -gt 0 -and
        -not (Test-Path -LiteralPath (Join-Path $installFull 'KhaiUSAGE.exe'))) {
        throw "Thư mục $installFull đã có file khác và không phải thư mục cài KhaiUSAGE; setup không ghi đè. Hãy chọn thư mục khác (-InstallDir)."
    }

    # "1.0.0+<sha>" -> "1.0.0 (abcdef1)", like the Settings window.
    $version = (Get-Item -LiteralPath $newExe).VersionInfo.ProductVersion -replace '\+([0-9a-fA-F]{7})[0-9a-fA-F]*$', ' ($1)'
    Write-Note "Phiên bản: $version"
    Write-Note "Thư mục cài: $installFull"

    # 2. Mark-of-the-Web: unblock the package's own files before they are copied (and run).
    Write-Step 'Bỏ chặn file tải từ Internet'
    try {
        Get-ChildItem -LiteralPath $packageRoot -Recurse -File | Unblock-File
        Write-Note 'Xong.'
    } catch {
        Write-Warn "Không bỏ chặn được trong thư mục giải nén ($($_.Exception.Message)); sẽ bỏ chặn sau khi chép."
    }

    # 3. A running KhaiUSAGE (installed copy, or one started from this package) must exit before files are replaced.
    #    The exit request goes through this package's exe: an older installed exe may not know --exit.
    Write-Step 'Kiểm tra KhaiUSAGE đang chạy'
    if (-not (Stop-RunningApp $newExe @($installFull, $appSrc) $dataArgs)) {
        throw 'KhaiUSAGE vẫn đang chạy nên chưa thể cập nhật file. Hãy thoát KhaiUSAGE (chuột phải biểu tượng ở khay hệ thống → Exit) rồi chạy lại setup.cmd.'
    }
    Write-Note 'Không còn KhaiUSAGE nào chạy từ thư mục cài.'

    # 4. Mirror app\ into the install folder (stale files are removed), then add the uninstaller. The uninstaller
    #    is excluded from the purge, so a copy that fails half-way still leaves a removable install.
    Write-Step 'Chép chương trình'
    $log = robocopy $appSrc $installFull /MIR /XF uninstall.cmd /XD scripts /R:3 /W:1 /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) {
        $log | ForEach-Object { Write-Warn $_ }
        throw "Chép file vào $installFull thất bại (robocopy exit $LASTEXITCODE). Bản cài có thể chưa đầy đủ: hãy đóng các chương trình đang mở file trong thư mục đó rồi chạy lại setup.cmd."
    }
    New-Item -ItemType Directory -Force -Path (Join-Path $installFull 'scripts') | Out-Null
    Copy-Item -LiteralPath (Join-Path $packageRoot 'uninstall.cmd') -Destination $installFull -Force
    Copy-Item -LiteralPath (Join-Path $packageRoot 'scripts\uninstall.ps1') -Destination (Join-Path $installFull 'scripts') -Force
    Get-ChildItem -LiteralPath $installFull -Recurse -File | Unblock-File
    $installedExe = Join-Path $installFull 'KhaiUSAGE.exe'
    # Setup modes are only ever run on the exe of this package.
    if ((Get-FileHash -LiteralPath $installedExe).Hash -ne (Get-FileHash -LiteralPath $newExe).Hash) {
        throw "KhaiUSAGE.exe trong $installFull không khớp với bản trong gói. Hãy chạy lại setup.cmd."
    }
    Write-Note "Đã chép vào $installFull"

    # 5. Start Menu shortcuts (per user; never in test mode).
    if (-not $script:NoShortcuts) {
        Write-Step 'Tạo shortcut trong Start Menu'
        $menuDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'KhaiUSAGE'
        New-Item -ItemType Directory -Force -Path $menuDir | Out-Null
        New-Shortcut (Join-Path $menuDir 'KhaiUSAGE.lnk') $installedExe $installFull $installedExe 'KhaiUSAGE: quota Claude trên khay hệ thống'
        # Working folder outside the install folder, so the uninstaller's console does not hold it open.
        New-Shortcut (Join-Path $menuDir 'Uninstall KhaiUSAGE.lnk') (Join-Path $installFull 'uninstall.cmd') $env:USERPROFILE $installedExe 'Gỡ KhaiUSAGE'
        Write-Note "Đã tạo: $menuDir"
    }

    # 6. The app does the rest: mod, start with Windows, install marker.
    Write-Step 'Thiết lập (KhaiUSAGE.exe --install)'
    Write-Note 'Đang cấu hình (có thể mất 1–2 phút)…'
    $resultPath = Join-Path $env:TEMP ('KhaiUSAGE-setup-' + [guid]::NewGuid().ToString('N') + '.json')
    try {
        $code = Invoke-App $installedExe (@('--install', '--result', $resultPath) + $dataArgs)
        $report = Show-Report $resultPath 'install'
    } finally {
        Remove-Item -LiteralPath $resultPath -Force -ErrorAction SilentlyContinue
    }
    if ($null -eq $report) {
        $script:ExitCode = 2
        Write-Host "   [LỖI]     KhaiUSAGE.exe --install không trả kết quả (exit $code). Xem crash.log trong $dataFull, rồi chạy lại setup.cmd." -ForegroundColor Red
    } elseif ($code -ne 0) {
        $script:ExitCode = 2
    }
    $modStep = @($report.steps | Where-Object { $_.name -eq 'mod' })[0]
    $statusStep = @($report.steps | Where-Object { $_.name -eq 'statusline' })[0]

    # 7. Start the app.
    if (-not $NoLaunch) {
        Write-Step 'Mở KhaiUSAGE'
        if ($DataDir) {
            Start-Process -FilePath $installedExe -WorkingDirectory $installFull -ArgumentList ('--data-dir "' + $dataFull + '"')
        } else {
            Start-Process -FilePath $installedExe -WorkingDirectory $installFull
        }
        Write-Note 'KhaiUSAGE đang chạy: biểu tượng ở khay hệ thống (bấm mũi tên ^ cạnh đồng hồ nếu không thấy).'
    }

    # Summary.
    Write-Step 'Tóm tắt'
    if ($script:ExitCode -eq 0) {
        Write-Host "   Đã cài KhaiUSAGE $version vào $installFull." -ForegroundColor Green
    } else {
        Write-Host "   Đã chép KhaiUSAGE $version vào $installFull, nhưng có bước bị lỗi (xem dòng [LỖI] ở trên)." -ForegroundColor Red
    }
    if ($modStep -and ($modStep.outcome -eq 'Failed' -or $modStep.message -match 'not found|too old')) {
        Write-Warn 'Mod Claude Code chưa nối, nên KhaiUSAGE chưa nhận được số liệu quota.'
        Write-Warn 'Cách nối sau: mở Claude Desktop, vào tab Code một lần (để Claude Desktop tải Claude Code), rồi chạy lại setup.cmd hoặc mở KhaiUSAGE → Settings → Claude Code → Install mod.'
    } elseif ($modStep -and $modStep.outcome -eq 'Ok') {
        Write-Note 'Mở phiên Claude Code mới (hoặc gõ /reload-plugins) để mod bắt đầu gửi số liệu.'
    }
    if ($statusStep -and $statusStep.outcome -eq 'Skipped') {
        Write-Warn 'Claude Code vẫn đặt statusLine KhaiUSAGE cũ: mở KhaiUSAGE → Settings → Claude Code → Disconnect để bỏ.'
    }
    Write-Note 'Gỡ cài đặt: Start Menu → KhaiUSAGE → Uninstall KhaiUSAGE, hoặc chạy uninstall.cmd trong thư mục cài.'
}

try {
    Invoke-Setup
} catch {
    $script:ExitCode = 1
    Write-Host ''
    Write-Host "LỖI: $($_.Exception.Message)" -ForegroundColor Red
} finally {
    if (-not $NoPause) {
        Write-Host ''
        Read-Host 'Bấm Enter để đóng cửa sổ này' | Out-Null
    }
    if ($previousEncoding) { try { [Console]::OutputEncoding = $previousEncoding } catch { } }
    # Tells setup.cmd that this script ran to its end (and showed its own messages), so it does not pause again.
    if ($env:KHAIUSAGE_DONE_FLAG) { try { [System.IO.File]::WriteAllText($env:KHAIUSAGE_DONE_FLAG, 'done') } catch { } }
}
exit $script:ExitCode
