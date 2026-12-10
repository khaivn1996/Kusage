# Kiến trúc — KhaiUSAGE

## Luồng dữ liệu

```text
Claude Code (CLI / Claude Desktop, mọi phiên)
  └─ mod khaiusage-feed (hooks: session start, session.measure, turn.complete ≤ 1 lần/60 s/phiên)
       │  JSON {rate_limits.five_hour/seven_day: used_percentage, resets_at} qua stdin
       ▼
KhaiUSAGE.Collector.exe   (parse allowlist → merge với snapshot cũ → ghi atomic dưới named mutex)
       ▼
%LOCALAPPDATA%\KhaiUSAGE\usage.json      (schema v1)
       ▼  SnapshotMonitor (theo dõi file)
KhaiUSAGE.exe (WPF, một instance)
  ├─ tray icon + tooltip (TrayIconRenderer)
  ├─ popup (QuotaPresenter: Fresh / Aging / Stale / Waiting / N/A)
  ├─ thông báo ngưỡng 80/95/100% (NotificationPlanner + notify-state.json)
  └─ overlay taskbar (OverlayController ← TaskbarProbe ← OverlayPlacement/OverlayPresenter)
```

Không thành phần nào gọi network. Quy tắc merge nhiều phiên và định dạng `usage.json` nằm trong `README.md`.

## Thành phần

| Thư mục | Vai trò |
|---|---|
| `src/KhaiUSAGE.Collector` | Parse StatusLine JSON (`StatusLineParser`), merge (`SnapshotMerger`), ghi atomic (`SnapshotStore`, `AtomicFile`). Luôn exit 0. |
| `src/KhaiUSAGE.App/Services` | Logic không phụ thuộc UI: `AppSettings`, `AutoStart` (HKCU Run), `ClaudeCli` (tìm `claude`), `ClaudeModInstaller`, `ClaudeIntegration` (statusLine cũ, backup), `SetupRunner`, bộ trình bày. |
| `src/KhaiUSAGE.App/Shell` | `AppOptions` (tham số dòng lệnh), `SingleInstance`, `TrayIconHost`, `OverlayController`, `TaskbarProbe`, `CrashLog`, `AppInfo`. |
| `src/KhaiUSAGE.App/Views` | Popup, Settings, cửa sổ overlay. |
| `mod/khaiusage-feed` | Mod Claude Code (TypeScript hooks) đẩy quota tới Collector. |
| `scripts`, `setup.cmd`, `uninstall.cmd` | Đóng gói, cài đặt, gỡ cài đặt, release notes. |

## Chế độ dòng lệnh của `KhaiUSAGE.exe` (`AppOptions`)

| Tham số | Tác dụng |
|---|---|
| (không có) | Chạy tray app. |
| `--install` | Chạy các bước cài headless, ghi báo cáo, exit 0 hoặc 2 (có bước lỗi). Lần cài đầu: cài mod, bật Start with Windows. Nâng cấp: giữ lựa chọn cũ; mod vẫn được cài nếu chưa lần nào cài được (`install-marker.json` có `modConfigured: false`), mod người dùng đã gỡ thì không cài lại. Không sửa `settings.json` của Claude. |
| `--uninstall` | Gỡ mod, ngắt statusLine KhaiUSAGE cũ (có backup), tắt Start with Windows, xoá `install-marker.json`. |
| `--exit` | Báo instance cùng data dir tự thoát (named event `Local\KhaiUSAGE.App.Exit`), đợi rồi thoát. |
| `--result <path>` | Nơi `--install`/`--uninstall` ghi báo cáo JSON (từng bước `Ok`/`Skipped`/`Failed` kèm thông điệp). |
| `--data-dir <path>` | Dùng thư mục dữ liệu khác (chế độ test: mod và Run key không bị đụng). |
| `--claude-settings <path>` | Dùng `settings.json` khác của Claude Code (test: mod và Run key không bị đụng; khi không có `--data-dir`, `install-marker.json` thật chỉ được đọc, không ghi/xoá). |

Luồng cài đặt: `setup.cmd` → `scripts\setup.ps1` (chép `app\`, shortcut, `Unblock-File`, gọi `--exit` rồi `--install --result <temp>`, in báo cáo, mở app). Gỡ: `uninstall.cmd` → `scripts\uninstall.ps1` (`--exit`, `--uninstall --result`, xoá shortcut và thư mục cài, hỏi về dữ liệu). Script mỏng; logic có test nằm trong C# (`SetupRunner`).

## Tìm Claude Code (`ClaudeCliLocator`)

`PATH` → `%USERPROFILE%\.local\bin\claude.exe` → `claude.exe` có version cao nhất dưới `%APPDATA%\Claude\claude-code\` (đi kèm Claude Desktop). Không thấy: mod "chưa nối"; mở Claude Desktop → tab Code một lần rồi cài lại mod. Tiến trình con chạy với `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1`.

## Thư mục

- Chương trình: `%LOCALAPPDATA%\Programs\KhaiUSAGE` (`KhaiUSAGE.exe`, `KhaiUSAGE.Collector.exe`, runtime, `mod\`, `uninstall.cmd`, `scripts\uninstall.ps1`).
- Dữ liệu: `%LOCALAPPDATA%\KhaiUSAGE`: `settings.json`, `usage.json`, `notify-state.json`, `install-marker.json`, `crash.log`(`.1`), `backups\claude-settings.*.json`, `overlay-state.txt` (chỉ khi `--data-dir`).

## Quyết định chính

- **WPF được giữ** dù RAM vượt ngân sách 60 MB (quyết định của chủ dự án; xem `docs/SECURITY.md`).
- **Mod thay statusLine** làm nguồn quota: không ghi đè `statusLine` của người dùng, chạy từ mọi phiên Claude Code. statusLine cũ chỉ còn để Disconnect.
- **Overlay dùng API công khai** (`SHAppBarMessage`, `GetWindowRect`, WinEvent, UI Automation chỉ đọc), cửa sổ riêng không lấy focus; tự ẩn khi không an toàn thay vì chèn vào Explorer.
- **Setup mỏng, app tự làm** để dùng lại logic đã có test; self-contained win-x64 để đồng nghiệp không cần cài .NET.
- **Version** một chỗ: `Directory.Build.props` (`1.0.0`); commit được SDK nối vào `InformationalVersion`, hiển thị trong Settings.
