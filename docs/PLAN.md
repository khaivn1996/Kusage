# KhaiUSAGE — Development Plan

> Your AI limits. At a glance.

- **Ngày lập kế hoạch:** 07/12/2026
- **Trạng thái:** Proposed — chưa triển khai, chưa nghiệm thu
- **Phiên bản MVP dự kiến:** v0.1.0
- **Mục tiêu:** Theo dõi quota Claude Code trên Windows 11, ưu tiên bảo mật và hiển thị nhanh tại taskbar.

## 1. Product Overview

KhaiUSAGE là ứng dụng Windows 11 chạy local, nhẹ, không cần Windhawk, không truy cập thông tin xác thực Claude. Phiên bản đầu tập trung vào Claude Code; chỉ mở rộng sang ChatGPT, Codex hoặc Gemini khi có nhu cầu thực tế và có nguồn dữ liệu phù hợp.

| Hạng mục | Định hướng |
|---|---|
| Tên dự án | KhaiUSAGE |
| Nền tảng | Windows 11 x64 |
| Ngôn ngữ | C# 14 |
| Framework | .NET 10 LTS + WPF |
| Kiến trúc | Native desktop, local-first |
| Server / VPS / Docker | Không cần |
| API key | Không cần |
| Administrator | Không cần khi sử dụng thông thường |
| Telemetry | Không |
| DLL Injection | Không |
| Chi phí vận hành | Không phát sinh từ riêng ứng dụng |

.NET 10 LTS là lựa chọn nền tảng dự kiến để duy trì lâu dài. Kiểm tra phiên bản SDK và bản vá được hỗ trợ tại thời điểm triển khai.

### 1.1. Nguyên tắc phát triển

- **Audit First, Code Later:** Đọc đầy đủ mã nguồn liên quan, truy vết dependency và luồng thực thi trước khi thay đổi. Xác định commit SHA; phân biệt GitHub main với working tree.
- **Explicit Assumptions:** Phân biệt Verified, Assumption, Unknown; không suy đoán dữ liệu chưa kiểm chứng.
- **Stop on Ambiguity:** Khi nghiệp vụ có nhiều cách hiểu, trình bày các lựa chọn và hệ quả, chờ chủ dự án quyết định.
- **Minimal Diff & Traceability:** Chỉ sửa những phần cần thiết; mỗi thay đổi phải truy vết được về yêu cầu hoặc lỗi đã xác minh.
- **Simplicity First:** Không thêm framework, dependency hoặc abstraction nếu chưa có nhu cầu thực tế.
- **Evidence Before PASS:** Build thành công và unit test không thay thế kiểm thử trên Windows và tài khoản Claude thật.
- **Safe Deployment:** Có backup và rollback trước khi chỉnh cấu hình. Không tự commit, push hoặc triển khai lên máy người dùng nếu chưa được phép.

## 2. UI/UX Design

### 2.1. Usage popup

Mockup dạng văn bản (chỉ là dữ liệu minh họa):

```text
+------------------------------------------+
| KhaiUSAGE                        Local   |
| Claude Code - Team                       |
|------------------------------------------|
| Current session - 5h                38%  |
| [########----------------------------]   |
| 62% remaining        Resets in 2h 16m    |
|                                          |
| Weekly - All models                 76%  |
| [##########################----------]   |
| 24% remaining        Resets Thu, 09:00   |
|------------------------------------------|
| Last updated: 17:32:04                   |
| Open official usage             Settings |
+------------------------------------------+
```

Hiển thị quota 5 giờ, quota tuần, phần trăm đã sử dụng hoặc còn lại, thời điểm reset, countdown, nguồn dữ liệu và thời điểm cập nhật gần nhất. Có Light / Dark / System theme.

### 2.2. Ba chế độ hiển thị

| Chế độ | Phạm vi | Mô tả |
|---|---|---|
| System Tray | MVP | Icon cạnh đồng hồ; click mở popup chi tiết. Dùng API Windows công khai. |
| Taskbar Overlay | Mục tiêu chính, v0.2.0 | Cửa sổ độc lập nhỏ ở vùng trống góc trái taskbar, mô phỏng vị trí widget thời tiết. |
| Desktop Widget | Tùy chọn sau MVP | Widget nổi trên desktop, kéo thả và bật/tắt được. |

Mockup vị trí overlay, không phải ảnh chụp ứng dụng thật:

