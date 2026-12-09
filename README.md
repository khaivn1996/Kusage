# KhaiUSAGE

> Your AI limits. At a glance.

Ứng dụng Windows 11 local-first hiển thị quota Claude Code (5 giờ / tuần). Không đăng nhập, không đọc token/cookie, không gửi network request, không telemetry.

**Trạng thái:** Phase 1 — Core Collector (v0.1.0-alpha). Chưa có UI (Phase 2).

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

Ghi dưới named mutex theo thư mục dữ liệu. File tạm nằm cùng thư mục, flush xuống đĩa rồi mới `File.Move` ghi đè.

## Build & test

```powershell
dotnet test KhaiUSAGE.sln
```

```powershell
dotnet build src/KhaiUSAGE.Collector -c Release
```

Yêu cầu .NET 10 SDK. Test dùng dữ liệu synthetic, không chứa dữ liệu thật.

## Tích hợp Claude Code

**Chưa cài tự động.** Để thử mà không sửa `~/.claude/settings.json`, tạo một file settings tạm, ví dụ `khaiusage-settings.json`:

```json
{ "statusLine": { "type": "command", "command": "C:/path/to/KhaiUSAGE.Collector.exe", "refreshInterval": 30 } }
```

rồi chạy:

```powershell
claude --settings khaiusage-settings.json
```

Cài lâu dài (setup/uninstall có backup) thuộc phase sau và cần chủ dự án cho phép.

## Tài liệu

- [PHASE0-REPORT.md](PHASE0-REPORT.md) — xác minh nguồn dữ liệu trên Claude Team (GO).
- [PHASE1-REPORT.md](PHASE1-REPORT.md) — báo cáo Collector.
