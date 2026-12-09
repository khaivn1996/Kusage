# Phase 2 - Desktop Application Report — KhaiUSAGE v0.1.0-beta

- **Ngày:** 09/12/2026 · Windows 11 Pro 10.0.26300 x64 · Claude Code CLI 2.1.340 · tài khoản Claude Team
- **Kết luận đề xuất:** **PASS có điều kiện**. Mọi chức năng MVP đạt khi chạy thật. Lỗi Disconnect/Connect thỉnh thoảng thất bại đã được tìm ra nguyên nhân, sửa và xác minh (mục 5.1). Đã điều tra RAM: **không có rò rỉ**, nhưng mức RAM của WPF vượt ngân sách (mục 5.2). Có một giới hạn sản phẩm cần chủ dự án quyết định: Claude Desktop không cung cấp dữ liệu (mục 5.3).
- **Git:** toàn bộ Phase 2 đang nằm trong git index, **chưa commit**. Base là `4a2fe12` (Phase 1).
- **Bản đã cài:** `%LOCALAPPDATA%\Programs\KhaiUSAGE`
  - `KhaiUSAGE.exe`: SHA-256 `33557372C5018BD783DE374272C811D90CDC4E8095E15B80FBE299B98FD70CC0`
  - `KhaiUSAGE.Collector.exe`: SHA-256 `38107E0A75539E3742BBD2B29B31B7BE5CBFFD92DBC50804365F3B575705F7A8`

## 1. Quy trình

- **Thiết kế** (đã duyệt): [docs/superpowers/specs/2026-12-09-phase2-tray-app-design.md](docs/superpowers/specs/2026-12-09-phase2-tray-app-design.md). **Kế hoạch:** [docs/superpowers/plans/2026-12-09-phase2-tray-app.md](docs/superpowers/plans/2026-12-09-phase2-tray-app.md).
- **Triển khai:** gồm 10 task: 1–8, 4b (gộp phần ghi file atomic) và 9a. Mỗi task do một subagent riêng làm theo TDD, sau đó một reviewer độc lập kiểm tra cả spec lẫn chất lượng code. Ba task (5, 6, 9a) phải sửa 1 vòng.
- **Review toàn bộ nhánh:** kết luận "With fixes", có 3 lỗi Important (lệnh `statusLine` bị vô hiệu dưới PowerShell, instance test sửa cấu hình thật, crash không để lại log). Cả 3 đã sửa và re-review đạt.
- **Kết quả cuối:** **300/300 test pass**, Release build 0 warning. Con số này gồm các test viết thêm trong lúc nghiệm thu: thử lại khi file bị khóa, và kiểm tra window được GC thu hồi.

## 2. Checklist Phase 2 (§8 PLAN.md)