```text
+----------------------------------------------------------------+
|                          Desktop                               |
|                                                                |
+----------------------------------------------------------------+
| 5h [####------] 38%       [Start] [Pinned apps]          17:33 |
| 7d [########--] 76%                                  07/12/26 |
+----------------------------------------------------------------+
  ^ KhaiUSAGE overlay (vung trong ben trai taskbar)
```

**Giới hạn kỹ thuật:** Windows 11 không cung cấp API công khai để tùy ý thay nội dung ô thời tiết trên taskbar. Overlay là cửa sổ độc lập, không phải thành phần của Explorer. Widgets Board (Win + W) không đồng nghĩa với khả năng tùy chỉnh ô thời tiết trên taskbar. Chỉ sử dụng overlay ở vùng an toàn; nếu không đủ chỗ hoặc không tương thích, tự ẩn và giữ System Tray.

## 3. Nguồn dữ liệu Usage — Critical Blocker

### 3.1. Nguồn chính thức

Ưu tiên cơ chế `statusLine` của Claude Code. KhaiUSAGE không tự gọi API ngầm, không yêu cầu thông tin đăng nhập và không giả danh Claude Code CLI.

| JSON field dự kiến | Ý nghĩa |
|---|---|
| `rate_limits.five_hour.used_percentage` | Phần trăm quota 5 giờ đã sử dụng |
| `rate_limits.five_hour.resets_at` | Thời điểm reset quota 5 giờ |
| `rate_limits.seven_day.used_percentage` | Phần trăm quota tuần đã sử dụng |
| `rate_limits.seven_day.resets_at` | Thời điểm reset quota tuần |

Các trường có thể không tồn tại, có giá trị null hoặc không được cung cấp trên một số loại tài khoản. Collector phải xử lý an toàn; không được tự điền 0% khi thiếu dữ liệu.

### 3.2. Claude Team

Tại thời điểm lập plan, tài liệu StatusLine công bố các trường quota cho Pro, Max, Ultra và một số cấu hình gateway, chưa xác nhận Team. Claude Team có giới hạn theo từng thành viên, nhưng chưa xác minh được dữ liệu StatusLine trên chính tài khoản của chủ dự án.

Admin Analytics API không phải nguồn quota cá nhân thời gian thực phù hợp cho trường hợp này. Cần đối chiếu tài liệu chính thức và kiểm thử thực tế ở Phase 0.

| Phương thức | Quyết định |
|---|---|
| Claude Code StatusLine | Ưu tiên, chỉ dùng nếu thực tế cung cấp dữ liệu |
| Nhập số liệu từ trang Usage chính thức | Fallback an toàn, cần chủ dự án chấp nhận |
| Đọc OAuth token | Cấm |
| Đọc browser cookie | Cấm |
| API endpoint không chính thức | Cấm |
| Giả lập Claude Code CLI | Cấm |
| Ước lượng quota từ token | Không dùng làm quota thực |

**Gate bắt buộc:** Nếu không có dữ liệu tự động hợp lệ trên Claude Team, dừng triển khai tính năng tự động và báo cáo. Chỉ tiếp tục chế độ thủ công nếu chủ dự án chấp nhận. Không lách blocker bằng token, cookie hoặc API không chính thức.

### 3.3. Phase 0 — phương pháp xác minh

1. Ghi nhận phiên bản Claude Code, Windows, loại tài khoản và môi trường cần hỗ trợ (CLI, VS Code extension, Claude Desktop).
2. Kiểm tra cấu hình StatusLine hiện có và chính sách managed settings. Không thay đổi cấu hình tổ chức hoặc bypass policy.
3. Đọc tài liệu StatusLine hiện hành. Nếu cần probe, sử dụng script local tối thiểu chỉ nhận stdin và xuất các trường quota được phép, không dump JSON gốc.
4. Kiểm tra từng trường quota có xuất hiện hay không, kiểu dữ liệu, timezone và timestamp.
5. Đối chiếu với trang Usage chính thức của cùng tài khoản tại thời điểm gần nhau, lưu ý dữ liệu có thể trễ.
6. Kiểm tra các môi trường thực tế; không giả định Claude Desktop hoặc VS Code extension gọi StatusLine giống CLI.
7. Khôi phục cấu hình cũ sau probe nếu chưa được phép cài tích hợp lâu dài.
8. Xuất báo cáo Phase 0: bằng chứng đã lọc, môi trường test, kết quả từng trường, Verified / Assumption / Unknown, Warnings và GO / NO-GO.

