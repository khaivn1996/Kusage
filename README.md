# KhaiUSAGE

> Your AI limits. At a glance.

Ứng dụng Windows 11 local-first hiển thị quota Claude Code (5 giờ / tuần). Không đăng nhập, không đọc token/cookie, không gửi network request, không telemetry.

**Trạng thái:** Phase 2 — Tray app (WPF) + Collector. Chờ chủ dự án nghiệm thu trên máy thật; xem [PHASE2-REPORT.md](PHASE2-REPORT.md).

## Thành phần hiện có

`src/KhaiUSAGE.Collector` — lệnh `statusLine` cho Claude Code:

1. Nhận JSON StatusLine qua stdin (tối đa 1 MiB).
2. Chỉ lấy `rate_limits.five_hour` / `seven_day` (`used_percentage`, `resets_at`), bỏ mọi trường khác (path, repo, session, cost…).
3. Gộp với snapshot hiện có rồi ghi atomic vào `%LOCALAPPDATA%\KhaiUSAGE\usage.json`.
4. In một dòng, ví dụ `5h 17% | 7d 8%`, và luôn exit 0.

```text
KhaiUSAGE.Collector [--data-dir <path>]
```

### Định dạng `usage.json` (schema v1)

```json
{
  "schemaVersion": 1,
  "source": "claude-code-statusline",
  "updatedAtUtc": "2026-12-09T00:53:45+00:00",
  "fiveHour": { "usedPercentage": 17, "resetsAtUtc": "2026-12-09T04:20:00+00:00", "receivedAtUtc": "2026-12-09T00:53:45+00:00" },
  "sevenDay": { "usedPercentage": 8,  "resetsAtUtc": "2026-12-15T15:00:00+00:00", "receivedAtUtc": "2026-12-09T00:53:45+00:00" }
}
```

- `receivedAtUtc` là lúc Collector **nhận** giá trị, không phải lúc máy chủ tính quota.
- Một window có thể là `null` (chưa từng nhận). Không bao giờ tự điền 0%.

### Quy tắc gộp (nhiều phiên Claude Code cùng lúc)

Xét riêng từng window:

- Dữ liệu mới vắng hoặc sai → giữ giá trị cũ.
- `resets_at` muộn hơn (window mới) → lấy giá trị mới.
- `resets_at` sớm hơn → bỏ qua.
- Cùng window (lệch ≤ 5 phút) → chỉ lấy giá trị mới nếu % **không giảm**. Một phiên đang idle có thể báo số cũ.

Ghi dưới named mutex theo thư mục dữ liệu. File tạm nằm cùng thư mục, flush xuống đĩa rồi mới `File.Replace` thay file đích.

### Tray app

`src/KhaiUSAGE.App` (`KhaiUSAGE.exe`) — ứng dụng khay hệ thống đọc `usage.json`, không gọi network:

- **Icon khay:** ô màu theo % đã dùng của window 5 giờ (`<60` xanh, `<80` vàng, `<95` cam, còn lại đỏ), chữ số % (đã dùng hoặc còn lại tuỳ Settings); ≥ 100% → `!`; không có dữ liệu → `–` xám. Tooltip `KhaiUSAGE — 5h 17% · 7d 8%`.
- **Popup** (click trái): 2 khối quota (5 giờ, tuần) với % và giờ reset theo giờ Windows, "Last updated", link `Open official usage` và `Settings`.
- **Trạng thái dữ liệu** mỗi window: **Fresh** (nhận ≤ 5 phút), **Aging** (> 5 phút), **Stale** (> 15 phút — màu xám, mờ, ghi "Stale"; không coi là số mới), **Waiting** (đã qua giờ reset, chờ Claude Code gửi số mới; không tự về 0%), **N/A** (chưa có dữ liệu; không bao giờ hiển thị 0%).
- **Cảnh báo** khi chạm ngưỡng 80 / 95 / 100% (sửa hoặc tắt được), mỗi ngưỡng một lần cho mỗi chu kỳ, chỉ dựa trên dữ liệu Fresh/Aging.
- **Settings:** Theme (System/Light/Dark), Display (Used/Remaining), Notifications + ngưỡng, Start with Windows, Claude Code (Connect/Disconnect), Reset data.
- Lỗi không lường trước được ghi vào `%LOCALAPPDATA%\KhaiUSAGE\crash.log` (chỉ thời điểm, version, loại lỗi + stack trace; không có dữ liệu quota hay nội dung file; tối đa 256 KB + một bản `crash.log.1`).

