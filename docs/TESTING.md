# Kiểm thử — KhaiUSAGE

## Test tự động

```powershell
dotnet test KhaiUSAGE.sln -c Release
```

- Yêu cầu .NET 10 SDK. Test dùng dữ liệu synthetic và thư mục tạm; không đụng cấu hình thật.
- `ProcessEndToEndTests` chạy `KhaiUSAGE.Collector.exe` thật với `--data-dir` tạm.
- `TaskbarProbeTests` và vài test overlay có phần "live" cần taskbar thật: khi không tìm thấy `Shell_TrayWnd` (như trên CI) test kết thúc sớm và vẫn được tính là pass, không phải skip. Vì vậy số "Passed" trên CI không chứng minh overlay chạy; phải nghiệm thu thủ công (bên dưới).
- Runner CI (`windows-latest`) chỉ có 4 vCPU, nên ThreadPool của test host khởi đầu với 4 worker; xunit 2 chạy thân test trên chính các worker đó. `TestHostThreadPool.cs` nâng số worker tối thiểu để test không phụ thuộc số core. Muốn thử điều kiện giống CI trên máy nhiều core: đặt `$env:DOTNET_PROCESSOR_COUNT='4'` rồi chạy `dotnet test` vài lần.
- Mod: `claude plugin validate mod\khaiusage-feed` và `claude plugin test mod\khaiusage-feed` cần Claude Code CLI nên **không chạy trên CI**. `scripts\package.ps1` và `scripts\publish.ps1` chạy `claude plugin test` nếu thấy `claude` trong `PATH`, cảnh báo và bỏ qua nếu không. Chạy tay trước mỗi release.

## CI (`.github/workflows`)

- `ci.yml` (push/PR vào `main`, `windows-latest`): restore, build `-c Release -warnaserror`, test, `dotnet list package --vulnerable --include-transitive` (fail nếu có), upload `.trx`.
- `release.yml` (tag `v*`): kiểm tag khớp version, build/test/vulnerable check, `scripts\package.ps1 -SkipTests`, `scripts\release-notes.ps1`, tạo draft Release với zip và `SHA256SUMS.txt`.

## Đóng gói thử (local)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package.ps1 [-OutDir dist] [-SkipTests]
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\release-notes.ps1 -DistDir dist   # ghi dist\release-notes.md
Get-FileHash .\dist\KhaiUSAGE-1.0.1-win-x64.zip -Algorithm SHA256   # so với dist\SHA256SUMS.txt
```

`release-notes.md` nằm trong `dist\` (đã git-ignore), để file thừa không làm `BUILDINFO.txt` của lần đóng gói sau ghi `Dirty: true`.

`scripts\publish.ps1 [-Destination <thư mục>]` publish bản framework-dependent cho máy dev (mặc định `%LOCALAPPDATA%\Programs\KhaiUSAGE`); từ chối chạy nếu app đang chạy từ thư mục đó, và từ chối ghi đè bản cài self-contained (cài bằng `setup.cmd`) trừ khi có `-Force` (với bản cài đó, hãy chạy `setup.cmd` của gói mới).

## Chạy thử an toàn (không đụng máy thật)

Mọi chạy tay nên dùng thư mục tạm, như test. Các lệnh dưới đây chỉ chạy được **trong thư mục gói đã giải nén** (zip từ Release hoặc từ `scripts\package.ps1`, giải nén ra; thư mục có `setup.cmd` và `app\`). Ở thư mục gốc repo thì không: ở đó không có `app\`, nên `setup.cmd` báo gói thiếu file.

```powershell
$t = Join-Path $env:TEMP 'ku-test'
.\app\KhaiUSAGE.exe --data-dir $t
.\setup.cmd -InstallDir "$t\prog" -DataDir "$t\data" -NoShortcuts -NoLaunch -NoPause   # setup ở chế độ thử
```

Với `-DataDir`/`--data-dir`, mod, Start with Windows và Start Menu không bị đụng. Xoá `$t` sau khi xong.

## Checklist thủ công (máy thật)

Tray và popup
- [ ] Icon hiện đúng màu/số theo % 5 giờ; không dữ liệu → `–` xám, không bao giờ 0% giả.
- [ ] Popup: hai khối quota, giờ reset đúng giờ Windows, trạng thái Fresh/Aging/Stale/Waiting/N/A.
- [ ] Thông báo ở 80/95/100%, mỗi ngưỡng một lần mỗi chu kỳ.

Overlay (Widgets Off)
- [ ] Widgets bật → ẩn, Settings → Taskbar ghi đúng lý do; tắt Widgets → hiện trong ~2 giây, không che Start.
- [ ] Căn trái / tự ẩn / full-screen → ẩn; bỏ ra → hiện lại. Restart Explorer, sleep/resume, đổi theme, scale 125% đều ổn. Không lấy focus.

Cài đặt, nâng cấp, gỡ (dùng tài khoản/máy thử hoặc chấp nhận đổi cấu hình thật)
- [ ] Cài mới từ zip: setup in báo cáo từng bước; icon hiện; `claude plugin list --json` thấy `khaiusage-feed`; Start with Windows bật (HKCU Run `KhaiUSAGE`); shortcut Start Menu có.
- [ ] Nâng cấp đè bản cũ: app đang chạy tự thoát (hoặc setup nhờ chọn Exit ở tray), dữ liệu và lựa chọn cũ được giữ.
- [ ] Không có Claude Code: setup báo "mod chưa nối" kèm hướng dẫn, không lỗi cài app.
- [ ] Uninstall: mod gỡ, statusLine KhaiUSAGE (nếu có) được ngắt kèm backup, Run key mất, shortcut và thư mục chương trình mất; dữ liệu giữ nếu chọn giữ, xoá nếu chọn `y`/`-RemoveData`. Cài lại sau đó chạy tốt.
- [ ] Zip tải từ Release: hash khớp `SHA256SUMS.txt`; `BUILDINFO.txt` khớp commit/tag.

## Đo CPU / RAM (cách dùng ở Phase 3)

CPU: lấy `TotalProcessorTime` hai lần cách 60 giây (% một core):

```powershell
$p = Get-Process KhaiUSAGE
$a = $p.TotalProcessorTime.TotalSeconds; Start-Sleep 60; $p.Refresh()
$b = $p.TotalProcessorTime.TotalSeconds
"CPU: {0:N3} % của một core" -f ((($b - $a) / 60) * 100)
```

RAM và handle: `Get-Process KhaiUSAGE | Select WorkingSet64, PrivateMemorySize64, HandleCount` (chia cho `1MB` để ra MB; thread: `($p.Threads).Count`). Đo sau vài phút khi đã ổn định, ghi rõ overlay đang hiện hay ẩn. Ngân sách: CPU ≤ 0,5%; RAM ≤ 60 MB là mục tiêu đã được chấp nhận vượt (WPF, xem `docs/SECURITY.md`). Số đo Phase 3 nằm ở `PHASE3-REPORT.md` §5.
