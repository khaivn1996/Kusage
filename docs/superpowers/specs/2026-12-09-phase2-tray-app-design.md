# Phase 2 — KhaiUSAGE Desktop (tray app) — Design

- **Ngày:** 09/12/2026 · **Trạng thái:** chủ dự án đã duyệt (09/12/2026)
- **Nguồn yêu cầu:** `KhaiUSAGE-PLAN.md` (bản sao: `docs/PLAN.md`) §2.1, §5, §5.1, §5.2, §7, §7.1, §8 Phase 2, §9; Phase 0/1 reports.

## 1. Intent

Chủ dự án (Claude Team, Windows 11, GMT+7) muốn nhìn quota Claude Code (5h / tuần) "at a glance" mà không mở trang Usage, không đưa credential cho bất kỳ công cụ nào. Phase 1 đã có Collector ghi `%LOCALAPPDATA%\KhaiUSAGE\usage.json`. Phase 2 là phần người dùng nhìn thấy: icon khay + popup + cảnh báo, đủ để dùng hằng ngày.

**Thành công =** chủ dự án dùng hằng ngày trên máy thật, số khớp trang Usage, không bao giờ thấy số giả (0% bịa, số cũ trình bày như mới), app không làm phiền.

## 2. Goals / Non-goals / Anti-goals

**Goals (MVP v0.1.0-beta):** tray icon + popup; 2 thanh quota, countdown, trạng thái dữ liệu §5.2; settings (theme Light/Dark/System, % đã dùng/còn lại, cảnh báo, auto start opt-in); cảnh báo 80/95/100% một lần/ngưỡng/chu kỳ/window; single-instance, thoát an toàn; nút mở trang Usage chính thức; **nút Kết nối / Ngắt kết nối Claude Code** (quyết định của chủ dự án).

**Non-goals:** taskbar overlay, đa màn hình nâng cao (v0.2.0); desktop widget; nhập quota thủ công (chưa được yêu cầu — nguồn tự động đã GO); đa tài khoản (chỉ có Reset data thủ công); installer/uninstaller, CI, checksum release (Phase 4; Phase 2 chỉ có `publish.ps1`); hiển thị loại tài khoản (payload không có, không gọi `claude auth status`).

**Anti-goals (thất bại dù "chạy được"):** hiển thị 0% khi không có dữ liệu; trình bày dữ liệu stale như mới; cảnh báo lặp hoặc cảnh báo dựa trên dữ liệu stale; sửa/ghi đè cấu hình Claude ngoài đúng khóa `statusLine` do KhaiUSAGE thêm; gửi network request; cần quyền admin; icon khay "ma" sau khi thoát.

## 3. Constraints

Windows 11 x64, .NET 10, C#, WPF; không NuGet mới cho App; Standard User; không DLL injection/hook (P/Invoke `user32!DestroyIcon` để giải phóng HICON là chấp nhận được); không telemetry; dữ liệu chỉ trong `%LOCALAPPDATA%\KhaiUSAGE\`. Performance budget §9 (RAM idle ≤ 60 MB, CPU idle ≤ 0.5%, UI cập nhật ≤ 1 s sau khi snapshot đổi) — là mục tiêu, đo và báo cáo trung thực.

## 4. Approaches (đã chọn A)

| | Cách | Đánh đổi |
|---|---|---|
| **A ✔** | WPF + `System.Windows.Forms.NotifyIcon` (built-in, `UseWindowsForms`) | Đúng plan, 0 dependency, UI/theme dễ. RAM WPF có thể sát/vượt 60 MB → đo, báo cáo. |
| B | WinForms thuần | ~25–35 MB nhưng lệch plan, UI/theme vẽ tay. |
| C | WPF + H.NotifyIcon (NuGet) | API WPF đẹp hơn nhưng thêm dependency bên thứ ba. |

Chủ dự án chọn **A**. Nếu RAM đo được vượt ngân sách → báo cáo, chủ dự án quyết có chuyển B.