| Hạng mục | Kết quả | Bằng chứng |
|---|---|---|
| Icon khay + popup | **PASS** | Icon hiện "28" nền xanh. Popup: 5h 28%, Weekly 26%, đếm ngược, Last updated. Chủ dự án xác nhận |
| Số liệu khớp trang Usage chính thức | **PASS** | Icon, popup và trang `claude.ai/settings/usage` khớp nhau (chủ dự án xác nhận) |
| Quota bars, countdown, trạng thái dữ liệu | **PASS** (unit test) + thấy thật | Fresh/Aging/Stale/Waiting/N/A có test. N/A ("–" xám) thấy thật trước khi có dữ liệu |
| Theme Light/Dark/System | **PASS** | Đổi ngay trong Settings (chủ dự án xác nhận) |
| Hiển thị % đã dùng / còn lại | **PASS** | Chế độ Remaining: icon hiện "72", tooltip có chữ "left" (chủ dự án xác nhận) |
| Cảnh báo ngưỡng, không lặp | **PASS** | Instance test (`--data-dir` tạm, dữ liệu giả): balloon 85% rồi 96% đều hiện. `notify-state.json` có khóa 80 và 95, không báo lặp |
| Kết nối / Ngắt kết nối Claude Code | **PASS** (sau khi sửa lỗi ở mục 5.1) | Connect chỉ thêm `statusLine` (đường dẫn trần) vào cuối file, backup trùng hash gốc. Disconnect trả file về **đúng từng byte**: backup tạo ngay sau Disconnect có hash `D59ACB03…`, trùng bản gốc. Sau khi sửa: 80 lần ghi liên tiếp trên file thật không lỗi, chủ dự án bấm Disconnect/Connect 5 lần đều thành công |
| Collector chạy từ Claude Code thật | **PASS** | `claude` CLI ghi `usage.json` (5h 28%, 7d 26%), status line hiện `5h 28% \| 7d 26%` |
| Single instance, thoát an toàn | **PASS** | Lần chạy thứ hai chỉ mở popup rồi thoát. Exit qua menu của instance test: icon biến mất, icon chính còn, không có `crash.log` |
| Khôi phục sau Explorer restart | **PASS** | Icon tự hiện lại (chủ dự án xác nhận) |
| Open official usage | **PASS** (code + review) | URL cố định, mở bằng trình duyệt mặc định |
| Auto start (opt-in) | **NOT TESTED trên máy thật** | Có unit test trên registry key riêng cho test. Chưa bật trên khóa Run thật |
| Reset data | **NOT TESTED trên máy thật** | Có unit test (xóa dưới cùng mutex với Collector) |
| Sleep/resume | **NOT TESTED** | Code có xử lý `PowerModeChanged`. Chưa thử thật |
| Nhiều màn hình / DPI khác nhau | **NOT TESTED** | Một màn hình, DPI hiện tại hiển thị đúng |
| Claude Desktop / VS Code gọi statusLine | **Không** (Desktop, phiên đang chạy) · VS Code NOT TESTED | Mục 5.3: quota tăng 28% → 42% do dùng Claude Desktop, nhưng `usage.json` không đổi trong 35 phút. Một lệnh CLI cập nhật ngay lên 42% |
| Claude Code chạy statusLine qua PowerShell (máy không có Git Bash) | **NOT TESTED** | Máy này có Git Bash. Dạng đường dẫn trần được thiết kế cho cả hai shell |

## 3. Bảo mật

- Không có `System.Net.*` trong assembly của App và Collector, không có NuGet package nào. Grep `src/` không thấy `HttpClient`, `Socket` hay `WebRequest`.
- Không đọc token hay cookie. Registry chỉ ghi HKCU Run khi người dùng bật; HKLM/HKCU Policies chỉ đọc. Manifest dùng `asInvoker`.
- `settings.json` của Claude chỉ bị sửa ở khóa `statusLine`, có backup trước, ghi atomic, phát hiện được khi file bị sửa đồng thời, và từ chối symlink.
- Instance chạy `--data-dir` (chế độ test) không thể Connect hay bật Start with Windows trên cấu hình thật.
- Backup trong `%LOCALAPPDATA%\KhaiUSAGE\backups` là bản sao đầy đủ của `settings.json` (README có cảnh báo). Mỗi lần Connect/Disconnect tạo một bản, nên đến giờ đã có thêm vài bản. Backup của harness tái hiện nằm ở thư mục tạm và đã xóa.

## 4. Hiệu năng (§9)

| Chỉ số | Đo được | Ngân sách | Đánh giá |
|---|---|---|---|
| RAM working set, mới khởi động / rảnh 5 phút, chưa mở UI (bản publish tạm) | 71 MB (private 21 MB) | ≤ 60 MB | **Vượt** |
| RAM working set, sau 43 phút dùng thật (đã mở popup/Settings nhiều lần) | **176 MB** (private 97 MB), giữ ổn định khi rảnh 3 phút | ≤ 60 MB | **Vượt nhiều** |
| RAM sau thêm 10 lần mở/đóng popup và 3 lần mở/đóng Settings | 190,5 MB (private 108 MB) | — | Không phải rò rỉ (mục 5.2) |
| Bản đã sửa, sau khi dùng UI | 179 MB (private 102 MB) | ≤ 60 MB | **Vượt** |
| CPU rảnh | 0 – 0,03% của một core | ≤ 0,5% | Đạt |
| Ghi `usage.json` → app xử lý xong | ~284 ms (chưa tính thời gian vẽ icon) | ≤ 1 s | Đạt |
| Collector mỗi lần chạy | ~102 ms | — | — |

