# Phase 1 - Core Collector Report — KhaiUSAGE v0.1.0-alpha

- **Ngày:** 09/12/2026, 07:47–07:58 (GMT+7)
- **Kết luận exit gate:** **PASS**. Chủ dự án nghiệm thu ngày 09/12/2026.
- **Git:** nhánh `main`. Report này nằm trong commit đầu tiên; lấy SHA bằng `git log`. Không push, không remote.

## 1. Gate đầu vào: probe lại trên CLI mới

Claude Code đã tự cập nhật từ 2.1.334 lên **2.1.340**. Probe lại bằng `claude --settings`, không sửa cấu hình:

| UTC | version | rate_limits | 5h | 7d |
|---|---|---|---|---|
| 00:47:59 | 2.1.340 | vắng (đầu phiên) | – | – |
| 00:48:00 → 00:48:03 | 2.1.340 | có (`five_hour`, `seven_day`) | 13%, reset 11:20 GMT+7 | 7%, reset 15/12 22:00 GMT+7 |

→ Nguồn dữ liệu vẫn hợp lệ trên bản mới.

## 2. Những gì đã tạo

```text
KhaiUSAGE.sln
.gitignore, README.md, PHASE0-REPORT.md, PHASE1-REPORT.md
src/KhaiUSAGE.Collector/
    Program.cs            stdin (≤1 MiB) → CollectorRunner → 1 dòng stdout, luôn exit 0
    CollectorRunner.cs    điều phối, không bao giờ throw, không echo exception
    StatusLineParser.cs   allowlist + validate (JsonDocument, không bind toàn payload)
    SnapshotMerger.cs     quy tắc gộp theo window
    SnapshotStore.cs      đọc/validate, ghi atomic, named mutex
    Models.cs             QuotaWindow, UsageSnapshot (schema v1), source-gen JSON
tests/KhaiUSAGE.Tests/    65 test xUnit, dữ liệu synthetic
```

Phase 1 chưa tạo `src/KhaiUSAGE.App`, `scripts/` và `docs/` (thuộc Phase 2 và Phase 4).

## 3. Checklist Phase 1 (theo §8 của plan)

| Hạng mục | Kết quả | Bằng chứng |
|---|---|---|
| Khởi tạo repository và solution | PASS | `git init`, `KhaiUSAGE.sln`, 2 project |
| Parse stdin, validate schema, allowlist | PASS | `StatusLineParserTests` (29 case) |
| Ghi snapshot atomic | PASS | temp cùng thư mục → `Flush(true)` → `File.Move(overwrite)`; test không để lại file tạm |
| Mất nguồn / file hỏng | PASS (mức thiết kế và test) | file hỏng, sai schema hoặc % ngoài phạm vi được coi là không có, rồi ghi đè bằng snapshot hợp lệ. Chưa test rút điện thật |
| Nhiều phiên đồng thời | PASS | 40 Collector song song → file hợp lệ, giữ giá trị cao nhất; chạy 6 lần liên tiếp đều xanh |
| Trường thiếu, sai kiểu, timestamp lỗi | PASS | null, chuỗi, bool, âm, >100, `1e400`, epoch 0/âm/quá lớn, ISO string → bỏ window, **không ra 0%** |
| Dữ liệu stale / đã qua reset | PASS (Collector) | giữ giá trị cũ, không reset về 0%. App sẽ hiển thị "waiting/stale" (Phase 2) |
| Unit test với dữ liệu synthetic | PASS | **65/65 passed**. Release build 0 warning (`TreatWarningsAsErrors`) |
| Không ghi payload thô | PASS | test dùng chuỗi mồi `SECRET_*` (cwd, session, transcript, workspace, repo, cost, model) → không xuất hiện trên đĩa; E2E thật cũng không có |
| Không mở kết nối mạng | PASS (tĩnh) | assembly chỉ tham chiếu `System.Runtime, Text.Json, Threading, Collections, Text.Encodings.Web, Console, Memory, Security.Cryptography`. **Không có `System.Net.*`**, không có NuGet package nào. Đã bỏ implicit `using System.Net.Http`. Chưa giám sát mạng lúc chạy |

## 4. E2E với Claude Code thật