## 5. Các quyết định đã chốt

### 5.1 Tích hợp Claude Code (chủ dự án chọn "nút Kết nối trong Settings")

> **Ghi chú (2026-12-09):** bản cài mới dùng thiết kế mod `khaiusage-feed` thay cho statusLine; xem [2026-12-09-claude-mod-feed-design.md](2026-12-09-claude-mod-feed-design.md). Nội dung dưới đây giữ nguyên làm lịch sử và cho phần Disconnect legacy.
File đích: `%CLAUDE_CONFIG_DIR%\settings.json` nếu biến được đặt, ngược lại `%USERPROFILE%\.claude\settings.json`.

- **Trạng thái** (hiển thị trong Settings): `NotConnected` (không có `statusLine`) · `Connected` (statusLine.command là đúng một path tới Collector của bản app đang chạy, dạng trần hoặc trong ngoặc kép) · `ConnectedElsewhere` (command là đúng một path — trần hoặc trong ngoặc kép, không tham số/toán tử — tới `KhaiUSAGE.Collector.exe` nhưng path khác — ví dụ đã di chuyển app → đề nghị "Kết nối lại") · `OtherStatusLine` (statusLine của công cụ khác, kể cả lệnh ghép có nhắc tới Collector) · `Invalid` (file không phải JSON object hợp lệ).
- **Kết nối:** chỉ khi `NotConnected` hoặc `ConnectedElsewhere`. Backup toàn file sang `%LOCALAPPDATA%\KhaiUSAGE\backups\claude-settings.<yyyyMMdd-HHmmss>.json` → đặt duy nhất khóa `statusLine = { "type": "command", "command": "<abs path, forward slashes>/KhaiUSAGE.Collector.exe" }` (không `refreshInterval`: refresh chỉ render lại số cũ, không làm dữ liệu mới hơn) → giữ nguyên mọi khóa khác và thứ tự → ghi atomic (temp cùng thư mục + `File.Replace`). Trước khi thay, đọc lại file gốc; nếu nội dung đã đổi so với lúc đọc → hủy, báo "Claude Code vừa sửa settings, thử lại".
- **Dạng command (trần hay ngoặc kép):** Claude Code trên Windows chạy statusLine bằng Git Bash nếu có, nếu không thì bằng PowerShell. Trong PowerShell một chuỗi đứng một mình trong ngoặc kép chỉ là biểu thức — path bị in ra, Collector không chạy, trong khi Settings vẫn báo "Connected". Vì vậy:
  - Path chỉ gồm chữ, số và `/ : . _ -` → ghi **path trần** (không ngoặc kép): chạy được cả trong Git Bash lẫn PowerShell. Thư mục mặc định `%LOCALAPPDATA%\Programs\KhaiUSAGE` thuộc loại này (trừ khi tên user có dấu cách).
  - Path có dấu cách hoặc ký tự đặc biệt khác → ghi dạng **ngoặc kép** `"C:/path with spaces/KhaiUSAGE.Collector.exe"` (chỉ chạy khi Claude Code dùng Git Bash; không dùng `& "..."` vì `&` làm hỏng bash). Kết quả Kết nối và Settings hiện cảnh báo "Install path contains spaces or special characters; this works only when Claude Code uses Git Bash. Install to a path without spaces (the default %LOCALAPPDATA%\Programs\KhaiUSAGE is fine)."
  - Path có `$`, dấu backtick hoặc `"` → **từ chối Kết nối** (không quote an toàn được), không ghi gì, báo rõ lý do.
  - Khi phân loại, cả dạng trần lẫn dạng ngoặc kép của Collector bản này đều là `Connected`; cả hai dạng của path khác là `ConnectedElsewhere` (giữ quy tắc "đúng một path, không toán tử").
