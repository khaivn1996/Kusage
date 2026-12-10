# Phase 3 — Taskbar overlay — Design

- **Ngày:** 09/12/2026 · **Trạng thái:** chủ dự án đã duyệt (09/12/2026)
- **Nguồn:** `docs/PLAN.md` §2.2, §5 (v0.2.0), §8 Phase 3, §10.3, §12; Phase 2 + mod feed (commit `1ecdd2c`).

## 1. Intent

Chủ dự án muốn **liếc taskbar là thấy quota**, không cần mở khay. Plan đặt mục tiêu chính v0.2.0: một khung nhỏ trên taskbar, ở vị trí ô thời tiết của Windows 11, gồm hai thanh 5h và tuần.

**Thành công =** trên máy chủ dự án (taskbar đáy, căn giữa, 1920×1080, 100% DPI), góc trái taskbar luôn hiện hai thanh quota đúng màu và đúng số như popup. Khung không che nút/icon nào, không cướp focus, không biến mất sau Explorer restart hoặc sleep. Khi không đủ điều kiện, khung tự ẩn và icon khay vẫn hoạt động.

## 2. Goals / Non-goals / Anti-goals

**Goals:** overlay trên taskbar màn hình chính; ẩn/hiện tự động theo điều kiện an toàn; bật/tắt trong Settings, có giải thích lý do bị ẩn; theo DPI và theme của taskbar; click mở popup, chuột phải mở menu giống icon khay.

**Non-goals:** overlay trên taskbar phụ của màn hình thứ hai (chỉ màn hình chính — *quyết định của người viết*, xem §5.6); taskbar ở cạnh trên/trái/phải (Windows 11 không hỗ trợ chính thức); taskbar căn trái; chế độ auto-hide (ẩn overlay); Desktop widget; tự đổi cài đặt Widgets của Windows.

**Anti-goals:** che nút Start, icon ứng dụng, khay hoặc đồng hồ; cướp focus hay chặn thao tác với taskbar; nhấp nháy, nhảy vị trí liên tục; tốn CPU khi rảnh (ngân sách §9: ≤ 0,5%); DLL injection, `SetParent` vào cửa sổ Explorer, hook trong tiến trình khác; app tự sửa registry của Windows.

## 3. Constraints

- WPF (chủ dự án quyết định giữ WPF). Không NuGet mới; `System.Windows.Automation` (có sẵn trong .NET Desktop) được phép.
- **P/Invoke Win32 công khai được phép** cho phase này: `SHAppBarMessage`, `FindWindow(Ex)`, `GetWindowRect`, `SetWindowPos`, `RegisterWindowMessage("TaskbarCreated")`, `SetWinEventHook`/`UnhookWinEvent` với **`WINEVENT_OUTOFCONTEXT`** (không nạp DLL vào tiến trình khác), `SHQueryUserNotificationState`, `MonitorFromWindow`, `GetDpiForWindow`, `DwmGetWindowAttribute` (nếu cần rect chính xác). Đây là API công khai, chỉ đọc hoặc chỉ tác động lên cửa sổ của chính app — **không** thay đổi quy tắc "không injection/hook Explorer" của plan.
- Đọc (không ghi) registry: `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced` (`TaskbarAl`, `TaskbarDa`), `...\Explorer\StuckRects3` (auto-hide), `...\Themes\Personalize\SystemUsesLightTheme`.
- Icon khay luôn còn (fallback).

## 4. Approaches (chủ dự án chọn ① + vị trí A)

| | Cách | Đánh đổi |
|---|---|---|
| **① ✔** | Cửa sổ WPF riêng, topmost, không focus, đặt đè góc trái taskbar; vị trí từ API công khai; tự đưa lại lên trên khi taskbar được bấm (WinEvent out-of-context) | Không can thiệp Explorer; tự ẩn khi không an toàn. Phải tự giữ thứ tự lớp và tự đo chỗ trống |
| ② | `SetParent` overlay vào `Shell_TrayWnd` | Vị trí/thứ tự lớp hoàn hảo nhưng can thiệp cửa sổ Explorer, không được hỗ trợ, dễ vỡ khi Windows cập nhật — trái plan |
| ③ | Widget trong Widgets Board (Win+W) | Không nằm trên taskbar; cần MSIX |
| ④ | DeskBand | Windows 11 đã bỏ |

**Vị trí (chủ dự án chọn A):** thay ô thời tiết — chủ dự án tự tắt nút Widgets trên taskbar; overlay chiếm góc trái. Nếu Widgets còn bật, overlay ẩn và Settings nhắc cách tắt.

## 5. Thiết kế

### 5.1 Hình dạng (theo mockup §2.2)

