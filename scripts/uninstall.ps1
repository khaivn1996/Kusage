# KhaiUSAGE uninstall (spec §7.4). Started by uninstall.cmd (zip folder or install folder):
#   powershell.exe -NoProfile -ExecutionPolicy Bypass -File ...
# Asks KhaiUSAGE to exit (never kills it), lets KhaiUSAGE.exe --uninstall undo what it set up (mod, statusLine,
# start with Windows), removes the Start Menu shortcuts and the install folder. The data folder is kept unless
# -RemoveData is given or the user answers y, and is only deleted when it holds nothing but KhaiUSAGE files.
#   -InstallDir   program folder (default: the folder this script was installed into, when it runs from
#                 <install folder>\scripts; otherwise %LOCALAPPDATA%\Programs\KhaiUSAGE)
#   -DataDir      test mode: passed to the app as --data-dir; also the data folder offered for removal
#                 (default %LOCALAPPDATA%\KhaiUSAGE). Test mode leaves the Start Menu alone.
#   -RemoveData / -KeepData   decide about the data folder without asking
#   -NoShortcuts  leave the Start Menu alone   -NoPause  no questions (data kept), no "press Enter" at the end
#   -CleanupFolder, -WaitForPids  internal: set when the script relaunches itself from %TEMP% (the copy's folder;
#                 the processes that keep the install folder open until the window closes)
# Not an advanced script on purpose: unknown arguments land in $args and are reported (with the pause) instead of
# failing before the script runs.
param(
    [string]$InstallDir,
    [string]$DataDir,
    [switch]$RemoveData,
    [switch]$KeepData,
    [switch]$NoShortcuts,
    [switch]$NoPause,
    [string]$CleanupFolder,
    [string]$WaitForPids
)

$ErrorActionPreference = 'Stop'
$script:ExitCode = 0
$script:CleanupDeferred = $false
$script:Relaunched = $false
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
$UpgradeFirst = 'Hãy chạy setup.cmd của bản KhaiUSAGE mới (để nâng cấp bản đang cài) rồi chạy lại uninstall.cmd trong thư mục cài.'
# Same values as ClaudeModInstaller.PluginId / MarketplaceName.
$PluginId = 'khaiusage-feed@khaiusage'
$MarketplaceName = 'khaiusage'
$ManualModRemoval = "'claude plugin uninstall $PluginId' và 'claude plugin marketplace remove $MarketplaceName'"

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
        throw "Không dùng $shown làm $what (ổ đĩa gốc hoặc thư mục hệ thống/hồ sơ người dùng); không gỡ gì."
    }
}

# True when the data folder is empty or holds only what KhaiUSAGE writes there (AppSettingsStore, SnapshotStore,
# NotifyStateStore, SetupRunner marker, overlay debug state, CrashLog, AtomicFile temp files, Claude backups).
function Test-OurDataFolder([string]$dir) {
    $tmp = '^[^\\]+\.[0-9a-fA-F]{32}\.tmp$'
    $known = 'settings.json', 'usage.json', 'notify-state.json', 'install-marker.json', 'overlay-state.txt',
             'crash.log', 'crash.log.1'
    foreach ($item in @(Get-ChildItem -LiteralPath $dir -Force)) {
        if ($item.PSIsContainer) {
            if ($item.Name -ine 'backups') { return $false }
            foreach ($b in @(Get-ChildItem -LiteralPath $item.FullName -Force)) {
                if ($b.PSIsContainer -or -not ($b.Name -match '^claude-settings\..+\.json$' -or $b.Name -match $tmp)) { return $false }
            }
        } elseif (-not (@($known | Where-Object { $_ -ieq $item.Name }).Count -gt 0 -or $item.Name -match $tmp)) {
            return $false
        }
    }
    return $true
}