- **`OtherStatusLine`:** từ chối, giải thích; không bọc/chain trong MVP.
- **Ngắt kết nối:** chỉ khi `Connected`/`ConnectedElsewhere`: xóa đúng khóa `statusLine` (backup trước, ghi atomic). Không khôi phục nguyên file từ backup (tránh ghi đè chỉnh sửa sau đó, §7.1).
- **Giữ định dạng** *(quyết định của người viết)*: cam kết **tương đương JSON** — mọi khóa khác, giá trị và thứ tự giữ nguyên. Khi ghi, tái tạo đúng kiểu Claude Code: thụt 2 dấu cách, escape tối thiểu (`JavaScriptEncoder.UnsafeRelaxedJsonEscaping`), giữ kiểu xuống dòng (CRLF/LF) và có/không newline cuối file, không thêm BOM; `statusLine` thêm vào **cuối** object. Kỳ vọng (kiểm chứng bằng hash khi nghiệm thu): Kết nối → Ngắt kết nối trên file hiện tại của chủ dự án cho lại đúng hash ban đầu. Nếu Claude Code tự sửa file ở giữa, chỉ cam kết các khóa khác được giữ.
- **File chưa tồn tại** *(quyết định của người viết)*: Kết nối tạo file `{ "statusLine": … }`; Ngắt kết nối để lại `{}` (vô hại với Claude Code).
- **Cảnh báo chỉ đọc:** nếu `C:\Program Files\ClaudeCode\managed-settings.json` (hoặc registry policy) tồn tại và có `statusLine`/`disableAllHooks`/`allowManagedHooksOnly` → hiển thị "policy tổ chức có thể chặn". Ghi chú UI: project có `.claude/settings*.json` riêng với `statusLine` sẽ ghi đè cấu hình user ở project đó.