## Build & test

```powershell
dotnet test KhaiUSAGE.sln
```

```powershell
dotnet build src/KhaiUSAGE.Collector -c Release
```

Yêu cầu .NET 10 SDK. Test dùng dữ liệu synthetic, không chứa dữ liệu thật.

## Cài đặt & tích hợp Claude Code

Yêu cầu .NET 10 Desktop Runtime (bản build framework-dependent) và không cần quyền admin.

1. Publish: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1` (`Bypass` chỉ áp dụng cho tiến trình này, không đổi policy của máy; chạy test, rồi publish vào `%LOCALAPPDATA%\Programs\KhaiUSAGE`, in SHA-256 của `KhaiUSAGE.exe` và `KhaiUSAGE.Collector.exe`). Có thể truyền `-Destination <thư mục>`. Script từ chối chạy nếu KhaiUSAGE đang chạy từ thư mục đích — thoát app từ menu tray trước.
2. Chạy `KhaiUSAGE.exe` trong thư mục đó; icon xuất hiện ở khay hệ thống.
   Đường dẫn cài đặt **không nên chứa dấu cách** hay ký tự đặc biệt (thư mục mặc định ở trên là ổn, trừ khi tên user Windows có dấu cách). Claude Code trên Windows chạy statusLine bằng Git Bash nếu có, nếu không thì bằng PowerShell; path có dấu cách phải nằm trong ngoặc kép và dạng đó chỉ chạy được với Git Bash (Settings sẽ cảnh báo). Path chứa `$`, backtick hoặc `"` thì Connect từ chối.
3. **Settings → Connect** để thêm `statusLine` vào `~/.claude/settings.json` (có backup trong `%LOCALAPPDATA%\KhaiUSAGE\backups`, chỉ đụng key `statusLine`, từ chối nếu công cụ khác đã dùng `statusLine`).
   Mỗi backup là **bản sao đầy đủ** của `settings.json`, nên có thể chứa bí mật trong mục `env` (API key, token…). Xoá các file trong `backups` khi không cần nữa.
4. Sau khi đổi tài khoản Claude, dùng **Reset data** để xoá `usage.json` cũ; icon hiển thị N/A cho tới khi Claude Code gửi dữ liệu mới.
5. Gỡ cài đặt: **Settings → Disconnect** trước (trả `settings.json` về trạng thái cũ), tắt Start with Windows nếu đã bật, thoát app, rồi xoá thư mục cài đặt. Nếu muốn xoá sạch, xoá thêm `%LOCALAPPDATA%\KhaiUSAGE` (dữ liệu quota, settings của app, `notify-state.json`, `backups`, `crash.log`).

Muốn thử Collector mà không sửa `~/.claude/settings.json`, tạo file settings tạm trỏ tới `KhaiUSAGE.Collector.exe` rồi chạy `claude --settings khaiusage-settings.json`:

```json
{ "statusLine": { "type": "command", "command": "C:/path/to/KhaiUSAGE.Collector.exe", "refreshInterval": 30 } }
```

## Tài liệu

- [PHASE0-REPORT.md](PHASE0-REPORT.md) — xác minh nguồn dữ liệu trên Claude Team (GO).
- [PHASE1-REPORT.md](PHASE1-REPORT.md) — báo cáo Collector.
- [PHASE2-REPORT.md](PHASE2-REPORT.md) — báo cáo tray app và nghiệm thu thật.
