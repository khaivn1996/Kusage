# KhaiUSAGE — Claude Code mod as the quota source — Design

- **Ngày:** 09/12/2026 · **Trạng thái:** chủ dự án đã duyệt (09/12/2026)
- **Liên quan:** Phase 2 (`f6fe17b`), [PHASE2-REPORT.md](../../reports/PHASE2-REPORT.md) §5.3, spec Phase 2 (`2026-12-09-phase2-tray-app-design.md`)

## 1. Intent

Chủ dự án làm việc chủ yếu trong **Claude Desktop (Code tab)**. Nguồn dữ liệu hiện tại (Claude Code `statusLine` → Collector) chỉ chạy trong phiên CLI, nên app thường ở trạng thái Stale. Thử nghiệm ngày 09/12/2026 xác nhận: một **mod Claude Code** chạy được trong Code tab của Desktop, đọc `$.session.usage().rateLimits` (`five_hour`/`seven_day`: `percentUsed`, `resetsAt`), và sự kiện `session.measure` tự kích hoạt khi quota đổi một điểm (59→60% đo thật). Không tốn token, không có request mạng thêm.

**Thành công =** khi chủ dự án làm việc trong Desktop/CLI/VS Code, icon khay cập nhật theo quota thật mà không cần chạy lệnh nào; không chiếm status line; không tốn quota.

## 2. Goals / Non-goals / Anti-goals

**Goals:** mod `khaiusage-feed` đẩy quota vào Collector; cài/gỡ mod từ Settings của app bằng lệnh `claude plugin` chính thức; bỏ việc kết nối qua `statusLine` (chỉ giữ Disconnect để dọn cấu hình cũ); publish kèm mod.

**Non-goals:** quota dùng qua tab Chat thường hoặc claude.ai (mod không thấy cho tới lần cập nhật kế tiếp từ một phiên Code); gọi `/usage` định kỳ; taskbar overlay, đổi framework UI; đa tài khoản.

**Anti-goals:** mod gửi hoặc ghi bất cứ thứ gì ngoài các trường quota; mod gọi model, mạng, hay ghi file ngoài đường đi qua Collector; app tự sửa file cấu hình Claude bằng tay (chỉ dùng CLI `claude plugin …`); làm chậm hoặc làm hỏng phiên Claude Code khi Collector lỗi; tự gỡ `statusLine` của người dùng mà không hỏi.

## 3. Constraints

- Claude Code **≥ 2.1.286** (mods). Máy chủ dự án: 2.1.340.
- Admin tổ chức có thể chặn mod người dùng (`allowManagedModsOnly`, `allowManagedHooksOnly`, `disableAllHooks` trong managed settings) → app chỉ cảnh báo.
- Các ràng buộc toàn cục của Phase 2 vẫn giữ (không mạng từ app, không credential, Standard User, data chỉ trong `%LOCALAPPDATA%\KhaiUSAGE`, không NuGet mới).
- Mod được nạp trong mọi phiên Claude Code của user (CLI, Desktop local, VS Code — cùng settings user scope), kể cả nhiều phiên song song.

## 4. Approaches (chủ dự án chọn A)

| | Cách | Đánh đổi |
|---|---|---|
| **A ✔** | Mod gọi `KhaiUSAGE.Collector.exe` với payload kiểu statusLine | Dùng lại toàn bộ C# đã test (allowlist, gộp nhiều phiên, mutex, ghi atomic); mod rất nhỏ. Cần `$.process.run`; mỗi lần quota đổi một điểm sinh một tiến trình ~100 ms |
| B | Mỗi phiên mod ghi file riêng, app đọc và gộp | Không chạy tiến trình nhưng app sửa nhiều (theo dõi nhiều file, dọn file cũ) |
| C | Mod tự ghi `usage.json`, gộp bằng TypeScript | Lặp logic gộp ở hai ngôn ngữ, không dùng chung mutex với Collector → ghi đè lẫn nhau |

**statusLine (chủ dự án chọn):** mod **thay** statusLine. Settings không còn nút Connect statusLine; giữ nút **Disconnect** chỉ khi phát hiện `statusLine` của KhaiUSAGE đang có (dọn cấu hình cũ).

## 5. Thiết kế

### 5.1 Mod `khaiusage-feed` (thư mục `mod/` trong repo)

```text
mod/
  .claude-plugin/marketplace.json        marketplace "khaiusage", 1 plugin, source ./khaiusage-feed
  khaiusage-feed/
    .claude-plugin/plugin.json           name khaiusage-feed, version (= bản app), description, license
    hooks/hooks.json                     { "modules": ["./register.ts"] }
    hooks/register.ts
    hooks/register.test.ts               chạy bằng `claude plugin test`
    README.md
```