## 4. System Architecture

```mermaid
flowchart TD
    A[Official Claude Code] -->|StatusLine JSON via stdin| B[KhaiUSAGE Collector]
    B -->|Allowlisted quota fields only| C[Local JSON snapshot]
    M[Manual entry - if approved] --> C
    C --> D[KhaiUSAGE Desktop]
    D --> E[System Tray]
    D --> F[Taskbar Overlay]
    D --> G[Quota notifications]
```

Hai thành phần thực thi chính:

| Thành phần | Trách nhiệm |
|---|---|
| `KhaiUSAGE.Collector.exe` | Nhận JSON qua stdin, validate, chỉ lấy trường quota cần thiết và ghi snapshot local. |
| `KhaiUSAGE.exe` | Đọc snapshot, kiểm tra dữ liệu, hiển thị quota và cảnh báo. |

Không lưu JSON StatusLine đầu vào đầy đủ: payload có thể chứa đường dẫn dự án, repository hoặc metadata phiên làm việc.

Không cần database, web server, Redis, Docker, IPC server hoặc framework trung gian. Sử dụng file JSON local nhỏ gọn; `FileSystemWatcher` kết hợp kiểm tra lại khi cần thiết để tránh polling liên tục.

### 4.1. Runtime storage

```text
%LOCALAPPDATA%\KhaiUSAGE\
    settings.json
    usage.json
```

Ví dụ `usage.json` (dữ liệu minh họa, không phải schema đã nghiệm thu):

```json
{
  "schemaVersion": 1,
  "source": "claude-code-statusline",
  "updatedAtUtc": "2026-12-07T10:33:00Z",
  "fiveHour": {
    "usedPercentage": 38,
    "resetsAtUtc": "2026-12-07T12:49:00Z"
  },
  "sevenDay": {
    "usedPercentage": 76,
    "resetsAtUtc": "2026-12-10T02:00:00Z"
  }
}
```

### 4.2. Data rules

- Schema có version; chỉ ghi các trường nằm trong allowlist.
- Thời gian lưu theo UTC; giao diện chuyển đổi sang timezone Windows (GMT+7 trong môi trường của chủ dự án).
- Chấp nhận tỷ lệ phần trăm hợp lệ từ 0 đến 100; thiếu hoặc sai kiểu phải thể hiện Unknown / Unavailable, không tự giả định.
- Phân biệt thời điểm Collector nhận dữ liệu với độ mới thực sự của quota phía nhà cung cấp. Không gọi timestamp local là thời điểm server cập nhật nếu nguồn không cung cấp thông tin đó.
- Ghi atomic bằng file tạm cùng thư mục và thay thế đích an toàn; xử lý lỗi I/O và mất nguồn.
- Đồng bộ nhiều Collector chạy đồng thời; không để snapshot lỗi hoặc cũ hơn ghi đè snapshot mới đã xác minh.
- MVP chỉ hỗ trợ một tài khoản đã xác minh. Không trộn quota của nhiều tài khoản, tổ chức hoặc profile.
- Snapshot nhập thủ công phải được gắn nguồn `manual` và không được hiển thị như dữ liệu tự động.
- Không tự reset quota về 0% chỉ vì countdown đã hết.

## 5. Feature Scope

| Tính năng | MVP v0.1.0 | Sau MVP |
|---|:---:|:---:|
| Quota 5 giờ | Yes | |
| Quota tuần | Yes | |
| Countdown reset | Yes | |
| System Tray và popup | Yes | |
| Tự khởi động cùng Windows, opt-in | Yes | |
| Light / Dark / System theme | Yes | |
| Cảnh báo sắp hết quota | Yes | |
| Phân biệt dữ liệu cũ và mới | Yes | |
| Hiển thị % còn lại hoặc đã dùng | Yes | |
| Taskbar Overlay | | v0.2.0 |
| Hỗ trợ nhiều màn hình | | v0.2.0 |
| Desktop Widget | | Tùy chọn |
| ChatGPT / Codex / Gemini | | Tương lai |

Tính năng quota tự động trong bảng phụ thuộc kết quả Phase 0.

### 5.1. Quota colors

