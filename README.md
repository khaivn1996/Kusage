# KhaiUSAGE

> Your AI limits. At a glance.

Ứng dụng Windows 11 local-first hiển thị quota Claude Code (5 giờ / tuần). Không đăng nhập, không đọc token/cookie, không gửi network request, không telemetry.

**Trạng thái:** v1.0.1 — tray app (WPF) + overlay taskbar + Collector + mod Claude Code `khaiusage-feed`, phát hành dạng zip portable qua GitHub Releases. Chưa ký số; xem [docs/SECURITY.md](docs/SECURITY.md) về giới hạn.

## Cài đặt cho đồng nghiệp

Yêu cầu: Windows 11 64-bit, không cần quyền Administrator, không cần cài .NET (zip đã kèm runtime). Muốn có số liệu cần Claude Code (CLI hoặc bản đi kèm Claude Desktop) từ **2.1.286** trở lên.

1. Tải `KhaiUSAGE-<version>-win-x64.zip` và `SHA256SUMS.txt` từ trang Release: <https://github.com/khaivn1996/Kusage/releases> (ví dụ `KhaiUSAGE-1.0.1-win-x64.zip`). Chỉ dùng zip từ trang này.
2. Kiểm SHA-256 của zip, rồi so với dòng tương ứng trong `SHA256SUMS.txt`:

   ```powershell
   Get-FileHash .\KhaiUSAGE-1.0.1-win-x64.zip -Algorithm SHA256
   ```

3. Chuột phải zip → **Extract All**. Đừng chạy từ bên trong cửa sổ xem zip.
4. Bấm đúp `setup.cmd` trong thư mục đã giải nén. Nếu Windows hiện SmartScreen ("Windows protected your PC"): file chưa được ký số, bấm **More info → Run anyway** (chỉ khi hash ở bước 2 khớp). Đừng chọn "Run as administrator".
5. Đọc kết quả trong cửa sổ setup, bấm Enter để đóng. Icon KhaiUSAGE nằm ở khay hệ thống (bấm mũi tên `^` nếu không thấy). Số liệu hiện sau lần dùng Claude Code kế tiếp.

`setup.cmd` chạy `scripts\setup.ps1` bằng `powershell.exe -NoProfile -ExecutionPolicy Bypass` (chỉ cho tiến trình đó, không đổi policy của máy). Setup:

- bỏ dấu "tải từ Internet" (`Unblock-File`) trên các file của gói, rồi chép `app\` vào `%LOCALAPPDATA%\Programs\KhaiUSAGE` cùng `uninstall.cmd` và `scripts\uninstall.ps1`;
- tạo shortcut Start Menu `KhaiUSAGE` và `Uninstall KhaiUSAGE`;
- chạy `KhaiUSAGE.exe --install` (có thể mất 1–2 phút): lần cài đầu thì cài mod `khaiusage-feed` vào Claude Code và bật Start with Windows (HKCU Run); ghi `install-marker.json` trong thư mục dữ liệu. Nếu lần trước chưa cài được mod (chưa có Claude Code, bản quá cũ, hoặc lỗi), lần chạy setup sau sẽ thử cài lại; mod mà bạn đã tự gỡ thì không cài lại;
- không tự sửa `settings.json` của Claude Code; nếu còn `statusLine` KhaiUSAGE cũ, setup chỉ báo và bạn bấm Settings → Claude Code → **Disconnect**;
- mở KhaiUSAGE.

Tham số tuỳ chọn của `setup.cmd` (chuyển cho `setup.ps1`): `-InstallDir`, `-DataDir` (chế độ thử: không đụng mod, autostart, Start Menu), `-NoShortcuts`, `-NoLaunch`, `-NoPause`.

Claude Code được tìm theo thứ tự: `PATH` → `%USERPROFILE%\.local\bin\claude.exe` → bản có version cao nhất trong `%APPDATA%\Claude\claude-code\` (đi kèm Claude Desktop). Nếu không có cái nào, setup báo "mod chưa nối": mở Claude Desktop → tab **Code** một lần (để Desktop tải Claude Code), rồi chạy lại `setup.cmd` hoặc mở KhaiUSAGE → Settings → Claude Code → **Install mod**. Sau khi mod được cài, mở phiên Claude Code mới (hoặc gõ `/reload-plugins`) để mod bắt đầu gửi số liệu.

### Nâng cấp

Tải zip bản mới, kiểm hash, giải nén, bấm đúp `setup.cmd`. Setup yêu cầu KhaiUSAGE đang chạy tự thoát (`--exit`), không kill. Cài đặt, dữ liệu và lựa chọn cũ được giữ: Start with Windows chỉ bật lại nếu trước đó đang bật; mod đã gỡ thì không cài lại, mod đang tắt (disabled) thì vẫn tắt.

Mod không có bước "cập nhật" riêng: Claude Code đọc file mod ngay tại thư mục cài (`%LOCALAPPDATA%\Programs\KhaiUSAGE\mod`), nên khi setup chép file bản mới vào đó là mod đã được cập nhật. Mở phiên Claude Code mới (hoặc `/reload-plugins`) để dùng bản mới.

Ngoại lệ: nâng cấp từ bản trước 1.0 (bản Phase 3, cài bằng `scripts\publish.ps1`, chưa có `install-marker.json`) được tính là **lần cài đầu**: setup bật Start with Windows và cài mod nếu chưa có. Nếu không muốn, tắt lại trong Settings sau khi cài. Nếu bản đang chạy là bản Phase 3 (chưa hiểu `--exit`), setup sẽ nhờ bạn chọn **Exit** ở menu tray rồi bấm Enter.

### Gỡ cài đặt

Start Menu → KhaiUSAGE → **Uninstall KhaiUSAGE** (hoặc bấm đúp `uninstall.cmd` trong `%LOCALAPPDATA%\Programs\KhaiUSAGE` hay trong thư mục zip). Uninstall chạy `KhaiUSAGE.exe --uninstall`: gỡ mod, ngắt `statusLine` KhaiUSAGE cũ nếu còn (có backup), tắt Start with Windows, rồi xoá shortcut và thư mục chương trình. Nếu bước gỡ mod hoặc ngắt `statusLine` bị lỗi, uninstall **giữ lại** thư mục chương trình và shortcut (Claude Code có thể vẫn trỏ vào đó) và báo lỗi: đóng Claude Code/Claude Desktop rồi chạy lại uninstall sau (chạy lại nhiều lần không sao); nếu vẫn lỗi, gỡ mod bằng tay: `claude plugin uninstall khaiusage-feed@khaiusage` và `claude plugin marketplace remove khaiusage`. Dữ liệu `%LOCALAPPDATA%\KhaiUSAGE` được **hỏi**: mặc định giữ; tham số `-RemoveData` hoặc `-KeepData` bỏ qua câu hỏi (cùng `-InstallDir`, `-DataDir`, `-NoShortcuts`, `-NoPause`).

### Khắc phục sự cố

- **Setup báo "mod chưa nối" / không có số liệu:** mở Claude Desktop → tab **Code** một lần, rồi chạy lại `setup.cmd` hoặc KhaiUSAGE → Settings → Claude Code → **Install mod**. Cần Claude Code ≥ 2.1.286. Sau đó mở phiên Claude Code mới hoặc chạy `/reload-plugins`. Icon hiện `–` (N/A) cho tới khi Claude Code gửi số liệu đầu tiên. Nếu admin chặn mod/hook, Settings hiện cảnh báo chính sách.
- **Overlay không hiện:** xem mục "Overlay trên taskbar" ở trên. Lý do hiện tại nằm ở Settings → Taskbar. Nguyên nhân thường gặp: Widgets đang bật, taskbar căn trái hoặc tự ẩn, màn hình phụ.
- **Setup không chạy / cửa sổ đóng ngay:** giải nén đủ zip rồi chạy lại `setup.cmd`; đừng chạy với quyền Administrator.
- **Smart App Control (Windows 11):** nếu Smart App Control đang **On** (Windows Security → App & browser control → Smart App Control), Windows có thể chặn ứng dụng chưa ký số như KhaiUSAGE mà không có nút "Run anyway". Khi đó KhaiUSAGE không chạy được trừ khi tắt Smart App Control. Đó là quyết định của bạn: trên Windows 11, tắt Smart App Control thường không bật lại được nếu không cài lại/reset Windows. Xem hướng dẫn của Microsoft trước khi quyết định; tài liệu này không khuyên tắt.
- **Log và dữ liệu:** thư mục `%LOCALAPPDATA%\KhaiUSAGE`; `crash.log` (và `crash.log.1`) ghi lỗi không lường trước. Chi tiết các file xem [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). Báo lỗi: <https://github.com/khaivn1996/Kusage/issues> (đừng đính kèm `backups\` vì có thể chứa bí mật; xem [docs/SECURITY.md](docs/SECURITY.md)).

## Thành phần hiện có

`src/KhaiUSAGE.Collector` — nhận JSON quota từ mod `khaiusage-feed` (hoặc `statusLine` cũ) của Claude Code:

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
- **Settings:** Theme (System/Light/Dark), Display (Used/Remaining), Notifications + ngưỡng, Show quota on the taskbar, Start with Windows, Claude Code (Install/Reinstall/Enable/Remove mod; Disconnect statusLine cũ), Reset data.
- Lỗi không lường trước được ghi vào `%LOCALAPPDATA%\KhaiUSAGE\crash.log` (chỉ thời điểm, version, loại lỗi + stack trace; không có dữ liệu quota hay nội dung file; tối đa 256 KB + một bản `crash.log.1`).

### Overlay trên taskbar (Windows 11)

Hiển thị hai dòng nhỏ `5h` / `7d` (thanh + %) ở góc trái taskbar (cách mép trái 8 DIP), tức chỗ widget thời tiết. Overlay là cửa sổ riêng, không chèn vào Explorer, không lấy focus, không có nút trên taskbar. Chỉ hiện trên taskbar của màn hình chính (main display); taskbar của màn hình phụ không có overlay.

- **Tắt Widgets của Windows:** Settings → Personalization → Taskbar → Widgets = Off (hoặc nút `Open taskbar settings` trong Settings của KhaiUSAGE). Khi Widgets đang bật, overlay không có chỗ nên tự ẩn.
- **Tự ẩn khi không an toàn:** Widgets đang bật; taskbar căn trái; taskbar tự ẩn (auto-hide); không đủ chỗ bên trái nút Start; có ứng dụng toàn màn hình; taskbar không nằm ở đáy màn hình; không đọc được layout taskbar; hoặc overlay gặp lỗi (ghi vào `crash.log`, khởi động lại app để thử lại). Settings → Taskbar hiển thị lý do hiện tại, cập nhật trực tiếp.
- **Bật/tắt:** Settings → Taskbar → `Show quota on the taskbar` (mặc định bật). Tắt thì app ngừng thăm dò taskbar.
- **Click trái** mở popup; **click phải** mở menu: Open, Settings, Open official usage, Exit. Tooltip giống tooltip icon khay.

## Build & test

```powershell
dotnet test KhaiUSAGE.sln
```

```powershell
dotnet build src/KhaiUSAGE.Collector -c Release
```

Yêu cầu .NET 10 SDK. Test dùng dữ liệu synthetic, không chứa dữ liệu thật.

## Cài đặt cho developer (build từ source)

Dành cho người build từ source; đồng nghiệp dùng mục "Cài đặt cho đồng nghiệp" ở trên. Yêu cầu .NET 10 Desktop Runtime (bản build framework-dependent) và không cần quyền admin. Mod cần **Claude Code ≥ 2.1.286** (Claude Code Desktop: kiểm tra bằng `/status`).

1. Publish: `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1` (`Bypass` chỉ áp dụng cho tiến trình này, không đổi policy của máy; chạy test, publish vào `%LOCALAPPDATA%\Programs\KhaiUSAGE` cùng thư mục `mod\` của mod, in SHA-256 của `KhaiUSAGE.exe` và `KhaiUSAGE.Collector.exe`). Có thể truyền `-Destination <thư mục>`. Script từ chối chạy nếu KhaiUSAGE đang chạy từ thư mục đích — thoát app từ menu tray trước. Sau khi publish, trong các phiên Claude Code đang mở chạy `/reload-plugins`.
2. Chạy `KhaiUSAGE.exe` trong thư mục đó; icon xuất hiện ở khay hệ thống.
3. **Settings → Install mod** để cài mod `khaiusage-feed`. App chỉ dùng lệnh `claude plugin ...`, không sửa tay `settings.json`. Hoặc cài thủ công. Trong **cmd**:

   ```text
   claude plugin marketplace add "%LOCALAPPDATA%\Programs\KhaiUSAGE\mod"
   claude plugin install khaiusage-feed@khaiusage --scope user
   ```

   Trong **PowerShell**:

   ```powershell
   claude plugin marketplace add "$env:LOCALAPPDATA\Programs\KhaiUSAGE\mod"
   claude plugin install khaiusage-feed@khaiusage --scope user
   ```

   Rồi mở phiên Claude Code mới hoặc chạy `/reload-plugins`.
4. Sau khi đổi tài khoản Claude, dùng **Reset data** để xoá `usage.json` cũ; icon hiển thị N/A cho tới khi Claude Code gửi dữ liệu mới.
5. Gỡ mod: **Settings → Remove mod**, hoặc thủ công:

   ```text
   claude plugin uninstall khaiusage-feed@khaiusage
   claude plugin marketplace remove khaiusage
   ```

   Gỡ app: gỡ mod trước, tắt Start with Windows nếu đã bật, thoát app, rồi xoá thư mục cài đặt. Muốn xoá sạch, xoá thêm `%LOCALAPPDATA%\KhaiUSAGE` (dữ liệu quota, settings của app, `notify-state.json`, `backups`, `crash.log`).

### Mod gửi gì

Mod chỉ gửi **phần trăm đã dùng và giờ reset** của window 5 giờ và 7 ngày tới Collector cục bộ (`KhaiUSAGE.Collector.exe`, qua stdin). Không gửi token, nội dung hội thoại, đường dẫn hay thông tin khác; không gọi model, không gọi network. Mod gửi lúc phiên bắt đầu; gửi lại mỗi khi số liệu đổi (chỉ khi khác lần gửi trước); và cuối mỗi lượt chat gửi lại số hiện tại tối đa một lần mỗi 60 giây mỗi phiên, kể cả khi không đổi, để dữ liệu luôn mới. Quản trị viên (admin) có thể chặn mod của người dùng (`allowManagedModsOnly`, `allowManagedHooksOnly`, `disableAllHooks`…): Settings chỉ hiển thị cảnh báo chính sách; mod bị chặn vẫn có thể được cài nhưng sẽ không chạy, nên không có dữ liệu gửi về.

### Cách cũ: statusLine (legacy)

Các bản cài trước dùng `statusLine` trong `~/.claude/settings.json`. **Settings → Disconnect** vẫn có để gỡ cấu hình cũ này (chỉ xoá khoá `statusLine` sau khi sao lưu file hiện tại vào `%LOCALAPPDATA%\KhaiUSAGE\backups`; **không** khôi phục từ backup). Mỗi backup là **bản sao đầy đủ** của `settings.json`, nên có thể chứa bí mật trong mục `env` (API key, token…); xoá các file trong `backups` khi không cần nữa. Nên Disconnect statusLine cũ trước khi dùng mod để tránh gửi trùng.

Muốn thử Collector mà không cài mod, tạo file settings tạm trỏ tới `KhaiUSAGE.Collector.exe` rồi chạy `claude --settings khaiusage-settings.json`:

```json
{ "statusLine": { "type": "command", "command": "C:/path/to/KhaiUSAGE.Collector.exe", "refreshInterval": 30 } }
```

## Tài liệu

- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) — luồng dữ liệu, thành phần, thư mục dữ liệu, chế độ setup.
- [docs/SECURITY.md](docs/SECURITY.md) — mô hình đe dọa, network, credential, supply chain.
- [docs/TESTING.md](docs/TESTING.md) — test tự động, checklist thủ công, cách đo CPU/RAM.
- [docs/reports/](docs/reports/) — biên bản nghiệm thu từng phase:
  - [PHASE0-REPORT.md](docs/reports/PHASE0-REPORT.md) — xác minh nguồn dữ liệu trên Claude Team (GO).
  - [PHASE1-REPORT.md](docs/reports/PHASE1-REPORT.md) — báo cáo Collector.
  - [PHASE2-REPORT.md](docs/reports/PHASE2-REPORT.md) — báo cáo tray app, mod feed và nghiệm thu thật.
  - [PHASE3-REPORT.md](docs/reports/PHASE3-REPORT.md) — báo cáo overlay taskbar.
  - [PHASE4-REPORT.md](docs/reports/PHASE4-REPORT.md) — đóng gói, CI, release, audit (v1.0.0).

## License

[MIT](LICENSE). Áp dụng cho toàn bộ repo, kể cả mod `khaiusage-feed`.