### 5.2 Đọc dữ liệu
- App tham chiếu project Collector (dùng chung `UsageSnapshot`, `QuotaWindow`, `SnapshotStore.TryRead`; đổi các type này sang `public`). `KhaiUSAGE.Collector.exe` nằm cùng thư mục output của App.
- **Sửa Collector:** `TryRead` mở file với `FileShare.ReadWrite | FileShare.Delete` để App đang đọc không làm `File.Move` của Collector thất bại (Warning #1 của Phase 1). Có test.
- `FileSystemWatcher` trên thư mục dữ liệu (filter `usage.json`; Changed/Created/Renamed), debounce 250 ms → đọc lại. Thêm timer 30 s để tính lại trạng thái theo thời gian (aging/stale/expired) và khi resume từ sleep (`SystemEvents.PowerModeChanged`). Không polling file liên tục.
- Đọc lỗi (file hỏng/không mở được) → giữ snapshot hợp lệ gần nhất trong bộ nhớ + dòng cảnh báo "Couldn't read usage.json at HH:mm; showing the last good data." (chưa có snapshot hợp lệ: "Couldn't read usage.json at HH:mm"). File **không tồn tại** thì khác: N/A, xóa snapshot trong bộ nhớ (để Reset data có hiệu lực).
- **Reset data** (chủ dự án chọn, dùng khi đổi tài khoản Claude): nút trong Settings, có hộp xác nhận; xóa `usage.json` và `notify-state.json` dưới **cùng named mutex** với Collector (`SnapshotStore` thêm hàm `Delete`, có test). App trở về N/A cho tới khi Claude Code gửi dữ liệu mới. Popup/Settings ghi chú: "Đổi tài khoản Claude? Bấm Reset data" (popup: "Switched Claude account? Use Reset data in Settings.").
- Watcher chết (Start lỗi, hoặc thư mục dữ liệu bị xóa rồi tạo lại): mỗi tick 30 s, nếu monitor không chạy thì thử `Start()` lại rồi `Refresh()` (lỗi chỉ ghi Debug, không ghi crash.log).

### 5.3 Trạng thái mỗi window (hàm thuần, test được)
Thứ tự ưu tiên, `now` theo UTC:
1. window `null` / chưa có file → **N/A** (thanh rỗng xám, không số).
2. `now ≥ resetsAtUtc` → **Waiting for update** (hiện số cũ, mờ; không gán 0%).
3. `now − receivedAtUtc > 15 min` → **Stale** (số mờ + "Last received HH:mm").
4. `now − receivedAtUtc > 5 min` → **Aging** (bình thường + "Last received HH:mm").
5. còn lại → **Fresh**.

Màu theo % **đã dùng** (§5.1): 0–59 `#22A06B`, 60–79 `#DBB044`, 80–94 `#EF893E`, 95–100 `#DF4848`; Stale/Waiting dùng xám. Chế độ "còn lại" hiển thị `100 − used` nhưng màu vẫn theo đã dùng.

Countdown: < 24 h → `Resets in 2h 16m`; ≥ 24 h → `Resets Tue 22:00`; giờ địa phương Windows.

### 5.4 Cảnh báo
- Ngưỡng mặc định 80/95/100 (sửa được, tắt được toàn bộ). Khóa chống trùng = (window, resetsAtUtc, threshold); hai resetsAtUtc lệch ≤ 5 phút (`SnapshotMerger.SameWindowTolerance`, như Collector) là cùng chu kỳ, lưu `%LOCALAPPDATA%\KhaiUSAGE\notify-state.json` (giữ qua restart; tự dọn khóa của chu kỳ đã qua).
- Chỉ cảnh báo khi trạng thái là Fresh/Aging. Nhiều ngưỡng vượt cùng lúc → 1 thông báo cho ngưỡng cao nhất, đánh dấu tất cả.
- Hiển thị bằng `NotifyIcon.ShowBalloonTip` (Windows 11 hiện như toast).

### 5.5 Shell / vòng đời
- Single instance: mutex `Local\KhaiUSAGE.App`; instance thứ hai báo instance đầu mở popup qua `EventWaitHandle` có tên, rồi thoát.
- Tray: click trái → bật/tắt popup; click phải → menu `Open`, `Settings`, `Open official usage`, `Exit`. Tooltip: `KhaiUSAGE — 5h 17% · 7d 8%` (+ trạng thái nếu không Fresh).
- Icon khay vẽ động: ô bo góc màu theo trạng thái 5h, chữ số % 5h (theo chế độ đã dùng/còn lại); N/A → "–" xám; ≥100 → "!"; kích thước theo `SystemInformation.SmallIconSize`; giải phóng HICON cũ (`DestroyIcon`).
- Popup: cửa sổ không viền, nằm gần con trỏ (nơi click), kẹp trong work area màn hình đó; đóng khi mất focus hoặc Esc; **tạo khi mở, hủy khi đóng** để giữ RAM thấp. Nội dung theo mockup §2.1 (bỏ dòng loại tài khoản): tiêu đề + "Local", 2 khối quota, "Last updated", `Open official usage`, `Settings`.
- Settings: cửa sổ riêng — Theme, Display (Used/Remaining), Notifications (bật + ngưỡng), Start with Windows, Claude Code integration (trạng thái + nút).
- Auto start: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` value `KhaiUSAGE` = `"<path>\KhaiUSAGE.exe"`; registry là nguồn sự thật; mặc định tắt.
- Theme: 2 ResourceDictionary (Light/Dark) tự viết; System đọc `HKCU\...\Themes\Personalize\AppsUseLightTheme` và theo `SystemEvents.UserPreferenceChanged`.
- Exit: dispose NotifyIcon (không để icon ma), dừng watcher, release mutex. Explorer restart: NotifyIcon tự đăng ký lại (kiểm thử thật).
- DPI: manifest PerMonitorV2.
- Ngôn ngữ UI: tiếng Anh theo mockup §2.1 *(quyết định của người viết, dễ đổi)*.
- Settings app: `%LOCALAPPDATA%\KhaiUSAGE\settings.json` (schemaVersion 1); hỏng/thiếu → mặc định, không crash.
- Crash log: exception không xử lý (Dispatcher, AppDomain, UnobservedTask, lỗi khi khởi động, lỗi bất ngờ trong handler của Settings) được ghi vào `<data dir>\crash.log` (UTC, version, context, type + message + stack trace; không bao giờ ghi payload hay nội dung file); ≤ 256 KB, vượt thì chuyển sang `crash.log.1` (giữ một bản). Handler của Settings hiện lỗi ngay trong cửa sổ thay vì làm sập app.
- Chế độ test (`--data-dir`): Start with Windows bị tắt ("Disabled in test mode (--data-dir)"); Connect/Disconnect cũng bị tắt trừ khi có thêm `--claude-settings` (khi đó chỉ sửa file đó).

### 5.6 Nơi chạy hằng ngày (chủ dự án chọn `scripts/publish.ps1`)
- `scripts/publish.ps1` (tương thích Windows PowerShell 5.1, không cần admin, không đổi ExecutionPolicy máy): `dotnet publish` App ở Release, **framework-dependent**, win-x64, ra `%LOCALAPPDATA%\Programs\KhaiUSAGE\` (tham số `-Destination` để đổi). Nếu app đang chạy → yêu cầu thoát trước (không kill). In SHA-256 của `KhaiUSAGE.exe` và `KhaiUSAGE.Collector.exe` sau khi publish.
- Nút Kết nối và Auto start dùng đường dẫn của bản đang chạy; nên dùng bản đã publish. Chạy từ `bin\` vẫn được nhưng Settings sẽ cảnh báo "đang chạy từ thư mục build".
- Đo hiệu năng trên bản publish.

## 6. Cấu trúc

```text
src/KhaiUSAGE.App/            WPF, net10.0-windows, UseWPF + UseWindowsForms, AssemblyName KhaiUSAGE
    App.xaml(.cs)             khởi động, single instance, vòng đời
    Services/                 thuần, test được: QuotaPresenter (trạng thái/format/màu),
                              NotificationPlanner, AppSettingsStore, ClaudeIntegration,
                              AutoStart (registry path tham số hóa), SnapshotMonitor
    Shell/                    TrayIconHost (NotifyIcon, vẽ icon), ThemeManager
    Views/                    UsagePopup, SettingsWindow
    Themes/                   Light.xaml, Dark.xaml
tests/KhaiUSAGE.Tests/        đổi TFM sang net10.0-windows; thêm test cho Services
scripts/publish.ps1
docs/PLAN.md                  bản sao KhaiUSAGE-PLAN.md làm tài liệu tham chiếu
```

## 7. Kiểm thử & nghiệm thu
- Unit test (synthetic, giờ giả lập): trạng thái/format/màu; cảnh báo (một lần/ngưỡng/chu kỳ, không cảnh báo stale, chu kỳ mới cảnh báo lại); settings hỏng → mặc định; ClaudeIntegration trên file tạm (NotConnected→Connected→Disconnected, giữ khóa khác & thứ tự, OtherStatusLine từ chối, Invalid từ chối, ConnectedElsewhere, backup được tạo, thay đổi đồng thời bị phát hiện); AutoStart trên key test `HKCU\Software\KhaiUSAGE.Tests\Run`; SnapshotStore share mode.
- Kiểm thử thật (có chủ dự án): chạy app, Kết nối, dùng Claude Code CLI → số trên icon/popup khớp trang Usage; theme; cảnh báo (bằng `--data-dir`/snapshot synthetic để không phải đốt quota); Explorer restart; sleep/resume; Ngắt kết nối → `settings.json` trở về hash ban đầu.
- Đo RAM working set idle (popup đóng, sau 5 phút), CPU idle, độ trễ cập nhật UI.

## 8. Để lại cho người build
Bố cục pixel/kích thước popup, font (Segoe UI Variable/Segoe UI), cách sắp xếp control trong Settings, tên class nội bộ, chi tiết debounce/timer trong phạm vi trên.