| Đã sử dụng | Trạng thái | Màu đề xuất |
|---|---|---|
| 0–59% | Normal | Green `#22A06B` |
| 60–79% | Moderate | Yellow `#DBB044` |
| 80–94% | High | Orange `#EF893E` |
| 95–100% | Critical | Red `#DF4848` |

Cảnh báo mặc định ở ngưỡng 80%, 95% và 100%. Chỉ cảnh báo một lần cho mỗi ngưỡng, mỗi chu kỳ quota; phân biệt quota 5 giờ và quota tuần. Có thể tùy chỉnh hoặc tắt. Không cảnh báo dựa trên dữ liệu lỗi, thiếu hoặc stale như thể đó là dữ liệu mới.

### 5.2. Data states

| Điều kiện | Hiển thị |
|---|---|
| Có dữ liệu hợp lệ | Hiển thị quota và thời điểm cập nhật |
| Không nhận snapshot mới trên 5 phút | Hiển thị thời điểm nhận dữ liệu gần nhất |
| Không nhận snapshot mới trên 15 phút | Stale |
| Claude Code đã đóng | Giữ snapshot gần nhất, đánh dấu stale khi quá hạn |
| Nguồn không hỗ trợ quota | Unavailable |
| Đã đến thời điểm reset | Waiting for update; không tự gán 0% |
| JSON lỗi | Giữ snapshot hợp lệ gần nhất, thông báo lỗi phù hợp |
| Chưa có dữ liệu | N/A |
| Dữ liệu nhập thủ công | Manual, kèm thời điểm nhập |

Ngưỡng 5/15 phút là mặc định dự kiến, không phải cam kết độ mới của dữ liệu server. StatusLine có thể được gọi theo sự kiện hoặc chu kỳ cấu hình, nhưng mỗi lần gọi không nhất thiết có quota mới từ máy chủ.

## 6. Repository Layout

```text
KhaiUSAGE/
├── src/
│   ├── KhaiUSAGE.App/
│   │   ├── Views/
│   │   ├── Services/
│   │   ├── Models/
│   │   └── Assets/
│   └── KhaiUSAGE.Collector/
├── tests/
│   └── KhaiUSAGE.Tests/
├── scripts/
│   ├── setup.ps1
│   ├── uninstall.ps1
│   └── publish.ps1
├── docs/
│   ├── ARCHITECTURE.md
│   ├── SECURITY.md
│   └── TESTING.md
├── .github/
│   └── workflows/
│       └── ci.yml
├── .gitignore
├── KhaiUSAGE.sln
├── README.md
└── LICENSE
```

Đây là cấu trúc đề xuất cho repository mới; không phải cây thư mục hiện có. Chủ dự án quyết định license và quyền public/private trước khi phát hành.

## 7. Security Requirements

Các yêu cầu bắt buộc:

| Hạng mục | Yêu cầu |
|---|---|
| Network | Tiến trình KhaiUSAGE không chủ động gửi HTTP request hoặc telemetry. |
| Authentication | Không có chức năng đăng nhập Claude. |
| Credentials | Không đọc, lưu hoặc truyền OAuth token, cookie, API key hoặc session token. |
| Privileges | Chạy với quyền Standard User, không service đặc quyền. |
| Process | Không inject DLL, hook Explorer hoặc đọc bộ nhớ tiến trình khác. |
| Privacy | Không lưu prompt, response, conversation hoặc JSON StatusLine thô. |
| Dependencies | Tối thiểu, kiểm tra nguồn gốc và phiên bản. |
| Updates | Không tự tải và chạy executable mới. |
| Storage | Chỉ ghi dữ liệu cần thiết trong AppData; không nới lỏng quyền truy cập. |
| Audit | Mã nguồn có thể kiểm tra đầy đủ; release truy vết được về commit cụ thể. |

Nút **Open official usage** mở URL cố định `https://claude.ai/settings/usage` bằng trình duyệt mặc định. KhaiUSAGE không tiếp quản hoặc đọc phiên đăng nhập.

Không tuyên bố rủi ro khóa tài khoản hoặc rủi ro bảo mật bằng 0. Kiến trúc này chủ yếu giảm bề mặt tấn công và tránh sử dụng lại credential ngoài cơ chế chính thức.

### 7.1. Claude Code configuration safety

