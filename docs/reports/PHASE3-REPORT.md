# Phase 3 - Taskbar Overlay Report — KhaiUSAGE

Ngày: 10/12/2026 · Baseline: commit `1ecdd2c` · Trạng thái: **nghiệm thu đạt trên máy thật, chưa commit**

## 1. Phạm vi

KhaiUSAGE có thêm một overlay nhỏ ở góc trái taskbar Windows 11, thay đúng chỗ ô thời tiết của Widgets. Overlay hiện 2 thanh quota (5h và 7d), dùng cùng dữ liệu với icon khay.

- Spec (đã duyệt): `docs/superpowers/specs/2026-12-09-phase3-taskbar-overlay-design.md`. Cuối spec có mục "Deviations (implementation)" ghi các điểm triển khai khác thiết kế ban đầu.
- Plan: `docs/superpowers/plans/2026-12-09-phase3-taskbar-overlay.md`
- Cách làm: overlay là một cửa sổ WPF riêng, topmost, không nhận focus (`WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`). Vị trí taskbar đọc bằng API công khai: `SHAppBarMessage`, `GetWindowRect`, `GetDpiForWindow`, `SHQueryUserNotificationState`, WinEvent out-of-context, `TaskbarCreated`, cùng UI Automation chỉ đọc (`StartButton`, `WidgetsButton`).
- **Không** inject DLL, **không** hook Explorer, **không** `SetParent` vào taskbar, **không** ghi registry. Không cần Administrator.

## 2. Quy trình

Triển khai bằng subagent, review theo từng task, rồi review toàn bộ, gồm:

| Task | Nội dung | Kết quả review |
|---|---|---|
| 1 | `OverlayPlacement` (quyết định hiện/ẩn, thứ tự ưu tiên lý do), `OverlayPresenter`, setting `ShowOnTaskbar` | Sạch |
| 2 | `TaskbarProbe` (Win32 + UIA chỉ đọc) | Sạch |
| 3 | `OverlayController`, `TaskbarOverlayWindow`, gắn vào App, neo popup, menu chuột phải | 1 vòng sửa (CPU khi ẩn 0,78% → 0,07%) |
| 4 | Mục **Taskbar** trong Settings, README | Sạch |
| Review toàn bộ | Model mạnh nhất, base `1ecdd2c` | "With fixes": 2 Important và 6 Minor, đã sửa trong 1 lượt, review lại sạch |

Test: **573/573 pass**, build Release 0 warning.

## 3. Khi nào overlay ẩn

Overlay tự ẩn và Settings ghi lý do khi: tắt trong Settings; nút Widgets đang bật; taskbar căn trái; taskbar tự ẩn; taskbar không nằm ở cạnh dưới; không đủ chỗ trước nút Start; có app toàn màn hình; không đọc được bố cục taskbar; hoặc gặp lỗi. Với ba trường hợp Widgets, căn trái và tự ẩn, Settings có thêm nút **Open taskbar settings**.

## 4. Nghiệm thu trên máy thật (10/12/2026)

Máy: Windows 11 Pro 10.0.26300, 1920×1080, scale 100%. App publish bằng `scripts\publish.ps1` (573/573 test pass trong lúc publish).

| # | Kiểm tra | Kết quả |
|---|---|---|
| 1 | Widgets bật → overlay ẩn, Settings ghi đúng lý do, có nút Open taskbar settings | Đạt |
| 1 | Tắt Widgets → overlay hiện trong ~2 s ở góc trái (cửa sổ 8,1032–180,1080), không che Start | Đạt |
| 1 | Click mở/đóng popup, chuột phải mở menu, tooltip hiện, không cướp focus | Đạt |
| 2 | Taskbar căn trái / tự ẩn → ẩn kèm đúng lý do, bỏ ra thì hiện lại | Đạt |
| 2 | Video full-screen / F11 → không đè; thoát full-screen thì hiện lại | Đạt |
| 2 | Snipping Tool (Win+Shift+S) ở góc dưới-trái: không bị chặn, không mở popup | Đạt |
| 2 | Bấm taskbar, mở/đóng Start: overlay vẫn nằm trên taskbar | Đạt |
| 3 | Restart Explorer → overlay hiện lại sau vài giây | Đạt |
| 3 | Bật/tắt Widgets → ẩn/hiện trong ~2 s | Đạt |
| 3 | Đổi theme Light/Dark: chữ và nền đổi theo | Đạt |
| 3 | Scale 125%: đúng tỷ lệ, không cắt chữ, không che Start | Đạt |
| 3 | Sleep/resume → overlay hiện lại | Đạt |
| — | `crash.log` | Không có |