`claude --settings <tạm>` với `statusLine` trỏ tới `KhaiUSAGE.Collector.exe --data-dir <scratchpad>`. Phiên chạy 2.1.340, tài khoản Team.

- Status line hiển thị `5h 17% | 7d 8%`.
- `usage.json` đúng schema v1, chỉ chứa các khóa trong allowlist. Không có `Kusage`, `Github`, `cwd`, `session`, `transcript`, `workspace`, `cost` hay `model`.
- Snapshot được ghi lại sau chu kỳ refresh 30 giây (`updatedAtUtc` từ 00:53:45 lên 00:54:15). Thư mục chỉ có `usage.json`.
- Sau test: đã xóa dữ liệu E2E. `~/.claude/settings.json` có SHA-256 vẫn là `D59ACB03…6F62`. Không tạo `%LOCALAPPDATA%\KhaiUSAGE` hay `.claude/` trong project.

## 5. Lỗi tìm được và đã sửa (TDD)

**UTF-8 BOM ở stdin.** Windows PowerShell 5.1 chèn BOM khi pipe dữ liệu, làm `JsonDocument.Parse` từ chối payload hợp lệ (in ra "no quota data").

Đã viết test tái hiện trước (`Utf8ByteOrderMark_IsAccepted`, fail với `InvalidInput`), sau đó cho parser bỏ BOM. Test pass.

Claude Code CLI không gặp lỗi này trong E2E, nhưng cần sửa để Collector hoạt động ổn định với mọi shell.

## 6. Hiệu năng (đo sơ bộ, không phải benchmark)

Release, framework-dependent, gọi trực tiếp 10 lần: trung bình khoảng **96 ms/lần** (62–180 ms), tính cả khởi động .NET và fsync. Không có tiến trình thường trú nào.

## 7. Verified / Assumption / Unknown

| Hạng mục | Trạng thái |
|---|---|
| `rate_limits` có trên Team, CLI 2.1.340 | Verified |
| Collector ghi đúng snapshot từ nguồn thật | Verified (E2E) |
| % sử dụng **không giảm** trong cùng một window (dùng để loại dữ liệu cũ từ phiên idle) | **Assumption**. Nếu sai, Collector sẽ hiển thị số cao hơn thực tế, tức là thiên về an toàn, cho tới khi sang window mới |
| `resets_at` ổn định trong một window (dung sai 5 phút) | Assumption. Thực tế 2 lần probe cho cùng giá trị |
| Bền vững khi rút điện thật | Unknown. Mới có thiết kế atomic và test file hỏng |
| Phân biệt nhiều tài khoản | Unknown / chưa hỗ trợ. Payload không có định danh tài khoản; MVP giả định một tài khoản |
| VS Code extension / Claude Desktop | NOT TESTED |

## 8. Warnings

1. **App (Phase 2) phải mở `usage.json` với `FileShare.ReadWrite | FileShare.Delete`.** Nếu không, `File.Move` của Collector có thể gặp sharing violation; khi đó lần ghi đó trả `KhaiUSAGE: error` và lần gọi sau mới ghi lại.
2. **Status line hiện tại bị thay bằng dòng KhaiUSAGE** khi dùng Collector làm `statusLine`. Máy hiện chưa có statusLine cũ, nên chưa có xung đột. Nếu sau này có, cần phương án bọc (wrap) theo §7.1.
3. **Lock timeout 2 giây.** Nếu quá hạn, Collector bỏ qua lần ghi đó (không chặn Claude Code).
4. **Đổi tài khoản Claude:** số liệu của tài khoản cũ có thể còn lại tới khi window đổi. Cần ghi chú trong UI hoặc thêm nút xóa snapshot (Phase 2).
5. Collector chưa được cài lâu dài. Setup/uninstall có backup thuộc phase sau.

## 9. Bước tiếp theo (cần chủ dự án cho phép)

1. Nghiệm thu Phase 1.
2. (Tùy chọn) Commit đầu tiên: mình sẽ chỉ commit khi bạn yêu cầu.
3. Phase 2: WPF tray app đọc `usage.json`, hiển thị các trạng thái dữ liệu theo §5.2, cảnh báo theo ngưỡng 80/95/100%.