- Đọc cấu hình thực tế và managed settings trước khi đề xuất tích hợp.
- Không tự ghi đè `settings.json`; giữ nguyên StatusLine cũ nếu có.
- Nếu đã tồn tại StatusLine, đề xuất phương án tương thích và chỉ thực hiện khi được phép; không tự xóa chức năng hiện có.
- Backup chỉ ở local với quyền truy cập phù hợp; không đưa cấu hình hoặc backup lên GitHub.
- Uninstall chỉ đảo ngược các thay đổi do KhaiUSAGE tạo ra; không ghi đè các chỉnh sửa khác phát sinh sau khi cài.
- Script setup/uninstall tương thích Windows PowerShell 5.1 nếu được xác nhận là môi trường mục tiêu. Không tự hạ ExecutionPolicy toàn máy.

## 8. Development Roadmap

### Phase 0 — Feasibility & Security Audit (BLOCKER)

- [ ] Xác minh phiên bản Claude Code và tài khoản Claude Team.
- [ ] Kiểm tra các trường StatusLine được cung cấp trên tài khoản thật.
- [ ] Đối chiếu quota và thời điểm reset với trang Usage chính thức.
- [ ] Kiểm tra tương thích CLI / VS Code extension / Claude Desktop.
- [ ] Kiểm tra managed settings và cấu hình StatusLine cũ.
- [ ] Xác nhận probe không truy cập credential và không lưu JSON gốc.
- [ ] Báo cáo GO / NO-GO có bằng chứng.

**Exit gate:** Có nguồn dữ liệu tự động hợp lệ trên tài khoản cần hỗ trợ, hoặc chủ dự án chấp thuận fallback thủ công. Nếu không, dừng trước khi code UI.

### Phase 1 — Core Collector (v0.1.0-alpha)

- [ ] Khởi tạo repository và solution sau khi được phép.
- [ ] Parse JSON từ stdin, validate schema và allowlist fields.
- [ ] Ghi snapshot atomic; xử lý lỗi, mất nguồn và nhiều phiên đồng thời.
- [ ] Xử lý các trường thiếu, sai kiểu, timestamp lỗi và dữ liệu stale.
- [ ] Viết unit tests với dữ liệu synthetic hoặc đã được lọc an toàn.
- [ ] Xác minh không ghi payload thô, không mở kết nối mạng.

**Exit gate:** Collector có test tái lập, ghi đúng snapshot từ nguồn đã xác minh, không can thiệp StatusLine hiện có ngoài thay đổi đã được duyệt.

### Phase 2 — Desktop Application (v0.1.0-beta / MVP)

- [ ] System Tray icon và popup usage.
- [ ] Quota bars, countdown và các trạng thái dữ liệu.
- [ ] Settings, theme và lựa chọn % đã dùng / còn lại.
- [ ] Notification thresholds và chống thông báo trùng.
- [ ] Opt-in auto start, single-instance, thoát ứng dụng an toàn.
- [ ] Nút mở trang Usage chính thức.
- [ ] Kiểm thử Windows thực tế; đo performance.

**Exit gate:** MVP hoạt động đúng trên tài khoản mục tiêu và Windows 11, có bằng chứng nghiệm thu.

### Phase 3 — Taskbar Overlay (v0.2.0)

- [ ] Overlay góc trái taskbar với hai thanh quota nhỏ.
- [ ] Xác định vùng trống an toàn, không che Start hoặc icon khác.
- [ ] Xử lý DPI scaling, theme, taskbar alignment và nhiều màn hình.
- [ ] Ẩn đúng khi fullscreen, auto-hide hoặc không đủ vùng trống.
- [ ] Khôi phục sau Explorer restart, sleep/resume, thay đổi màn hình.
- [ ] Fallback về System Tray nếu không tương thích.
- [ ] Không dùng DLL Injection, Explorer patching hoặc unsupported hooks.

**Exit gate:** Kiểm thử trên Windows thật, overlay không cản trở thao tác hệ thống; có fallback hoạt động.

### Phase 4 — Production Hardening (v1.0.0)

- [ ] Audit toàn bộ mã nguồn và dependency tại commit SHA xác định.
- [ ] Kiểm thử Windows thực tế và báo cáo network/credential access.
- [ ] Đóng gói portable, setup và uninstall có rollback.
- [ ] GitHub Actions CI: restore, build, test và kiểm tra dependency.
- [ ] Release artifact có SHA-256 checksum và thông tin commit nguồn.
- [ ] README, SECURITY, ARCHITECTURE, TESTING và hướng dẫn sử dụng.
- [ ] Chủ dự án nghiệm thu trước khi publish hoặc triển khai.