## 5. Phát hiện chính khi nghiệm thu

### 5.1. Lỗi: Disconnect/Connect thỉnh thoảng thất bại — **đã sửa**

- **Triệu chứng** (chủ dự án báo): lúc 12:43, Disconnect báo "Could not write…". `settings.json` vẫn giữ `statusLine`, nên trạng thái vẫn là Connected và nút Connect bị khóa.
- **Tái hiện:** harness gọi đúng `ClaudeIntegration` của app, chạy 20 vòng Disconnect → Connect trên file thật. Một lần thất bại với lỗi `Unable to remove the file to be replaced`, tức `ERROR_UNABLE_TO_REMOVE_REPLACED` (1175) từ `File.Replace`.
- **Nguyên nhân gốc:** máy chạy 14 tiến trình `claude.exe`. Chúng đọc lại `settings.json` mỗi khi file đổi, và mở file mà không cho phép xóa (thiếu `FILE_SHARE_DELETE`). Nếu `File.Replace` chạy đúng vào khoảnh khắc đó (vài mili giây), Windows từ chối.
- **Cách sửa:** `AtomicFile` (dùng chung cho mọi lần ghi) thử lại tối đa 5 lần, tổng cộng khoảng 1,5 giây, nhưng **chỉ** với các lỗi khóa tạm thời: 32 (sharing violation), 33 (lock violation) và 1175. Trước mỗi lần thử, app kiểm tra lại xem `settings.json` có bị người khác sửa không. Lỗi 1176/1177 có thể để lại file đích ở trạng thái đã đổi tên, nên không thử lại.
- **Kiểm chứng:**
  - Viết 3 test mới trước khi sửa: thử lại thành công khi khóa được nhả; báo lỗi và giữ nguyên file khi khóa không bao giờ nhả; kiểm tra lại nội dung trước mỗi lần thử. Trước khi sửa, 2 test fail đúng lý do.
  - Harness 40 vòng (80 lần ghi) trên file thật: **0 lỗi**.
  - Chủ dự án bấm Disconnect/Connect 5 lần trên bản đã cài: đều thành công.
- **Hiểu nhầm liên quan:** icon chuyển xám và giữ số 28 **không phải do Disconnect/Connect**. Dữ liệu nhận lần cuối lúc 12:25, nên đến khoảng 12:40 thì cũ hơn 15 phút và chuyển sang trạng thái Stale, đúng thiết kế. Popup có ghi rõ "Stale · Last received 12:25". Xem thêm mục 5.3.

### 5.2. Điều tra RAM — **không có rò rỉ**

- Viết harness chạy trong test, mở/đóng popup và Settings thật trên STA thread, ép GC full, rồi dùng `WeakReference` kiểm tra:
  - 40/40 popup và 40/40 Settings đều được GC thu hồi; managed heap sau GC không tăng (≤ 28 KB).
  - Thêm `Application` và theme Dark: chạy 200 vòng mỗi loại, managed heap đứng ở ~4 MB. Private bytes chững lại ở ~100–116 MB rồi giảm dần, không tăng tuyến tính.
- **Kết luận:** mức tăng quan sát được là rác chưa được GC thu hồi (vì không có áp lực bộ nhớ) cộng với bộ nhớ native của WPF (render, font, segment của GC chưa trả về hệ điều hành). Không phải window bị giữ lại.
- Đã giữ 2 test `WindowLifetimeTests` làm regression test, để phát hiện nếu sau này window bị giữ lại.
- **RAM vẫn vượt ngân sách:** khoảng 71 MB khi chưa mở UI, 170–190 MB sau khi dùng. Đây là đặc tính của WPF; theo spec §4, chủ dự án quyết giữ WPF hay chuyển sang WinForms (phương án B). Một cách giảm nhẹ có thể cân nhắc: gọi `GC.Collect` cộng với trim working set sau khi đóng UI. Chưa làm.

### 5.3. Giới hạn sản phẩm: Claude Desktop không cung cấp dữ liệu