## 5. Hiệu năng (đo bằng `TotalProcessorTime`, mỗi lần 60 s)

| Trạng thái | CPU app (% một core) | Ghi chú |
|---|---|---|
| Overlay ẩn (Widgets bật), ổn định | 0,067–0,073 | Mục tiêu ≤ 0,1% |
| 2–3 phút đầu sau khởi động | ~0,2 | .NET JIT tiering chạy nền |
| Tắt overlay trong Settings | 0,011 | |
| **Overlay đang hiện** | **0,23–0,31** | Dưới giới hạn 0,5%. Phần lớn là lượt tìm lại `WidgetsButton` mỗi 2 s: khi Widgets tắt, lượt tìm này phải duyệt cả cây taskbar |

- Explorer: 0,4–1,5% với dao động lớn, nên không tách được phần do app gây ra.
- RAM sau 22 phút (overlay hiện): working set 255 MB, private 146 MB, 704 handle, 41 thread. Lúc vừa khởi động là 147 MB working set. RAM tăng trong vài phút đầu, khi cửa sổ trong suốt được dựng, rồi đứng yên trong suốt bước 3.

## 6. Bảo mật

- Registry chỉ đọc (`writable: false`); UIA chỉ đọc property và gọi `FindFirst`, bắt đầu từ `FromHandle(Shell_TrayWnd)`; WinEvent dùng `WINEVENT_OUTOFCONTEXT | SKIPOWNPROCESS`.
- `SetForegroundWindow` chỉ được gọi trên cửa sổ popup menu của chính app, để menu đóng khi click ra ngoài.
- Không có HTTP, telemetry hay đọc token. Không thay đổi cấu hình Claude.

## 7. Giới hạn và việc để sau

- Chỉ hỗ trợ taskbar của màn hình chính; Settings và README đã ghi rõ.
- CPU khi overlay hiện (~0,3%) có thể giảm thêm nếu bắt được thay đổi Widgets qua registry `TaskbarDa` rồi giãn chu kỳ tìm lại `WidgetsButton`. Chưa làm.
- ~0,2% CPU trong 2–3 phút đầu: bật ReadyToRun sẽ bỏ được, nhưng đó là quyết định của chủ dự án.
- Menu chuột phải dùng style WPF mặc định, chưa theo theme.
- Lỗi có từ Phase 2: trong `settings.json`, khóa nào bị thiếu sẽ thành `default(T)`, ví dụ `notificationsEnabled = false`. File do app ghi luôn đủ khóa nên thực tế chưa gặp. Cần sửa trước khi thêm setting mới.
- Còn vài Minor nhỏ đã ghi trong spec (mục Deviations) và trong review: `ReadElements` catch-all, `_hasAppBar` không reset khi `InvalidateSettings`, live test bị bỏ qua mà không báo.

## 8. Trạng thái máy sau nghiệm thu

- App đang chạy từ `%LOCALAPPDATA%\Programs\KhaiUSAGE` (bản Phase 3), mod feed vẫn cài như trước.
- Widgets: **tắt** (chủ dự án tự tắt để overlay hiện). Các cài đặt khác (căn giữa, không tự ẩn, scale 100%) đã được chủ dự án trả về như cũ.
- Mã nguồn: toàn bộ thay đổi đang staged trên `1ecdd2c`, **chưa commit**.
