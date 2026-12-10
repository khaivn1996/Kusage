# KhaiUSAGE — Phase 4: Production Hardening (v1.0.0) — Design

Ngày: 10/12/2026 · Baseline: commit `841bc24` (đã push lên `origin/main`, `https://github.com/khaivn1996/Kusage`)
Nguồn yêu cầu: `docs/PLAN.md` §8 Phase 4, §9, §10.4, §12.1.

## 1. Mục đích và người dùng

v1.0.0 dành cho **chủ dự án và vài đồng nghiệp được chia sẻ**, tất cả dùng Claude Team. Chưa phát hành rộng.

Đồng nghiệp cài trên máy của họ: không có source, có thể chưa cài .NET 10, cần mod được cài vào Claude Code của chính họ. Trải nghiệm chủ dự án yêu cầu: **tải zip → giải nén → chạy setup → phần còn lại tự động hết.**

Thành công nghĩa là: một đồng nghiệp làm theo README cài được trong vài phút, thấy icon khay (và overlay nếu Widgets tắt) có số liệu thật sau khi dùng Claude Code; gỡ cài đặt trả máy về như trước; mỗi release truy vết được về commit và có SHA-256.

## 2. Mục tiêu

1. **Đóng gói**: zip portable self-contained win-x64 (không cần cài .NET runtime).
2. **Cài đặt một lần bấm**: `setup.cmd` → `setup.ps1` (mỏng) → `KhaiUSAGE.exe --install` (logic C# đã có test).
3. **Gỡ cài đặt có rollback**: `uninstall.cmd` → `uninstall.ps1` → `KhaiUSAGE.exe --uninstall`.
4. **Nâng cấp**: chạy `setup.cmd` của bản mới trên máy đã cài = upgrade, giữ dữ liệu và settings.
5. **CI GitHub Actions**: restore, build (warnings as errors), test, kiểm tra dependency có lỗ hổng.
6. **Release**: tag `v*` → workflow dựng zip, `SHA256SUMS.txt`, thông tin commit; tạo **draft** GitHub Release. Chủ dự án tự bấm Publish sau khi nghiệm thu.
7. **Tài liệu**: `docs/SECURITY.md`, `docs/ARCHITECTURE.md`, `docs/TESTING.md`, README phần cài/gỡ/nâng cấp cho đồng nghiệp.
8. **Audit + báo cáo** `PHASE4-REPORT.md` tại commit SHA xác định: mã nguồn, dependency, network/credential, artifact, kiểm thử rollback trên máy thật.
9. **Sửa lỗi có từ Phase 2**: khóa thiếu trong `settings.json` phải lấy giá trị mặc định của app, không phải `default(T)`.
10. **Version 1.0.0** cho cả App và Collector; app hiển thị version và commit (ví dụ trong Settings).

## 3. Không làm (non-goals)

- Ký số code (Authenticode), MSIX, Inno Setup/WiX, winget.
- Tự cập nhật (plan cấm tự tải và chạy executable mới).
- Overlay trên nhiều màn hình; thay WPF để đạt RAM ≤ 60 MB (chủ dự án đã quyết giữ WPF).
- Các Minor còn để sau của Phase 3 (ReadyToRun, theme cho context menu, giảm CPU khi Shown) — chỉ làm nếu builder thấy rẻ và không rủi ro.

## 4. Anti-goals (coi là thất bại dù chạy được)

- Setup cần quyền Administrator, hoặc hạ ExecutionPolicy của máy.
- Ghi đè cấu hình Claude Code mà không backup; gỡ mất cấu hình người dùng tự thêm.
- Uninstall xóa dữ liệu người dùng mà không hỏi.
- Kill tiến trình KhaiUSAGE đang chạy (mất trạng thái) khi có cách đóng êm.
- KhaiUSAGE, Collector hoặc script phát sinh lưu lượng mạng (trừ việc người dùng tự tải zip).
- Release tự publish công khai khi chưa có chủ dự án nghiệm thu.

## 5. Ràng buộc

- Tuân thủ toàn bộ Security Requirements (§7 PLAN.md) và ràng buộc cũ: không đọc `~/.claude/.credentials.json`, không telemetry, không HTTP từ app.
- Windows 11 x64; PowerShell 5.1 (Windows PowerShell) là môi trường script.
- Windows 11 desktop mặc định ExecutionPolicy **Restricted** → script chỉ chạy qua `.cmd` wrapper với `-ExecutionPolicy Bypass` ở **phạm vi tiến trình**.
- Zip tải từ Internet mang Mark-of-the-Web → setup bỏ MOTW trên **chính các file trong gói** (`Unblock-File`) trước khi chép.
- Exe không ký số → SmartScreen cảnh báo lần đầu; README hướng dẫn và kèm SHA-256.
- Không commit/push/tag/publish khi chủ dự án chưa cho phép.

## 6. Approaches (đã chọn)

**Phân phối** — chủ dự án chọn **A. GitHub Release** (zip + setup) thay vì B. zip gửi nội bộ (không truy vết, phải gửi tay mỗi bản) hay C. installer thật (thêm toolchain, MSIX cần ký số; quá tay cho vài người).

**Cơ chế setup** — chủ dự án chọn **1. Setup mỏng, app tự làm**: script chỉ chép file, rồi gọi `KhaiUSAGE.exe --install` dùng lại `ClaudeModInstaller`, `AutoStart`, `ClaudeIntegration` đã có test và đã nghiệm thu. Loại bỏ: 2. script làm tất cả (logic cài mod viết hai lần, phần PowerShell không có test) và 3. chỉ chép file (không "tự động hết").

**Runtime** — call của Claude: **self-contained** (+~60 MB zip) để đồng nghiệp không phải cài .NET 10 Desktop Runtime.

## 7. Thiết kế

### 7.1. Nội dung zip `KhaiUSAGE-<version>-win-x64.zip`

```
KhaiUSAGE-1.0.0-win-x64/
├── setup.cmd            ← người dùng bấm đúp
├── uninstall.cmd
├── scripts/setup.ps1, scripts/uninstall.ps1
├── app/                 ← KhaiUSAGE.exe, Collector, runtime, mod/ (khaiusage-feed, không có *.test.ts)
├── README.txt           ← hướng dẫn ngắn: cài, SmartScreen, gỡ, nâng cấp
├── LICENSE
└── BUILDINFO.txt        ← version, commit SHA, thời điểm build, link Release
```

`SHA256SUMS.txt` nằm cạnh zip trên trang Release (hash của zip; có thể kèm hash từng exe).

### 7.2. App: chế độ dòng lệnh mới (`AppOptions`)

- `--install`: không mở UI tray; chạy trình tự cài rồi thoát với exit code.
  1. Cài hoặc cập nhật mod qua `ClaudeModInstaller` (đúng luồng nút Connect trong Settings hiện nay, gồm việc gỡ statusLine KhaiUSAGE cũ nếu đang dùng — theo cách app đang xử lý). Nếu không có Claude Code CLI hoặc CLI quá cũ: **không coi là lỗi cài app**, ghi trạng thái "mod chưa nối" kèm lý do.
  2. Bật auto start (HKCU Run) trỏ tới exe đã cài.
  3. Ghi kết quả có cấu trúc để script hiển thị (exe là WinExe, không có console): exit code + file kết quả tại đường dẫn script truyền vào (ví dụ `--result <path>`). Nội dung: từng bước OK/skip/fail kèm thông điệp ngắn, không chứa đường dẫn nhạy cảm ngoài thư mục cài.
- `--uninstall`: đảo ngược đúng những gì KhaiUSAGE tạo: gỡ mod (`Remove`), ngắt statusLine KhaiUSAGE nếu còn (`Disconnect`, có backup như hiện nay), tắt auto start. Không đụng cấu hình khác của người dùng. Cùng cơ chế kết quả.
- `--exit`: báo instance đang chạy (cùng data dir) tự thoát êm, đợi tối đa vài giây. Dùng cơ chế tương tự `SingleInstance` (named event riêng cho exit). Setup/uninstall dùng lệnh này trước khi chép hoặc xóa file.
- Các chế độ này tôn trọng `--data-dir` và `--claude-settings` như các chế độ khác, để test được trên thư mục tạm.

### 7.3. `setup.ps1`

1. Kiểm tra Windows x64; không cần admin (nếu đang chạy elevated thì cảnh báo và dừng, vì HKCU/LOCALAPPDATA sẽ sai người dùng nếu elevate bằng tài khoản khác).
2. `Unblock-File` các file trong gói.
3. Nếu KhaiUSAGE đang chạy từ thư mục cài: gọi `KhaiUSAGE.exe --exit` (bản đang cài hoặc bản mới), chờ thoát; nếu vẫn chạy sau timeout: dừng với hướng dẫn thoát từ tray, **không kill**.
4. Chép `app/` vào `%LOCALAPPDATA%\Programs\KhaiUSAGE` (mirror; thư mục này chỉ chứa file chương trình, dữ liệu nằm ở `%LOCALAPPDATA%\KhaiUSAGE`). Chép kèm `uninstall.cmd` + `uninstall.ps1` vào thư mục cài để gỡ được khi đã xóa zip.
5. Tạo shortcut Start Menu (per-user) "KhaiUSAGE" và "Uninstall KhaiUSAGE".
6. Gọi `KhaiUSAGE.exe --install --result <temp>`, in kết quả từng bước dễ đọc (tiếng Việt), nêu rõ nếu mod chưa nối và cách nối sau (Settings → Connect).
7. Khởi động app.
8. Exit code ≠ 0 khi bước bắt buộc thất bại; cửa sổ chờ người dùng bấm phím trước khi đóng (vì chạy từ bấm đúp).

### 7.4. `uninstall.ps1`

1. `--exit` app đang chạy (không kill).
2. `KhaiUSAGE.exe --uninstall --result <temp>`, in kết quả.
3. Xóa shortcut Start Menu; xóa thư mục cài (script tự chép mình ra `%TEMP%` trước nếu đang chạy từ trong thư mục cài).
4. Dữ liệu `%LOCALAPPDATA%\KhaiUSAGE` (snapshot, settings, backup cấu hình Claude, crash.log): **hỏi** giữ hay xóa, mặc định **giữ**; tham số `-RemoveData` / `-KeepData` cho chạy không hỏi. Backup cấu hình Claude chỉ xóa khi người dùng chọn xóa dữ liệu.
5. In tóm tắt những gì đã gỡ và những gì còn lại.

### 7.5. Version và truy vết

- Version `1.0.0` khai báo một chỗ cho cả solution (ví dụ `Directory.Build.props`); CI ghi commit SHA vào `InformationalVersion`.
- Settings hiển thị "KhaiUSAGE 1.0.0 (abcdef1)".
- `BUILDINFO.txt` + Release notes ghi commit SHA đầy đủ.

### 7.6. CI (`.github/workflows/ci.yml`)

- Trigger: push và pull request vào `main`.
- `windows-latest`, `actions/setup-dotnet` với .NET 10 SDK; `dotnet restore`, `dotnet build -c Release -warnaserror`, `dotnet test -c Release`, `dotnet list package --vulnerable --include-transitive` (fail nếu có).
- Live test chạm taskbar thật đã tự bỏ qua khi không có taskbar — CI phải ghi rõ số test bị bỏ qua.
- Test của mod (`claude plugin test`) cần Claude Code CLI → không chạy trên CI; ghi rõ trong `TESTING.md`, chạy local trong `publish`/release checklist.
- Pin action theo commit SHA hoặc major version — builder chọn, ghi lý do trong `SECURITY.md`.

### 7.7. Release (`.github/workflows/release.yml`)

- Trigger: push tag `v*` (chủ dự án tự tạo tag, hoặc cho phép Claude tạo).
- Chạy lại test, publish self-contained win-x64 cho App và Collector, dựng zip theo §7.1, tính `SHA256SUMS.txt`, tạo **draft** Release với zip + checksum + release notes (version, commit SHA, thay đổi chính, cảnh báo SmartScreen). Chủ dự án nghiệm thu rồi bấm Publish.
- Quyền token tối thiểu (`contents: write` chỉ cho job release).
- `scripts/publish.ps1` giữ lại cho máy dev, dùng chung logic dựng thư mục `app/` với release để không lệch (builder chọn cách chia sẻ, ví dụ một script `scripts/package.ps1` mà cả hai gọi).

### 7.8. Sửa lỗi settings thiếu khóa

Khi `settings.json` thiếu một khóa, giá trị phải là giá trị mặc định của `AppSettings` (ví dụ `notificationsEnabled = true`, ngưỡng mặc định), không phải `default(T)`. Có test cho từng khóa bị thiếu và cho file chỉ có `{}`.

### 7.9. Tài liệu

Viết bằng tiếng Việt, thuật ngữ kỹ thuật giữ tiếng Anh (cùng phong cách README và các báo cáo).
- `README.md`: thêm mục "Cài đặt cho đồng nghiệp" (tải Release, kiểm SHA-256, SmartScreen, bấm `setup.cmd`), "Nâng cấp", "Gỡ cài đặt", "Khắc phục sự cố"; giữ mục cho dev.
- `docs/SECURITY.md`: mô hình đe dọa ngắn, những gì app làm/không làm (network, credential, registry, cấu hình Claude), dữ liệu lưu ở đâu, cách tự kiểm chứng, cách báo lỗi bảo mật (liên hệ chủ dự án trực tiếp).
- `docs/ARCHITECTURE.md`: luồng mod → Collector → snapshot → App (tray, popup, overlay), các thành phần, thư mục dữ liệu, quyết định chính (WPF, mod thay statusLine, overlay bằng API công khai).
- `docs/TESTING.md`: chạy test, test nào cần máy thật, checklist nghiệm thu thủ công (tray, overlay, install/upgrade/uninstall), cách đo CPU/RAM.

### 7.10. Audit và `PHASE4-REPORT.md`

- Tại commit SHA xác định (ghi rõ working tree sạch hay không).
- Mã nguồn: grep và review các điểm nhạy cảm (network API, file Claude, registry, process launch, P/Invoke); dependency: liệt kê (NuGet hiện không có package ngoài SDK; mod không có dependency runtime).
- Network: chạy app + Collector + setup/uninstall và ghi nhận không có kết nối TCP/UDP do KhaiUSAGE mở (phương pháp đo do builder chọn, ví dụ lấy mẫu `Get-NetTCPConnection`/`Get-NetUDPEndpoint` theo PID suốt phiên).
- Credential: xác nhận không mở `.credentials.json` (review code + nếu đo được, theo dõi file access).
- Artifact: hash zip khớp `SHA256SUMS.txt`, BUILDINFO khớp commit.
- Kiểm thử máy thật: cài sạch (máy chưa có KhaiUSAGE hoặc Windows Sandbox nếu chủ dự án bật), nâng cấp đè bản Phase 3 trên máy chủ dự án, gỡ cài đặt và xác minh rollback (HKCU Run, plugin list, `settings.json` statusLine, thư mục, shortcut), cài lại.
- Performance budget: ghi số đo thực tế; RAM vượt 60 MB là **sai lệch đã được chủ dự án chấp nhận** (giữ WPF).
- Checklist §10 PLAN.md: đánh dấu PASS / NOT TESTED với bằng chứng.

## 8. Để builder quyết

- Cách chia sẻ logic dựng gói giữa `publish.ps1` và release workflow.
- Cơ chế named event cho `--exit` và định dạng file kết quả.
- Publish hai exe self-contained chung một thư mục runtime hay tách; tiêu chí: zip nhỏ hợp lý, cả hai exe chạy được.
- Tên và biểu tượng shortcut; nội dung `README.txt` trong zip.
- Có làm luôn các Minor rẻ của Phase 3 hay không.

## 8a. Các quyết định của Claude sau builder check (chủ dự án kiểm tra khi duyệt)

- **Lần cài đầu vs nâng cấp:** chỉ **lần cài đầu** (chưa có thư mục cài và chưa có dấu "đã cài" trong data dir) mới bật auto start và cài mod. Khi **nâng cấp**, `--install` giữ lựa chọn cũ: auto start bật lại chỉ nếu trước đó đang bật (có giá trị HKCU Run); mod chỉ được cập nhật nếu đang `Installed` (kể cả `Disabled` thì giữ nguyên Disabled); mod đã bị gỡ thì không cài lại; `InstalledElsewhere` (ví dụ máy dev trỏ vào repo) thì không đụng, chỉ báo. Cần lưu dấu "đã cài lần đầu" (ví dụ một file nhỏ trong data dir).
- **statusLine cũ:** `--install` **không** tự sửa `settings.json` của Claude. Nếu phát hiện statusLine KhaiUSAGE cũ, chỉ báo và hướng dẫn bấm Disconnect trong Settings (PLAN §7.1: chỉnh cấu hình Claude cần người dùng cho phép). `--uninstall` thì ngắt statusLine KhaiUSAGE nếu còn, vì người dùng đã chủ động chọn gỡ.
- **Network khi gọi Claude Code CLI:** các tiến trình `claude` do `--install`/`--uninstall` gọi là công cụ chính thức của Anthropic, lưu lượng của chúng không tính là lưu lượng của KhaiUSAGE. Audit đo theo PID của KhaiUSAGE, Collector và PowerShell của setup/uninstall. Khi gọi CLI, đặt `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1` cho tiến trình con để giảm lưu lượng không cần thiết. `SECURITY.md` ghi rõ ngoại lệ này.
- **Chế độ test (`--data-dir` / `--claude-settings`):** `--install`/`--uninstall` báo **skip** cho mod và auto start, giống cách Settings đang chặn ở chế độ test. Không thêm override cấu hình Claude hay tên Run value riêng. Rollback của mod và auto start được kiểm chứng trên máy thật ở bước nghiệm thu.
- **Script tương thích PowerShell Constrained Language Mode** ở mức hợp lý (không `Add-Type`, không gọi .NET API ngoài danh sách cho phép) để giảm rủi ro trên máy công ty có policy; nếu không làm được hết thì ghi rõ trong README.

## 9. Câu trả lời của chủ dự án (sau builder check)

- **Repo public** (đã xác minh qua GitHub API: `visibility: public`). Đồng nghiệp tải Release không cần tài khoản. CI chạy trên push và pull request vào `main` (repo public không tốn phút). Audit thêm bước: quét toàn bộ repo (cả lịch sử) để chắc không có secret, token, cấu hình Claude hay dữ liệu cá nhân ngoài ý muốn.
- **Đồng nghiệp dùng Claude Desktop giống chủ dự án**, máy không có telemetry hay quản lý từ xa (không cần thiết kế riêng cho AppLocker/CLM/managed settings).

### 9.1. Hệ quả: tìm Claude Code đi kèm Claude Desktop

Đồng nghiệp có thể **không cài Claude Code CLI riêng**. Claude Desktop tự mang Claude Code tại `%APPDATA%\Claude\claude-code\<version>\<hash>\claude.exe`. Đã kiểm trên máy chủ dự án: bản này (2.1.341) chạy được `claude plugin list --json` và thấy đúng plugin `khaiusage-feed` — tức là nó dùng chung cấu hình `~/.claude` với CLI.

Yêu cầu: `ClaudeCliLocator` thêm nguồn dự phòng sau PATH và `~\.local\bin\claude.exe`: chọn `claude.exe` có **version cao nhất** trong `%APPDATA%\Claude\claude-code\` (so version theo tên thư mục, bỏ qua thư mục không parse được). Có test với cây thư mục giả. Settings và kết quả `--install` ghi rõ đang dùng bản nào (CLI hay bản đi kèm Desktop). Nếu không tìm thấy cả ba: báo "chưa có Claude Code" và hướng dẫn mở Claude Desktop → tab Code một lần (để Desktop tải Claude Code) rồi chạy lại setup hoặc bấm Connect.

Mục "Script tương thích Constrained Language Mode" ở §8a hạ xuống mức nên có, không bắt buộc.