- Trong khoảng 12:25–13:00, quota 5h tăng 28% → 42%, chủ yếu do dùng phiên Claude Desktop (Code tab) này. `usage.json` không đổi trong suốt thời gian đó.
- Chạy đúng một lệnh `claude` CLI, `usage.json` cập nhật ngay lên 5h 42%, tuần 28%. Kết nối vẫn đúng; chỉ là phiên Desktop không gọi statusLine. Lưu ý: phiên Desktop này mở *trước* lúc Connect, nên chưa thử một phiên Desktop mới.
- **Hệ quả:** nếu chủ yếu dùng Claude Desktop hoặc VS Code, app sẽ thường ở trạng thái Stale. Theo nguyên tắc bảo mật (§3.2: không token, không cookie, không API không chính thức), không có cách nào để app tự lấy quota. Cần chủ dự án quyết định hướng đi.

## 6. Verified / Assumption / Unknown

| Hạng mục | Trạng thái |
|---|---|
| End-to-end Claude Code CLI → Collector → App trên Team | Verified |
| Disconnect trả `settings.json` về đúng từng byte | Verified (hash) |
| Cảnh báo, theme, chế độ Remaining, Explorer restart, Exit qua menu | Verified (chủ dự án quan sát) |
| Dạng lệnh `statusLine` trần chạy được dưới PowerShell | Assumption (theo docs + phân tích; chưa có máy không có Git Bash) |
| Không có rò rỉ khi mở/đóng UI | Verified (WeakReference + GC, 200 vòng) |
| Lỗi 1175 khi Claude Code đang đọc `settings.json`, và việc thử lại xử lý được | Verified (tái hiện + 80 lần ghi không lỗi) |
| Phiên Claude Desktop đang chạy không gọi statusLine | Verified (quota 28→42% không vào `usage.json`). Phiên Desktop mới và VS Code: Unknown |
| Sleep/resume, nhiều màn hình, Start with Windows, Reset data trên máy thật | NOT TESTED |

## 7. Trạng thái máy sau nghiệm thu

Xem mục 9.4 (trạng thái mới nhất, sau khi chuyển sang mod).

## 8. Đề xuất tiếp theo

1. ~~Quyết định về RAM của WPF~~: **chủ dự án quyết định giữ WPF** (09/12/2026), chấp nhận mức RAM vượt ngân sách §9.
2. ~~Hướng xử lý giới hạn Claude Desktop/VS Code (mục 5.3)~~: **đã giải quyết bằng mod**, xem mục 9.
3. Commit khi chủ dự án cho phép.
4. Ghi chú để làm sau: thử trên máy không có Git Bash (giờ chỉ ảnh hưởng statusLine cũ), thử VS Code, sleep/resume, nhiều màn hình.

## 9. Bổ sung: nguồn dữ liệu bằng mod Claude Code (09/12/2026)

Thiết kế: [docs/superpowers/specs/2026-12-09-claude-mod-feed-design.md](docs/superpowers/specs/2026-12-09-claude-mod-feed-design.md) · Kế hoạch: [docs/superpowers/plans/2026-12-09-claude-mod-feed.md](docs/superpowers/plans/2026-12-09-claude-mod-feed.md)

### 9.1. Vì sao

Mục 5.3 cho thấy Claude Desktop không gọi statusLine, nên app thường Stale. Một thử nghiệm cho thấy mod Claude Code đọc được `$.session.usage().rateLimits` ngay trong Code tab của Desktop. Mod không tốn token và không gửi request mạng thêm. `session.measure` tự báo mỗi khi quota đổi một điểm (59→60% đo thật).

### 9.2. Đã làm

- **Mod `khaiusage-feed`** (`mod/`, marketplace dạng thư mục `khaiusage`):
  - Gửi quota (chỉ 5h/tuần: % và thời điểm reset) vào `KhaiUSAGE.Collector.exe` khi phiên bắt đầu, khi quota đổi, và sau mỗi lượt làm việc (tối đa 1 lần/60 s).
  - Đường dẫn Collector tự suy từ vị trí của mod.
  - Không gọi model, không dùng mạng (`network.hosts: []`), không ghi file. Lỗi bị nuốt, không làm chậm phiên.