Hành vi:
- **Kích hoạt:** `session.start` (sau `next(e)`, đọc `$.session.usage()` một lần); `session.measure` khi `e.changed` chứa `rateLimits`; và **`turn.complete`** (đọc `$.session.usage()`, gửi lại kể cả khi số không đổi) — vì mỗi lượt vừa có phản hồi API mới, con số lúc đó là mới nhất thật, nên `receivedAtUtc` được làm mới một cách trung thực và app không chuyển Stale khi người dùng đang làm việc. Không timer. *(quyết định của người viết, trả lời builder-check #1)*
- **Payload** (chỉ allowlist, đúng dạng statusLine mà Collector đã hiểu):
  `{"rate_limits":{"five_hour":{"used_percentage":<percentUsed>,"resets_at":<epoch giây từ resetsAt>},"seven_day":{…}}}` — chỉ các window `kind` là `five_hour`/`seven_day` có `percentUsed` là số và `resetsAt` hợp lệ; bỏ `spend_limit`. Không có window nào → không làm gì.
- **Chống lặp / giới hạn:** `session.measure` gửi khi payload khác lần trước; `turn.complete` gửi tối đa **1 lần / 60 giây** mỗi phiên (kể cả payload giống). Không bao giờ chạy hai Collector song song trong cùng phiên (bỏ lượt nếu lượt trước chưa xong).
- **Gọi Collector:** `$.process.run(<collector>, …)` truyền payload qua stdin, timeout ngắn (≤ 5 s), **không chặn** luồng sự kiện (gọi sau `next(e)`, lỗi bị nuốt).
- **Đường dẫn Collector** *(quyết định của người viết, trả lời builder-check #3/#5)*: tự suy ra từ vị trí mod — `${$.plugin.root}/../../KhaiUSAGE.Collector.exe` — vì plugin cài từ marketplace dạng thư mục với `source` tương đối **được đọc tại chỗ** từ thư mục đó (reference.md, mục "An installed plugin is read from one of two places"; đúng cho terminal và phiên do Desktop host). Không dùng `userConfig` (tránh màn hình hỏi tùy chọn khi `claude plugin install` chạy không có TTY), không phụ thuộc `%LOCALAPPDATA%\Programs`. File không tồn tại → một dòng `$.ui.log(..., { to: 'debug' })` mỗi phiên, không làm gì thêm.
- **Không bao giờ:** gọi `$.model`, `$.http`, `$.fs.write`, `$.prompt`, đọc hội thoại; không log payload.
- `claude plugin validate` phải chỉ liệt kê: hooks `session.start`, `session.measure`, `turn.complete`; calls `$.session.usage`, `$.process.run`, `$.ui.log` (debug), và đọc `$.plugin.root`.
- `plugin.json` không khai báo `userConfig`.

### 5.2 Collector
Không đổi logic. Payload từ mod đi qua đúng đường stdin → `StatusLineParser` → `SnapshotMerger` → `SnapshotStore` (mutex, `AtomicFile`). Stdout bị mod bỏ qua.

### 5.3 App — Settings, mục "Claude Code"
Thay mục Connect/Disconnect statusLine bằng:

- **Tìm `claude`** *(quyết định của người viết, builder-check #2)*: `where.exe claude` trên PATH, rồi `%USERPROFILE%\.local\bin\claude.exe` (bản cài native, có trên máy chủ dự án). Chạy trực tiếp `.exe`; nếu chỉ có shim `.cmd` thì chạy qua `cmd.exe /c`. Kho plugin user scope dùng chung cho terminal, phiên local của Desktop và VS Code (tài liệu "Choose an install scope"), nên CLI là đúng công cụ để cài. Chỉ kiểm version của CLI; Settings ghi chú "Claude Desktop must be 2.1.286+ (check /status in the Code tab)". Không tìm thấy CLI → trạng thái `ClaudeNotFound` kèm hai lệnh để người dùng tự chạy.
- **Trạng thái mod** (service thuần `ClaudeModInstaller`, chạy CLI qua một `ICommandRunner` để test được), đọc bằng `claude --version` và `claude plugin list --json`:
  - `ClaudeNotFound`, `TooOld` (< 2.1.286), `NotInstalled`,
  - `Installed` (đúng `khaiusage-feed@khaiusage`, enabled, đọc từ `<AppDir>\mod\…` của bản app đang chạy),
  - `InstalledElsewhere` (đã cài nhưng đọc từ thư mục khác — app đã chuyển chỗ hoặc bản dev) → nút `Reinstall`,
  - `Disabled` (đã cài nhưng tắt) → nút `Enable` (`claude plugin enable …`),
  - `ModFilesMissing` (`<AppDir>\mod` không có — chạy từ thư mục build) → nút Install tắt, ghi chú dùng `publish.ps1` *(builder-check #6)*,
  - `Unknown` (lệnh lỗi/timeout; hiện thông báo).
- **Nút:** `Install mod` = `claude plugin marketplace add "<AppDir>\mod"` (nếu marketplace `khaiusage` đã có nhưng trỏ thư mục khác thì `marketplace remove khaiusage` trước) rồi `claude plugin install khaiusage-feed@khaiusage --scope user --json`. `Reinstall` = gỡ rồi Install. `Remove mod` = `claude plugin uninstall khaiusage-feed@khaiusage --scope user --json`, rồi `claude plugin marketplace remove khaiusage` **chỉ khi** marketplace đó trỏ vào một thư mục `…\mod` của KhaiUSAGE. Không có nút Update: mod đọc tại chỗ nên publish bản mới rồi `/reload-plugins` là đủ *(builder-check #4)*. Mỗi lệnh có timeout; kết quả hiện inline; không bao giờ báo thành công khi lệnh lỗi.
- Sau Install/Reinstall/Enable: dòng hướng dẫn "Start a new Claude Code session, or run /reload-plugins in open sessions."
- **Legacy statusLine:** nếu `ClaudeIntegration.GetState()` là `Connected`/`ConnectedElsewhere` → hiện dòng "An older KhaiUSAGE status line is configured" + nút `Disconnect` (giữ nguyên logic Disconnect đã nghiệm thu, byte-preserving, retry khóa). Không còn nút Connect. Sau khi Install mod thành công mà legacy vẫn đang có → nhắc Disconnect (không tự làm).
- **Legacy cùng tồn tại** *(builder-check #8)*: nếu cả mod và statusLine cũ đều bật, phiên CLI gửi dữ liệu hai lần vào Collector — vô hại (Collector gộp), chỉ tốn thêm một tiến trình; Settings hiện nhắc Disconnect, không chặn.
- **Cảnh báo policy:** đọc managed settings (đã có `ReadManagedSettingsSources`) và cảnh báo nếu có `allowManagedModsOnly: true` dưới `pluginConfigs."cc-plugin-sec-default@builtin".options` (theo tài liệu https://code.claude.com/docs/en/plugins/mods/admin, mục "Stop user-installed mods from loading" — *builder-check #7*), `allowManagedHooksOnly: true` hoặc `disableAllHooks: true`.
- **Chế độ test (`--data-dir`):** Install/Update/Remove mod bị tắt (vì sửa cấu hình Claude thật), như Connect trước đây.
- Bỏ các dòng cảnh báo chỉ dành cho statusLine (đường dẫn có dấu cách / Git Bash).

### 5.4 Publish
`scripts/publish.ps1` copy `mod/` vào `<Destination>\mod\` (marketplace ở đường dẫn cố định cạnh `KhaiUSAGE.Collector.exe`), không copy file test. Nhắc: sau publish, phiên Claude Code đang mở cần `/reload-plugins`.

## 6. Kiểm thử & nghiệm thu
- **Mod:** `claude plugin validate` (đúng danh sách calls/hooks ở §5.1); `claude plugin test`: payload đúng allowlist và epoch; bỏ `spend_limit`; không gửi khi rỗng; `session.measure` chống lặp; `turn.complete` giới hạn 60 s; không chạy song song; không throw khi `process.run` lỗi; đường dẫn Collector suy từ `$.plugin.root`.
- **App:** unit test `ClaudeModInstaller` với runner giả (parse `--version`, `plugin list --json`, từng trạng thái, lệnh lỗi/timeout không báo thành công, thứ tự lệnh Install/Remove); `SettingsPresenter` cho trạng thái/nút; policy warning cho 3 khóa mod.
- **Máy thật (có chủ dự án):** publish → Install mod từ Settings → mở phiên Desktop mới → làm việc → `usage.json` cập nhật trong khi chỉ dùng Desktop; Disconnect legacy → hash `settings.json` về trạng thái trước khi Connect statusLine (`D59ACB03…`) *trừ* các thay đổi mà `claude plugin install` tự ghi (`enabledPlugins`, marketplace) — ghi rõ trong báo cáo; Remove mod → plugin biến mất khỏi `claude plugin list`.

## 7. Để lại cho người build
Cú pháp chính xác của `$.process.run` (stdin, timeout), `turn.complete` (lọc agent con hay không — giới hạn 60 s đã đủ chặn spam) theo file types của bản Claude Code; tên class nội bộ; bố cục mục Claude Code trong Settings; regex parse `claude --version`; định dạng JSON của `claude plugin list --json` (đọc thật khi build).