## 9. Performance Budget

| Chỉ số | Mục tiêu |
|---|---:|
| RAM idle (working set) | ≤ 60 MB |
| CPU idle trung bình | ≤ 0.5% |
| Cập nhật UI sau khi snapshot đổi | ≤ 1 giây |
| Network requests từ KhaiUSAGE | 0 |

Đây là mục tiêu, chưa phải benchmark. Đo trên Windows 11 thật, ghi rõ cấu hình máy, phiên bản build, chế độ tray/overlay và phương pháp đo. Không đánh đổi bảo mật hoặc độ ổn định chỉ để đạt một chỉ số hiệu năng.

## 10. Acceptance Checklist

### 10.1. Nguồn dữ liệu

- [ ] Xác minh StatusLine trên Claude Team thật.
- [ ] Đối chiếu quota 5 giờ và tuần với Usage chính thức.
- [ ] Không hiển thị 0% giả khi thiếu dữ liệu.
- [ ] Hiển thị chính xác thời điểm reset và timezone GMT+7.
- [ ] Phân biệt manual, unavailable, stale và waiting for update.

### 10.2. Bảo mật

- [ ] Không đọc token, cookie hoặc API key.
- [ ] Không phát sinh lưu lượng mạng từ ứng dụng/Collector trong các luồng đã test.
- [ ] Không lưu prompt, response và lịch sử Claude.
- [ ] Không inject DLL hoặc yêu cầu Administrator.
- [ ] Kiểm tra mã nguồn, dependency và artifact phát hành.

### 10.3. Giao diện và ổn định

- [ ] Hiển thị đúng trên Windows 11 thực tế.
- [ ] Overlay không che nút hoặc icon taskbar (khi nghiệm thu v0.2.0).
- [ ] Hoạt động sau sleep, reboot và Explorer restart.
- [ ] Không làm hỏng snapshot khi nhiều phiên Claude Code chạy đồng thời.
- [ ] Xử lý mất mạng, mất nguồn, JSON lỗi và thay đổi đồng hồ.
- [ ] Đo và đánh giá Performance Budget.

### 10.4. Triển khai

- [ ] Build và unit tests thành công.
- [ ] Kiểm thử trên tài khoản và máy Windows thật.
- [ ] Có commit SHA và báo cáo audit tương ứng; ghi rõ working tree có thay đổi hay không.
- [ ] Uninstall khôi phục các thay đổi cấu hình của KhaiUSAGE an toàn.
- [ ] Có hướng dẫn rollback và bằng chứng kiểm thử khôi phục.

**PASS policy:** Chỉ đánh dấu PASS khi có bằng chứng phù hợp với từng tiêu chí. Mock test không chứng minh hoạt động trên tài khoản Team hoặc Windows thật. Nếu không có môi trường kiểm thử, ghi NOT TESTED / BLOCKED.

## 11. Verified / Assumption / Unknown

| Hạng mục | Trạng thái | Ghi chú |
|---|---|---|
| .NET 10 là LTS | Verified (tài liệu) | Kiểm tra SDK/bản vá khi triển khai. |
| StatusLine là tính năng chính thức | Verified (tài liệu) | Không suy ra mọi tài khoản đều có quota fields. |
| Windows có System Tray API | Verified (tài liệu) | Chưa có kiểm thử KhaiUSAGE. |
| Claude Team có quota theo thành viên | Verified (tài liệu) | Chưa đối chiếu tài khoản cụ thể. |
| Overlay mô phỏng vị trí thời tiết | Assumption | Cần kiểm thử Windows thật. |
| Đạt mục tiêu RAM/CPU | Assumption | Chưa benchmark. |
| StatusLine có quota trên tài khoản Claude Team mục tiêu | Unknown | Blocker Phase 0. |
| Tương thích Claude Desktop và VS Code extension | Unknown | Kiểm tra từng môi trường. |
| Repository, commit SHA | Unknown | Chưa tạo hoặc audit repository trong plan này. |
| Kết quả kiểm thử thực tế | Unknown | Chưa thực hiện. |

## 12. Warnings & Rollback