- **Settings:**
  - Trạng thái mod (Not installed / Installed / Installed elsewhere / Disabled / CLI not found / Too old / Mod files missing / Unknown) với các nút Install, Reinstall, Enable, Remove. Các nút chạy lệnh `claude plugin` chính thức ở luồng nền.
  - Nút Connect statusLine bị bỏ; chỉ giữ Disconnect để dọn cấu hình cũ.
  - Cảnh báo khi policy tổ chức có thể chặn mod.
  - Chế độ test (`--data-dir`/`--claude-settings`) khóa mọi nút mod.
- **`publish.ps1`:** chạy test của mod, rồi copy `mod\` bằng `robocopy /MIR`, không kèm file test.
- **Quy trình:** 4 task theo TDD, mỗi task có reviewer riêng; Task 2 sửa 2 vòng (shim `.cmd` an toàn, đọc `plugin list` trước khi gỡ), Task 4 sửa 1 vòng (độ chính xác của README). Review toàn bộ cho kết luận "With fixes", 1 lượt sửa gộp 11 mục, re-review đạt.
- **Kết quả:** **399/399 test C#**, **16/16 test mod**, `claude plugin validate` đạt.

### 9.3. Nghiệm thu trên máy thật

| Hạng mục | Kết quả | Bằng chứng |
|---|---|---|
| Install mod từ Settings | **PASS** | Settings báo Installed. `claude plugin list --json`: `khaiusage-feed@khaiusage` 0.2.0, scope user, enabled, `readFromFolder` = `%LOCALAPPDATA%\Programs\KhaiUSAGE\mod\khaiusage-feed`. Marketplace `khaiusage` trỏ đúng thư mục `mod` |
| Cập nhật khi chỉ dùng Claude Desktop | **PASS** | Phiên Code tab mới: `usage.json` cập nhật lúc 09:39:01 UTC (trước đó 08:04 UTC). 5h 35% (cửa sổ mới, reset 21:20 VN, đã thay cửa sổ cũ ở 100%), tuần 44% |
| Khớp menu khay của Claude Desktop | **PASS** | Chủ dự án xác nhận icon "35" nền xanh khớp với Desktop |
| Không nháy cửa sổ console khi Desktop chạy Collector | **PASS** | Chủ dự án quan sát, không thấy cửa sổ nào |
| Disconnect statusLine cũ | **PASS** | So với `settings.json` trước khi cài mod: chỉ bỏ `statusLine`, thêm `extraKnownMarketplaces.khaiusage` và `enabledPlugins["khaiusage-feed@khaiusage"]` (do CLI ghi); mọi khóa khác giữ nguyên |
| `crash.log` | Không có | — |
| Remove mod | **NOT TESTED** | Có unit test; chưa chạy thật vì chủ dự án dùng mod hằng ngày |
| VS Code extension | **NOT TESTED** | Tài liệu nói dùng chung plugin user scope |

### 9.4. Trạng thái máy hiện tại

- KhaiUSAGE chạy từ `%LOCALAPPDATA%\Programs\KhaiUSAGE`; mod `khaiusage-feed` đã cài và bật; **không còn `statusLine`**.
- `~/.claude/settings.json` có thêm `extraKnownMarketplaces.khaiusage` và `enabledPlugins["khaiusage-feed@khaiusage"]`.
- Muốn gỡ hết: Settings → Remove mod, thoát app, rồi xóa `%LOCALAPPDATA%\Programs\KhaiUSAGE` và `%LOCALAPPDATA%\KhaiUSAGE` (gồm cả backup của `settings.json`).
- Start with Windows chưa bật.

### 9.5. Giới hạn còn lại

- Quota dùng qua tab Chat thường hoặc claude.ai chỉ hiện ở lần cập nhật kế tiếp từ một phiên Code.
- License: chủ dự án giao cho người thực hiện chọn; đã áp dụng **MIT** cho cả repo (`LICENSE`) và mod (`plugin.json`).
- Reinstall gỡ plugin trước rồi mới kiểm marketplace; nếu thất bại, bấm Install để cài lại.