```text
┌──────────────────────┐
│ 5h ██████░░░░░░  35% │   cao = chiều cao taskbar, rộng ~172 DIP
│ 7d █████░░░░░░░  44% │   lề trái 8 DIP
└──────────────────────┘
```
- Hai dòng; mỗi dòng: nhãn `5h`/`7d`, thanh (rộng ~96 DIP, cao 6 DIP, bo góc), giá trị.
- Màu thanh = `QuotaPresenter.ColorHex(severity)` (cùng quy tắc popup/icon); Stale/Waiting/N/A dùng xám; N/A hiện `–`.
- Chế độ hiển thị (đã dùng/còn lại) theo Settings, như icon khay.
- Chữ theo theme **taskbar** (`SystemUsesLightTheme`, khác theme app): taskbar tối → chữ trắng, sáng → chữ đen; nền trong suốt (chỉ chữ + thanh), hover có nền mờ nhẹ như nút taskbar. *(quyết định của người viết)*
- Font Segoe UI Variable / Segoe UI, ~11 px; tỷ lệ theo DPI của màn hình chứa taskbar.

### 5.2 Hành vi chuột
- Click trái → gọi **cùng** `TogglePopup` như icon khay (mở nếu đang đóng, đóng nếu đang mở). `UsagePopup` nhận thêm tham số anchor tùy chọn: từ overlay, popup neo **mép trái** theo mép trái overlay, **mép dưới** sát mép trên taskbar; từ khay giữ cách cũ (con trỏ). Overlay là `NOACTIVATE` nên click vào overlay không làm popup mất focus — toggle xử lý việc đóng. *(builder-check #4)*
- Click phải → **ContextMenu WPF riêng** của overlay với cùng 4 mục (Open, Settings…, Open official usage, Exit), gọi cùng các hàm của App như menu khay; phải tự đóng khi click ra ngoài (kiểm khi nghiệm thu). Không tái dùng `ContextMenuStrip` WinForms của khay. *(builder-check #5)*
- Hover → tooltip giống icon khay.
- Không bao giờ nhận focus bàn phím (`WS_EX_NOACTIVATE`), không hiện trên Alt+Tab (`WS_EX_TOOLWINDOW`).

### 5.3 Điều kiện hiển thị (hàm thuần `OverlayPlacement.Evaluate`, test được)
Hiện khi **tất cả** đúng; nếu không, trả về lý do ẩn (hiển thị trong Settings):
1. Settings `ShowOnTaskbar` bật (mặc định **bật**).
2. Tìm thấy `Shell_TrayWnd` và taskbar ở **cạnh dưới** màn hình chính (`SHAppBarMessage(ABM_GETTASKBARPOS)`).
3. Không auto-hide (`ABM_GETSTATE` có `ABS_AUTOHIDE` → ẩn).
4. Taskbar **căn giữa** (`TaskbarAl` ≠ 0; thiếu giá trị = căn giữa).
5. Nút Widgets **tắt** — xác định bằng UI Automation: trong cây UIA của `Shell_TrayWnd` **không** có phần tử `AutomationId = "WidgetsButton"`. *(builder-check #3: đã dò thật trên máy chủ dự án, build 26300: khi Widgets bật, phần tử này tồn tại, Name "Widgets 32°C …", rect x=6–158.)* `TaskbarDa` chỉ dùng làm dự phòng khi UIA không đọc được.
6. **Đủ chỗ:** cạnh trái của nút Start (UIA, chỉ đọc: `AutomationId = "StartButton"`) cách cạnh trái taskbar ≥ chiều rộng overlay + 2×8 DIP. *(builder-check #2: đã dò thật — tìm thấy trong 2 ms, rect 672,1032,45,48.)* Không đọc được vị trí nút Start → ẩn (fail-safe), lý do "taskbar layout couldn't be read".
8. Không bị tắt do lỗi trong phiên chạy này (§5.8).
7. Không có ứng dụng fullscreen/presentation trên màn hình chính (`SHQueryUserNotificationState` ∈ {`QUNS_BUSY`, `QUNS_RUNNING_D3D_FULL_SCREEN`, `QUNS_PRESENTATION_MODE`} → ẩn).

Vị trí: `x = taskbar.left + 8 DIP`, `y = taskbar.top`, cao = taskbar height, quy đổi DPI theo màn hình của taskbar.

### 5.4 Khi nào đánh giá lại
- Sự kiện: `TaskbarCreated` (Explorer restart), `WM_DISPLAYCHANGE`, `WM_DPICHANGED`/`SystemEvents.DisplaySettingsChanged`, `SystemEvents.UserPreferenceChanged`, `PowerModeChanged` (Resume), WinEvent `EVENT_SYSTEM_FOREGROUND` (fullscreen và thứ tự lớp).
- Thêm **timer 1 s** *(builder-check #1)*: đọc `BoundingRectangle` của phần tử `StartButton` **đã cache** (đo thật: 20 lần đọc = 4 ms ⇒ ~0,2 ms/lần), rect taskbar, notification state, registry `TaskbarAl`; vì mở/đóng app làm cụm icon căn giữa (kể cả Start) dịch chuyển, overlay phải phản ứng trong ≤ 1 s. Tìm lại phần tử `StartButton`/`WidgetsButton` (FindFirst Descendants, ~2–26 ms) khi phần tử cache báo lỗi, khi `TaskbarCreated`, khi rect taskbar/DPI đổi, và 5 s/lần cho `WidgetsButton` (bật/tắt Widgets không đổi rect). *(quyết định của người viết; đo CPU khi nghiệm thu, ngân sách ≤ 0,5%)*
- Mọi truy vấn UIA chạy trên một luồng nền riêng (UIA gọi chéo tiến trình, không được chặn UI thread); kết quả đưa về UI thread qua Dispatcher.
- Chỉ di chuyển/ẩn/hiện cửa sổ khi kết quả khác lần trước (chống nhấp nháy).

### 5.5 Thứ tự lớp
- Cửa sổ `Topmost`. Khi foreground đổi sang `Shell_TrayWnd` (bấm taskbar) hoặc sau khi đánh giá lại mà overlay đang hiện → `SetWindowPos(HWND_TOPMOST, …, SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE|SWP_SHOWWINDOW)`. Không vòng lặp liên tục.

### 5.6 Nhiều màn hình *(quyết định của người viết)*
Chỉ taskbar của màn hình **chính**. Khi đổi màn hình chính hoặc cắm/rút màn hình → đánh giá lại, đúng DPI của màn hình đó. Taskbar phụ: không hiện (ghi chú trong Settings).

### 5.7 Settings
Mục mới "Taskbar": checkbox **Show quota on the taskbar**; dòng trạng thái: `Shown` hoặc lý do ẩn, ví dụ:
- `Hidden: the Widgets button is on. Turn it off in Taskbar settings.` + nút **Open taskbar settings** (`ms-settings:taskbar`)
- `Hidden: the taskbar is left-aligned.` · `Hidden: taskbar auto-hide is on.` · `Hidden: not enough room left of the Start button.` · `Hidden: a full-screen app is running.` · `Hidden: the taskbar is not at the bottom.` · `Hidden: turned off.` · `Hidden: the taskbar layout couldn't be read (Windows 11 only).` · `Hidden: the taskbar display hit an error (see crash.log). Restart KhaiUSAGE to try again.`
- Dòng trạng thái cập nhật **live** khi cửa sổ Settings đang mở: controller của overlay phát sự kiện `StateChanged(OverlayState)`; Settings đăng ký khi mở, hủy khi đóng. *(builder-check #6)*
- Lưu trong `AppSettings` (`ShowOnTaskbar`, mặc định `true`, đọc file cũ thiếu field → `true`).
- Windows 10 / build không có `StartButton` trong UIA: overlay luôn ẩn với lý do "layout couldn't be read" — chấp nhận, không hỗ trợ thêm. *(builder-check #8)*

### 5.8 Vòng đời
Tạo khi app khởi động (nếu bật); cập nhật nội dung cùng lúc với icon khay (cùng `UpdateAll`); `Cleanup` gỡ WinEvent hook, dừng timer, đóng cửa sổ trước khi ẩn icon khay. Lỗi trong overlay không được làm sập app: bắt, ghi `crash.log`, tắt overlay bằng **cờ trong bộ nhớ** (không ghi `ShowOnTaskbar=false` vào settings) cho tới lần khởi động sau, hiện lý do tương ứng trong Settings; icon khay vẫn chạy. *(builder-check #7)*

## 6. Kiểm thử & nghiệm thu
- **Unit:** `OverlayPlacement.Evaluate` cho từng điều kiện và tổ hợp (thiếu giá trị registry, DPI 100/125/150%, rect âm/ngoài màn hình, không tìm thấy Start); bộ chuyển `WindowView` → dữ liệu vẽ overlay (màu, N/A, stale, remaining); `AppSettings` đọc file cũ thiếu `ShowOnTaskbar`.
- **Máy thật (có chủ dự án):** tắt Widgets → overlay hiện đúng chỗ, không che Start/icon; click/chuột phải/hover; bật lại Widgets → ẩn ≤ 2 s kèm lý do; đổi căn trái → ẩn; auto-hide → ẩn; F11 video fullscreen → ẩn rồi hiện lại; restart Explorer → hiện lại; sleep/resume; đổi DPI 125% → đúng tỷ lệ; theme taskbar sáng/tối; số liệu khớp popup; đo RAM tăng thêm và CPU rảnh (≤ 0,5%).

## 7. Để lại cho người build
Kích thước pixel chính xác trong giới hạn §5.1, cách vẽ thanh (WPF shapes), tên class nội bộ, cách gom P/Invoke vào một file `NativeMethods`, chi tiết tooltip WPF cho cửa sổ không focus.

## Deviations (implementation)
Những điểm bản build khác với spec ở trên (ghi lại sau final review):

- **Nhịp thăm dò theo trạng thái** thay cho "timer 1 s" cố định (§5.4): `Shown`, `NotEnoughRoom`, `FullScreen`, `WidgetsOn` → 1 s; `LeftAligned`, `AutoHide`, `NotAtBottom`, `LayoutUnreadable` → 5 s; `TurnedOff`, `Error` → không thăm dò. Các sự kiện ở §5.4 vẫn đánh thức luồng thăm dò ngay. Khi `WidgetsOn`, chỉ đọc phần tử `WidgetsButton` đã cache (Start và trạng thái full-screen không ảnh hưởng kết quả).
- **Tìm lại phần tử UIA theo thời gian, có backoff** (thay cho "5 s/lần cho `WidgetsButton`"), gom vào một chỗ (`RefindSchedule`):
  - Tìm lại toàn bộ (taskbar + `StartButton` + `WidgetsButton`) ngay khi bị ép: khởi động, bật lại `ShowOnTaskbar`, `TaskbarCreated`, đổi màn hình/DPI, resume, cửa sổ taskbar mới, rect taskbar/DPI đổi.
  - Backoff ngắn — tìm lại toàn bộ cách nhau 1, 2, 5, 10 s rồi về 30 s/lần — sau mỗi lần bị ép, khi rời `Shown`, khi lần đọc thất bại đầu tiên sau một lần đọc tốt, và khi giá trị registry `TaskbarDa` đổi. Lý do: sau restart Explorer / đăng nhập / resume, cây XAML của taskbar (hoặc `WidgetsButton`) có thể xuất hiện chậm hơn cửa sổ vài giây.
  - Lần đọc thất bại đầu tiên sau một lần đọc tốt (bằng phần tử cache) được tìm lại toàn bộ ngay trong cùng lượt, để phần tử cũ hết hạn không làm overlay ẩn cả một bước.
  - Khi `Shown`: chỉ tìm lại `WidgetsButton`, 2 s/lần (bật lại Widgets ⇒ ẩn ≤ 2 s); giữ `StartButton` đã cache, chỉ tìm lại Start khi đọc nó thất bại. `TaskbarDa` đổi ⇒ tìm `WidgetsButton` ngay.
  - `SHAppBarMessage` chỉ được gọi khi tìm lại toàn bộ, lần đọc đầu, hoặc khi rect cửa sổ taskbar đổi; registry `TaskbarAl`/`TaskbarDa` đọc lại mỗi 5 s và khi có `UserPreferenceChanged`.
- **Thứ tự lớp (§5.5):** đúng như spec — chỉ đặt lại topmost khi foreground là `Shell_TrayWnd` hoặc sau một lần áp dụng trạng thái mới; không làm với các cửa sổ foreground khác (ví dụ lớp phủ Snipping Tool).
- **`SetForegroundWindow`** chỉ được gọi cho cửa sổ popup của chính context menu của app (khi menu chuột phải mở), để menu tự đóng khi bấm ra ngoài như menu của vùng thông báo; overlay vẫn không bao giờ nhận focus.
- **Thứ tự dọn dẹp (§5.8):** ẩn icon khay trước (không để lại icon "ma" nếu có lỗi), dừng timer, dispose controller overlay (luồng thăm dò, WinEvent hook, SystemEvents, cửa sổ), rồi mới dispose icon khay.
- **`ShowOnTaskbar`** là property `get; set;` (không phải `init`): deserializer source-generated của System.Text.Json gán mọi property `init`, nên một key thiếu trong `settings.json` cũ sẽ thành `false`. *Hạn chế đã biết (chưa sửa):* các setting khác (`init`) bị thiếu key vẫn nhận `default(T)` thay vì giá trị mặc định.
- **Controller không khởi tạo được:** Settings hiện lý do `Error` (cùng câu "Restart KhaiUSAGE to try again.") thay vì không có dòng trạng thái.
- **Nhiều màn hình (§5.6):** ghi chú trong Settings là dòng "Shown on the main display's taskbar only." dưới mục Taskbar (và trong README).