function Get-AppProcesses([string]$dir) {
    @(Get-Process -Name 'KhaiUSAGE' -ErrorAction SilentlyContinue | Where-Object {
        $path = $null
        try { $path = $_.Path } catch { }
        $path -and ([System.IO.Path]::GetFullPath((Split-Path -Parent $path)).TrimEnd('\') -ieq $dir)
    })
}

# Runs a KhaiUSAGE.exe mode and waits for it (the exe is a GUI program: piping makes PowerShell wait).
function Invoke-App([string]$exe, [string[]]$arguments) {
    & $exe @arguments | Out-Null
    $LASTEXITCODE
}

# Asks the running KhaiUSAGE to exit (--exit), waits for the process, then asks the user. Never kills it.
function Stop-RunningApp([string]$exe, [string]$dir, [string[]]$dataArgs) {
    $procs = Get-AppProcesses $dir
    if ($procs.Count -eq 0) { return $true }
    Write-Note ("KhaiUSAGE đang chạy (PID {0}); đang yêu cầu thoát..." -f (($procs | ForEach-Object { $_.Id }) -join ', '))
    $code = Invoke-App $exe (@('--exit') + $dataArgs)
    if ($code -eq 0) { $procs | Wait-Process -Timeout 15 -ErrorAction SilentlyContinue }
    if ((Get-AppProcesses $dir).Count -eq 0) { Write-Note 'KhaiUSAGE đã thoát.'; return $true }
    if (-not $NoPause) {
        Write-Warn 'KhaiUSAGE chưa tự thoát được. Hãy bấm chuột phải vào biểu tượng KhaiUSAGE ở khay hệ thống (góc phải thanh tác vụ), chọn Exit, rồi bấm Enter ở đây.'
        Read-Host | Out-Null
        if ((Get-AppProcesses $dir).Count -eq 0) { Write-Note 'KhaiUSAGE đã thoát.'; return $true }
    }
    return $false
}

# Reads and prints the --uninstall report; $null when it is missing or not an uninstall report.
function Show-Report([string]$resultPath) {
    if (-not (Test-Path -LiteralPath $resultPath)) { return $null }
    try { $report = Get-Content -LiteralPath $resultPath -Raw -Encoding UTF8 | ConvertFrom-Json } catch { return $null }
    if (-not $report -or $report.action -ne 'uninstall' -or @($report.steps).Count -eq 0) { return $null }
    foreach ($s in @($report.steps)) {
        $label = if ($StepLabels.ContainsKey([string]$s.name)) { $StepLabels[[string]$s.name] } else { [string]$s.name }
        $outcome = [string]$s.outcome
        $tag = if ($OutcomeLabels.ContainsKey($outcome)) { $OutcomeLabels[$outcome] } else { "[$outcome]" }
        $color = if ($OutcomeColors.ContainsKey($outcome)) { $OutcomeColors[$outcome] } else { 'Gray' }
        Write-Host ('   {0,-9} {1}: {2}' -f $tag, $label, $s.message) -ForegroundColor $color
    }
    return $report
}

# Sorts the --uninstall report into what was undone and what is left. Blocked lists the mod/statusLine steps that
# failed: the install folder must then stay, since Claude Code would keep pointing at it.
function Get-ReportSummary($report) {
    $result = [pscustomobject]@{
        Removed   = New-Object System.Collections.Generic.List[string]
        Remaining = New-Object System.Collections.Generic.List[string]
        Blocked   = New-Object System.Collections.Generic.List[string]
    }
    foreach ($s in @($report.steps)) {
        $outcome = [string]$s.outcome
        $message = [string]$s.message
        # Steps with nothing to undo ("none", "not installed", another copy's statusLine) are not listed.
        if ($outcome -eq 'Ok' -and $message -match '^(none|not installed)') { continue }
        $label = if ($StepLabels.ContainsKey([string]$s.name)) { $StepLabels[[string]$s.name] } else { [string]$s.name }
        if ($outcome -eq 'Ok' -and $message -notmatch '^not checked') {
            $result.Removed.Add("${label}: $message")
        } else {
            $result.Remaining.Add("${label}: $message")
        }
        if ($outcome -eq 'Failed' -and @('mod', 'statusline') -contains [string]$s.name) { $result.Blocked.Add($label) }
    }
    return $result
}

# Removes folders that cannot be deleted yet: a hidden PowerShell waits for $pids (at most 10 minutes), then
# retries every 2 s for up to 10 minutes.
function Start-DeferredRemoval([string[]]$paths, [int[]]$pids) {
    $quoted = ($paths | ForEach-Object { "'" + ($_ -replace "'", "''") + "'" }) -join ','
    $wait = if ($pids.Count -gt 0) { "Wait-Process -Id $($pids -join ',') -Timeout 600 -ErrorAction SilentlyContinue; " } else { '' }
    $command = $wait + "`$paths = @($quoted); for (`$i = 0; `$i -lt 300; `$i++) { " +
        "`$left = @(`$paths | Where-Object { Test-Path -LiteralPath `$_ }); if (`$left.Count -eq 0) { break }; " +
        "`$left | ForEach-Object { Remove-Item -LiteralPath `$_ -Recurse -Force -ErrorAction SilentlyContinue }; Start-Sleep -Seconds 2 }"
    $encoded = [Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($command))
    Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -WindowStyle Hidden -WorkingDirectory $env:TEMP `
        -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encoded
}

# Resolves and checks every path while the working folder is still the caller's (relative paths stay correct).
function Resolve-Paths {
    if ($script:UnknownArgs.Count -gt 0) {
        throw "Tham số không hợp lệ: $($script:UnknownArgs -join ' '). Dùng: uninstall.cmd [-InstallDir <thư mục>] [-RemoveData|-KeepData] [-NoShortcuts] [-NoPause]"
    }
    if ($RemoveData -and $KeepData) { throw 'Chỉ dùng một trong hai: -RemoveData hoặc -KeepData.' }

    $script:DefaultInstall = Get-FullPath (Join-Path $env:LOCALAPPDATA 'Programs\KhaiUSAGE')
    $installRaw = $InstallDir
    if (-not $installRaw) {
        # uninstall.cmd in an install folder removes that install, not the default one.
        $scriptParent = Split-Path -Parent $PSScriptRoot
        $installRaw = if (Test-Path -LiteralPath (Join-Path $scriptParent 'KhaiUSAGE.exe')) { $scriptParent } else { $script:DefaultInstall }
    }
    $script:InstallFull = Get-FullPath $installRaw
    Assert-SafeFolder $installRaw $script:InstallFull 'thư mục cài'

    $script:DataArgs = @()
    if ($DataDir) {
        $script:DataFull = Get-FullPath $DataDir
        Assert-SafeFolder $DataDir $script:DataFull 'thư mục dữ liệu'
        $script:DataArgs = @('--data-dir', $script:DataFull)
        # Test mode never touches the real Start Menu.
        $script:NoShortcuts = $true
    } else {
        $script:DataFull = Get-FullPath (Join-Path $env:LOCALAPPDATA 'KhaiUSAGE')
    }
}

# Running from inside the install folder (its uninstall.cmd): continue from a copy in %TEMP%, in the same window,
# with the working folder moved out of the install folder. This process and the console of uninstall.cmd (which
# may have the install folder as working folder, and reads uninstall.cmd again after PowerShell returns) are
# passed on, so the copy leaves uninstall.cmd and the folder itself until they have exited.
# Returns the powershell.exe arguments; the caller runs it at script level, so its output is not captured.
function New-SelfCopy {
    $temp = Join-Path $env:TEMP ('KhaiUSAGE-uninstall-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $temp | Out-Null
    $copy = Join-Path $temp 'uninstall.ps1'
    Copy-Item -LiteralPath $PSCommandPath -Destination $copy
    $waitFor = @($PID)
    try {
        $parentId = (Get-CimInstance Win32_Process -Filter "ProcessId=$PID").ParentProcessId
        $parent = Get-CimInstance Win32_Process -Filter "ProcessId=$parentId"
        if ($parent -and $parent.Name -ieq 'cmd.exe') { $waitFor += $parentId }
    } catch { }
    # Paths are passed already resolved, so the change of working folder below cannot alter them.
    $forward = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $copy, '-InstallDir', $script:InstallFull,
                 '-CleanupFolder', $temp, '-WaitForPids', ($waitFor -join ','))
    if ($DataDir) { $forward += @('-DataDir', $script:DataFull) }
    if ($RemoveData) { $forward += '-RemoveData' }
    if ($KeepData) { $forward += '-KeepData' }
    if ($script:NoShortcuts) { $forward += '-NoShortcuts' }
    if ($NoPause) { $forward += '-NoPause' }
    return ,$forward
}

function Invoke-Uninstall {
    $installFull = $script:InstallFull
    $dataFull = $script:DataFull
    $dataArgs = $script:DataArgs
    $removed = New-Object System.Collections.Generic.List[string]
    $remaining = New-Object System.Collections.Generic.List[string]

    $groups = (whoami /groups) -join "`n"
    if ($groups -match 'S-1-16-12288|S-1-16-16384') {
        throw 'Uninstall đang chạy bằng quyền Administrator. Hãy đóng cửa sổ này và chạy uninstall.cmd bình thường (không chọn "Run as administrator").'
    }
    if ($DataDir) { Write-Warn "Chế độ thử: dữ liệu ở $dataFull; không đụng mod Claude Code, khởi động cùng Windows và Start Menu." }
    Write-Note "Thư mục cài: $installFull"
    if ($DataDir -and $installFull -ieq $script:DefaultInstall) {
        throw 'Chế độ thử (-DataDir) không gỡ thư mục cài thật. Hãy chỉ rõ thư mục cài thử bằng -InstallDir.'
    }
    if ((Test-SameOrUnder $dataFull $installFull) -or (Test-SameOrUnder $installFull $dataFull)) {
        throw "Thư mục dữ liệu ($dataFull) không được trùng hoặc lồng với thư mục cài ($installFull)."
    }

    # What is in the install folder decides what may run. Only setup of 1.0.0+ puts uninstall.cmd and
    # scripts\uninstall.ps1 there; an older KhaiUSAGE.exe does not know the setup modes (it would just start).
    $exe = Join-Path $installFull 'KhaiUSAGE.exe'
    $installExists = Test-Path -LiteralPath $installFull
    $hasExe = Test-Path -LiteralPath $exe
    $hasScripts = (Test-Path -LiteralPath (Join-Path $installFull 'uninstall.cmd')) -and
                  (Test-Path -LiteralPath (Join-Path $installFull 'scripts\uninstall.ps1'))
    $isEmpty = $installExists -and @(Get-ChildItem -LiteralPath $installFull -Force).Count -eq 0
    if ($installExists -and -not $isEmpty) {
        if ($hasExe -and -not $hasScripts) {
            throw "KhaiUSAGE trong $installFull là bản cũ (trước 1.0.0) hoặc chưa cài xong, chưa gỡ tự động được; không gỡ gì. $UpgradeFirst"
        }
        if (-not $hasExe -and $hasScripts) {
            throw "Thư mục $installFull thiếu KhaiUSAGE.exe nên không gỡ được mod và khởi động cùng Windows; không xóa gì. $UpgradeFirst"
        }
        if (-not $hasExe) {
            throw "Thư mục $installFull không giống thư mục cài KhaiUSAGE (không có KhaiUSAGE.exe); không xóa gì."
        }
    }
    $canRun = $installExists -and $hasExe -and $hasScripts

    if ($canRun) {
        # 1. Exit the running app.
        Write-Step 'Kiểm tra KhaiUSAGE đang chạy'
        if (-not (Stop-RunningApp $exe $installFull $dataArgs)) {
            throw 'KhaiUSAGE vẫn đang chạy nên chưa thể gỡ. Hãy thoát KhaiUSAGE (chuột phải biểu tượng ở khay hệ thống → Exit) rồi chạy lại uninstall.cmd.'
        }
        Write-Note 'Không còn KhaiUSAGE nào chạy từ thư mục cài.'

        # 2. The app undoes what it set up. Without its report nothing is deleted: the mod and start with Windows
        #    would otherwise keep pointing at a folder that no longer exists.
        Write-Step 'Gỡ thiết lập (KhaiUSAGE.exe --uninstall)'
        $resultPath = Join-Path $env:TEMP ('KhaiUSAGE-uninstall-' + [guid]::NewGuid().ToString('N') + '.json')
        try {
            $code = Invoke-App $exe (@('--uninstall', '--result', $resultPath) + $dataArgs)
            $report = Show-Report $resultPath
        } finally {
            Remove-Item -LiteralPath $resultPath -Force -ErrorAction SilentlyContinue
        }
        if ($null -eq $report) {
            throw "KhaiUSAGE.exe --uninstall không trả kết quả (exit $code), nên chưa xóa gì. Xem crash.log trong $dataFull. $UpgradeFirst"
        }
        if ($code -ne 0) { $script:ExitCode = 2 }
        $summary = Get-ReportSummary $report
        foreach ($line in $summary.Removed) { $removed.Add($line) }
        foreach ($line in $summary.Remaining) { $remaining.Add($line) }
        if ($summary.Blocked.Count -gt 0) {
            # Claude Code still points at this folder: keep it (and the shortcuts) so uninstall can run again.
            $script:ExitCode = 2
            Write-Step 'Chưa xóa thư mục cài'
            Write-Host "   [LỖI]     Không gỡ xong: $($summary.Blocked -join ', ') (xem dòng [LỖI] ở trên)." -ForegroundColor Red
            Write-Warn "Giữ lại $installFull và shortcut Start Menu, vì Claude Code có thể vẫn trỏ vào thư mục này."
            Write-Warn 'Hãy đóng Claude Code/Claude Desktop rồi chạy lại uninstall.cmd sau (chạy lại nhiều lần cũng không sao).'
            Write-Warn "Nếu vẫn lỗi, gỡ mod bằng tay trong terminal: $ManualModRemoval; statusLine cũ: KhaiUSAGE → Settings → Claude Code → Disconnect."
            $remaining.Add("Thư mục cài $installFull và shortcut Start Menu (giữ lại; chạy lại uninstall.cmd sau)")
            $remaining.Add("Dữ liệu $dataFull (chưa đụng tới; sẽ hỏi lại khi chạy uninstall lần sau)")
            Write-Summary $removed $remaining $true
            return
        }
    } elseif (-not $installExists) {
        Write-Warn "Không có thư mục cài $installFull."
        $remaining.Add("Mod Claude Code / khởi động cùng Windows: không kiểm tra được (không có bản cài). Nếu còn: $ManualModRemoval, và tắt KhaiUSAGE trong Task Manager → Startup apps.")
    }

    # 3. Start Menu shortcuts (never in test mode) and the install folder.
    if (-not $script:NoShortcuts) {
        Write-Step 'Xóa shortcut trong Start Menu'
        $menuDir = Join-Path ([Environment]::GetFolderPath('Programs')) 'KhaiUSAGE'
        foreach ($name in 'KhaiUSAGE.lnk', 'Uninstall KhaiUSAGE.lnk') {
            $link = Join-Path $menuDir $name
            if (Test-Path -LiteralPath $link) { Remove-Item -LiteralPath $link -Force }
        }
        if ((Test-Path -LiteralPath $menuDir) -and @(Get-ChildItem -LiteralPath $menuDir -Force).Count -eq 0) {
            Remove-Item -LiteralPath $menuDir -Force
        }
        $removed.Add('Shortcut Start Menu')
        Write-Note 'Xong.'
    }

    if ($installExists) {
        Write-Step 'Xóa thư mục cài'
        $launchers = @()
        if ($WaitForPids) { $launchers = @($WaitForPids -split ',' | Where-Object { $_ -match '^\d+$' } | ForEach-Object { [int]$_ }) }
        try {
            if ($launchers.Count -gt 0) {
                # uninstall.cmd is still being run by its console: everything else goes now.
                Get-ChildItem -LiteralPath $installFull -Force | Where-Object { $_.Name -ine 'uninstall.cmd' } |
                    Remove-Item -Recurse -Force
            } else {
                Remove-Item -LiteralPath $installFull -Recurse -Force
            }
        } catch {
            # A file still in use (for example a Collector run that is just ending): retried below.
        }
        if (Test-Path -LiteralPath $installFull) {
            $deferred = @($installFull)
            if ($CleanupFolder) { $deferred += $CleanupFolder }
            Start-DeferredRemoval $deferred $launchers
            $script:CleanupDeferred = $true
            Write-Note "Phần còn lại của $installFull sẽ được xóa ngay sau khi cửa sổ này đóng."
        } else {
            Write-Note "Đã xóa $installFull"
        }
        $removed.Add("Thư mục cài $installFull")
    }

    # 4. Data folder: kept unless the user chooses otherwise, and only deleted when it holds KhaiUSAGE files alone.
    Write-Step 'Dữ liệu KhaiUSAGE'
    if (Test-Path -LiteralPath $dataFull) {
        $remove = $false
        if ($RemoveData) {
            $remove = $true
        } elseif (-not $KeepData -and -not $NoPause) {
            Write-Note "Thư mục dữ liệu: $dataFull"
            Write-Note '(số liệu quota, cài đặt, bản sao lưu cấu hình Claude Code, crash.log)'
            $answer = Read-Host '   Xóa luôn dữ liệu này? Gõ y rồi Enter để xóa; chỉ bấm Enter để giữ lại [y/N]'
            $remove = "$answer".Trim() -match '^(y|yes|c|co|có)$'
        }
        if ($remove -and -not (Test-OurDataFolder $dataFull)) {
            $script:ExitCode = 2
            Write-Host "   [LỖI]     $dataFull có file không phải của KhaiUSAGE nên không xóa. Xóa tay nếu chắc chắn." -ForegroundColor Red
            $remaining.Add("Dữ liệu $dataFull (có file lạ, không xóa)")
        } elseif ($remove) {
            try {
                Remove-Item -LiteralPath $dataFull -Recurse -Force
                Write-Note "Đã xóa $dataFull"
                $removed.Add("Dữ liệu $dataFull")
            } catch {
                $script:ExitCode = 2
                Write-Host "   [LỖI]     Không xóa hết được $dataFull ($($_.Exception.Message))." -ForegroundColor Red
                $remaining.Add("Dữ liệu $dataFull (xóa chưa hết)")
            }
        } else {
            Write-Note "Giữ lại $dataFull"
            $remaining.Add("Dữ liệu $dataFull (giữ lại; xóa tay nếu không cần nữa)")
        }
    } else {
        Write-Note "Không có $dataFull."
    }

    # 5. Summary.
    Write-Summary $removed $remaining $false
}

function Write-Summary($removed, $remaining, [bool]$blocked) {
    Write-Step 'Tóm tắt'
    if ($blocked) {
        Write-Host '   Chưa gỡ xong KhaiUSAGE (xem dòng [LỖI] ở trên); chạy lại uninstall.cmd sau.' -ForegroundColor Red
    } elseif ($script:ExitCode -eq 0) {
        Write-Host '   Đã gỡ KhaiUSAGE.' -ForegroundColor Green
    } else {
        Write-Host '   Đã gỡ KhaiUSAGE, nhưng có bước bị lỗi (xem dòng [LỖI] ở trên).' -ForegroundColor Red
    }
    if ($removed.Count -gt 0) {
        Write-Note 'Đã gỡ:'
        foreach ($line in $removed) { Write-Note "  - $line" }
    }
    if ($remaining.Count -gt 0) {
        Write-Note 'Còn lại:'
        foreach ($line in $remaining) { Write-Note "  - $line" }
    }
}

try {
    # A relaunched copy (-CleanupFolder) runs in the same window, under the title its first copy printed.
    if (-not $CleanupFolder) { Write-Host 'KhaiUSAGE - gỡ cài đặt' -ForegroundColor Cyan }
    Resolve-Paths
    if (-not $CleanupFolder -and (Test-SameOrUnder (Get-FullPath $PSCommandPath) $script:InstallFull)) {
        $forward = New-SelfCopy
        [Environment]::CurrentDirectory = $env:TEMP
        Set-Location -LiteralPath $env:TEMP
        $script:Relaunched = $true
        & (Join-Path $PSHOME 'powershell.exe') @forward
        $script:ExitCode = $LASTEXITCODE
    } else {
        if ($CleanupFolder) {
            # Only ever a folder this script made in %TEMP%.
            $CleanupFolder = Get-FullPath $CleanupFolder
            if (-not ((Split-Path -Leaf $CleanupFolder) -like 'KhaiUSAGE-uninstall-*' -and
                      (Get-FullPath (Split-Path -Parent $CleanupFolder)) -ieq (Get-FullPath $env:TEMP))) {
                $CleanupFolder = $null
            }
            [Environment]::CurrentDirectory = $env:TEMP
            Set-Location -LiteralPath $env:TEMP
        }
        Invoke-Uninstall
    }
} catch {
    $script:ExitCode = 1
    Write-Host ''
    Write-Host "LỖI: $($_.Exception.Message)" -ForegroundColor Red
} finally {
    # After a relaunch the copy in %TEMP% has already shown its messages, paused and set the flag.
    if (-not $script:Relaunched) {
        if (-not $NoPause) {
            Write-Host ''
            Read-Host 'Bấm Enter để đóng cửa sổ này' | Out-Null
        }
        # Tells uninstall.cmd that this script ran to its end (and showed its own messages).
        if ($env:KHAIUSAGE_DONE_FLAG) { try { [System.IO.File]::WriteAllText($env:KHAIUSAGE_DONE_FLAG, 'done') } catch { } }
    }
    if ($previousEncoding) { try { [Console]::OutputEncoding = $previousEncoding } catch { } }
    # This copy in %TEMP% (when it relaunched itself) is no longer needed.
    if ($CleanupFolder -and -not $script:CleanupDeferred) {
        Remove-Item -LiteralPath $CleanupFolder -Recurse -Force -ErrorAction SilentlyContinue
    }
}
exit $script:ExitCode
