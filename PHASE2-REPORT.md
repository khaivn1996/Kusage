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

- KhaiUSAGE đang chạy từ `%LOCALAPPDATA%\Programs\KhaiUSAGE`, ở trạng thái **Connected**, đúng theo lựa chọn "Disconnect rồi Connect lại" của chủ dự án.
- `~/.claude/settings.json` có thêm khóa `statusLine` (hash `43C38BE5…`).
- Muốn quay về như cũ: mở Settings, bấm Disconnect (hash sẽ về `D59ACB03…`), thoát app, rồi xóa `%LOCALAPPDATA%\Programs\KhaiUSAGE` và `%LOCALAPPDATA%\KhaiUSAGE`.
- Start with Windows chưa bật. Không có `crash.log`.

## 8. Đề xuất tiếp theo

1. Chủ dự án quyết định về RAM của WPF: chấp nhận, thử giảm (GC cộng trim working set sau khi đóng UI), hoặc chuyển sang WinForms.
2. Chủ dự án quyết định hướng xử lý giới hạn Claude Desktop/VS Code (mục 5.3).
3. Commit Phase 2 khi chủ dự án cho phép.
4. Ghi chú để làm sau: thử trên máy không có Git Bash, thử phiên Claude Desktop mới và VS Code, sleep/resume, nhiều màn hình.