- **Claude Team:** Nếu không có nguồn quota tự động phù hợp, không lách bằng OAuth hoặc API ngầm. Dừng và báo cáo lựa chọn thủ công.
- **Taskbar Overlay:** Windows Update, DPI, auto-hide hoặc fullscreen có thể thay đổi hành vi. Giữ System Tray dự phòng, cho phép tắt overlay ngay.
- **Cấu hình Claude:** Không ghi đè cấu hình hiện tại hoặc managed settings; backup trước khi chỉnh, kiểm tra conflict khi rollback.
- **Race condition:** Nhiều phiên có thể cung cấp snapshot khác thời điểm hoặc khác tài khoản. Không trộn quota; đảm bảo atomic writes và xử lý cạnh tranh ghi file.
- **Mất nguồn:** Không để file tạm hoặc snapshot bị ghi dở trở thành dữ liệu hợp lệ.
- **Mất mạng / nguồn dữ liệu chậm:** Hiển thị snapshot cũ có cảnh báo; không giả lập quota và không tự gọi API ngầm để refresh.
- **Dữ liệu nhạy cảm:** Không đưa JSON đầu vào, cấu hình, token hoặc thông tin công việc vào log, test fixtures hoặc repository.
- **Supply chain:** Kiểm tra dependency, CI, artifact, chữ ký/checksum khi phù hợp; checksum không tự chứng minh phần mềm an toàn.
- **Tương thích SDK:** Xác minh bản .NET và Windows thực tế; không sử dụng API không được hỗ trợ cho tích hợp taskbar.
- **Triển khai:** Không tự commit, push, publish, cài đặt hoặc chỉnh cấu hình máy người dùng khi chưa được phép.

### 12.1. Rollback tối thiểu

1. Thoát KhaiUSAGE và tắt auto start do ứng dụng tạo.
2. Khôi phục riêng cấu hình StatusLine đã thay đổi sau khi kiểm tra không có chỉnh sửa mới cần giữ lại.
3. Gỡ ứng dụng hoặc xóa bản portable; giữ hoặc xóa snapshot/settings local theo lựa chọn người dùng.
4. Kiểm tra Claude Code hoạt động với StatusLine ban đầu và không còn tiến trình KhaiUSAGE chạy.
5. Ghi nhận kết quả rollback; không tuyên bố thành công khi chưa xác minh.

## 13. Official References

Dùng các tài liệu chính thức sau làm điểm bắt đầu; kiểm tra lại nội dung và phiên bản tại thời điểm thực hiện Phase 0.

- Claude Code StatusLine: <https://code.claude.com/docs/en/statusline>
- Claude Code Legal and Compliance: <https://code.claude.com/docs/en/legal-and-compliance>
- Claude Code Settings: <https://code.claude.com/docs/en/settings>
- Claude Usage: <https://claude.ai/settings/usage>
- Anthropic Support: <https://support.claude.com/>
- .NET Support Policy: <https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core>
- WPF Overview: <https://learn.microsoft.com/en-us/dotnet/desktop/wpf/overview/>
- Windows Notification Area: <https://learn.microsoft.com/en-us/windows/win32/shell/notification-area>
- Windows Widgets Overview: <https://learn.microsoft.com/en-us/windows/apps/develop/widgets/>

## 14. Handoff — Công việc đầu tiên

Giao tài liệu này cho Claude Code hoặc coding agent dưới dạng `PLAN.md`.

**Chỉ thực hiện Phase 0 trước.** Đọc toàn bộ plan và tài liệu chính thức, kiểm tra môi trường hiện tại trong phạm vi được phép, xác minh nguồn quota trên Claude Team. Chưa dựng UI, chưa cài Windhawk, chưa chỉnh cấu hình lâu dài và chưa tự commit/push.

Báo cáo bắt buộc sau Phase 0:

```text
Phase 0 - Feasibility & Security Report

1. Environment / Versions / Account type
2. Scope & permissions
3. Official documentation evidence
4. Existing configuration audit (redacted)
5. Real StatusLine quota availability
6. Comparison with official Usage page
7. CLI / VS Code / Desktop compatibility
8. Verified / Assumption / Unknown
9. Warnings & rollback
10. GO / NO-GO and next steps
```

Chỉ triển khai Phase 1 sau khi đạt exit gate và được chủ dự án cho phép. Không tự chọn giải pháp làm tăng rủi ro tài khoản hoặc bề mặt tấn công để vượt qua blocker.

---

**Product principles:** Privacy First · Lightweight · Local Only · Auditable · No Credentials · Windows Native.
