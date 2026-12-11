# Phase 4 - Production Hardening Report — KhaiUSAGE v1.0.0

Ngày: 11/12/2026 · Commit phát hành: `96f7a5298906cc52efd2631cbe7b12205edbc9fa` (tag `v1.0.0`) · Trạng thái: **nghiệm thu đạt trên máy thật; chủ dự án đã Publish release `v1.0.0` lúc 2026-12-11T02:49Z** (https://github.com/khaivn1996/Kusage/releases/tag/v1.0.0)

## 1. Phạm vi

v1.0.0 dành cho chủ dự án và vài đồng nghiệp dùng Claude Team (repo public `https://github.com/khaivn1996/Kusage`). Đồng nghiệp tải zip từ GitHub Releases, giải nén, bấm đúp `setup.cmd`; phần còn lại tự động.

- Spec (đã duyệt): `docs/superpowers/specs/2026-12-10-phase4-production-hardening-design.md`
- Plan: `docs/superpowers/plans/2026-12-10-phase4-production-hardening.md`
- Commit: `29a24bf` (Phase 4), `96f7a52` (sửa lỗi CI, xem §5).

## 2. Đã làm

| # | Nội dung |
|---|---|
| 1 | `settings.json` thiếu khóa → lấy giá trị mặc định của app (trước đây thành `false`/rỗng) |
| 2 | Tìm Claude Code: PATH → `~\.local\bin` → bản đi kèm Claude Desktop có version cao nhất; tiến trình `claude` con chạy với `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1` |
| 3 | Version 1.0.0 khai báo một chỗ (`Directory.Build.props`); Settings hiện `KhaiUSAGE 1.0.0 (96f7a52)` |
| 4 | Chế độ `--install` / `--uninstall` / `--exit` qua `SetupRunner` (có test cho từng dòng bảng quyết định) |
| 5 | `build-app.ps1`, `package.ps1` (zip self-contained, `SHA256SUMS.txt`, `BUILDINFO.txt`), `setup.cmd/.ps1`, `uninstall.cmd/.ps1`, `publish.ps1` dùng chung logic build |
| 6 | GitHub Actions: CI (build `-warnaserror`, test, kiểm gói có lỗ hổng) và release nháp khi push tag `v*`; action ghim theo commit SHA |
| 7 | README (Cài đặt cho đồng nghiệp, Nâng cấp, Gỡ cài đặt, Khắc phục sự cố), `docs/SECURITY.md`, `docs/ARCHITECTURE.md`, `docs/TESTING.md`; `.gitattributes` giữ CRLF cho `.cmd`/`.ps1` |

Quy trình: subagent cho từng task + review từng task (Task 5 qua 1 vòng sửa vì 1 Critical/7 Important về an toàn), review toàn bộ (4 Important, sửa trong 1 lượt, review lại sạch). Test: **673/673 pass** (Release, `-warnaserror` 0 warning).

## 3. Audit (commit trước phát hành, đọc-only)

- **Mạng:** không có API mạng trong `src/`, `mod/`, `scripts/`. 3 URL dạng chuỗi: `claude.ai/settings/usage` (mở trình duyệt khi người dùng bấm) và 2 link repo trong text của script.
- **Credential:** không đọc `.credentials.json`, cookie, API key. Token duy nhất là `GITHUB_TOKEN` trong job release (chỉ job đó có `contents: write`).
- **Cấu hình Claude:** chỉ qua `claude plugin …`; `settings.json` chỉ bị sửa khi `--uninstall` gặp statusLine KhaiUSAGE cũ (có backup).
- **Registry:** chỉ HKCU Run (`AutoStart.cs`).
- **P/Invoke:** chỉ user32/shell32 để định vị overlay và taskbar; WinEvent hook out-of-context; không inject, không `SetParent`.
- **Lịch sử repo (5 commit lúc audit):** không có secret (`ghp_`, `github_pat_`, `sk-ant-`, `AKIA`, khóa PEM, `xoxb-`, `AIza`, password, access/refresh token: 0). Một đường dẫn cá nhân mức thấp `C:\Users\Admin\Downloads\...` trong một file plan Phase 2 (đã public trước đó). Email chủ dự án có trong metadata commit (đã public), không có trong nội dung file.
- **Dependency:** App và Collector không dùng NuGet ngoài framework; gói test (xunit, Test.Sdk) không được phát hành; không có gói có lỗ hổng. Mod không có dependency lúc chạy.
- **Action ghim:** `actions/checkout` v4.4.0 `11d5960`, `actions/setup-dotnet` v4.3.1 `67a3573`, `actions/upload-artifact` v4.6.2 `ea165f8` (tra bằng `git ls-remote`).

## 4. Artifact phát hành

| Mục | Giá trị |
|---|---|
| Release | `KhaiUSAGE 1.0.0`, tạo (nháp) bởi workflow run `48684276258` (success), chủ dự án Publish 2026-12-11T02:49Z (pre-release) |
| File | `KhaiUSAGE-1.0.0-win-x64.zip` (64,8 MB, 270 mục) + `SHA256SUMS.txt` |
| SHA-256 | `41029c1b8e89c7ddf5f26d2c07bdb2b8abcd34fd928eda7b60263bd1d88c2ec9` — **khớp** `SHA256SUMS.txt` (kiểm trên file chủ dự án tải về) |
| BUILDINFO | `Version 1.0.0`, `Commit 96f7a52…`, `Dirty: false`, `BuiltUtc 2026-12-11T00:48:08Z` |
| Nội dung | `setup.cmd`/`uninstall.cmd` CRLF; không có file test, `settings.json`, `usage.json`, backup; PDB không chứa tên người dùng |

## 5. CI lần đầu đỏ → đã sửa

Run đầu (`29a24bf`) hỏng 3/672 test, chỉ trên runner 4 vCPU. Nguyên nhân chung: thread pool của xunit bị nghẽn 0,7–1,8 s.

- **Lỗi thật của sản phẩm:** `ProcessCommandRunner` đọc output của `claude` trên thread pool; khi pool bận, quá 2 s thì trả output rỗng dù lệnh thành công (máy bận hoặc ít core cũng có thể gặp). Sửa: đọc mỗi pipe trên thread riêng; thêm test chạy khi pool bão hòa.
- Hai test phụ thuộc thời gian (`SettingsWindow` thu gom bộ nhớ, `AtomicFile` thử lại) được sửa để không phụ thuộc pool, vẫn giữ điều chúng bảo vệ.
- Run `48683639478` trên `96f7a52`: **success**.

## 6. Nghiệm thu trên máy thật (11/12/2026)

Máy: Windows 11 Pro 10.0.26300, profile `C:\Users\Admin`, Claude Code CLI 2.1.340. Cài bằng zip tải từ bản release nháp.

| # | Kiểm tra | Kết quả |
|---|---|---|
| 1 | Nâng cấp đè bản Phase 3 (`1.0.0+1ecdd2c`, chưa có marker) bằng `setup.cmd` | Đạt: 4 bước `[OK]`; mod "up to date (read in place)"; app `1.0.0+96f7a52` self-contained (265 file); HKCU Run giữ; 2 shortcut Start Menu; marker `modConfigured: true`; dữ liệu cũ giữ nguyên |
| 2 | Tray, overlay, Settings (`KhaiUSAGE 1.0.0 (96f7a52)`, mod đã cài, cài đặt cũ còn), số liệu cập nhật sau phiên Claude Code mới | Đạt (chủ dự án xác nhận) |
| 3 | Gỡ qua Start Menu khi app đang chạy, giữ dữ liệu | Đạt: app tự thoát êm (không kill); gỡ mod + marketplace, HKCU Run, shortcut, marker, thư mục cài (xóa xong khi cửa sổ đóng), bản sao tạm và tiến trình dọn dẹp không còn; dữ liệu giữ nguyên |
| 4 | Cài lại (đường cài lần đầu) | Đạt: mod "is installed" qua `claude plugin`; HKCU Run bật; marker ghi; dữ liệu cũ được dùng lại |
| 5 | Lưu lượng mạng (lấy mẫu mỗi giây `Get-NetTCPConnection`/`Get-NetUDPEndpoint` theo PID của KhaiUSAGE, Collector, PowerShell của setup/uninstall) | Đạt: 2 đợt, ~3.400 mẫu, 11 tiến trình, **0 kết nối** |
| 6 | `crash.log` | Không có |

Phần không kiểm được trên máy này (NOT TESTED): profile có dấu cách/tiếng Việt với shortcut và HKCU Run thật (chỉ kiểm trong sandbox với `-DataDir`); máy chỉ có Claude Desktop (không có CLI riêng) — đường tìm bản đi kèm Desktop mới có test tự động và kiểm tay `plugin list` bằng bản 2.1.341 đi kèm; Smart App Control bật.

## 7. Hiệu năng (§9 PLAN.md)

| Chỉ số | Mục tiêu | Đo được (overlay đang hiện) |
|---|---:|---:|
| CPU idle trung bình | ≤ 0,5% | 0,078% một core (sau 4 phút); ~0,6% trong 1–2 phút đầu (JIT) |
| RAM idle (working set) | ≤ 60 MB | 150 MB (private 83 MB) — **vượt, sai lệch đã được chủ dự án chấp nhận** (giữ WPF) |
| Network requests | 0 | 0 |

## 8. Checklist PLAN.md

**§8 Phase 4**
- [x] Audit mã nguồn và dependency tại commit xác định — §3.
- [x] Kiểm thử Windows thực tế và báo cáo network/credential — §3, §6.
- [x] Đóng gói portable, setup và uninstall có rollback — §2, §6.
- [x] GitHub Actions CI: restore, build, test, kiểm dependency — §2, §5.
- [x] Release artifact có SHA-256 và commit nguồn — §4.
- [x] README, SECURITY, ARCHITECTURE, TESTING — §2.
- [x] Chủ dự án nghiệm thu trước khi publish — nghiệm thu xong rồi mới Publish (2026-12-11T02:49Z). GitHub API công khai xác nhận asset `KhaiUSAGE-1.0.0-win-x64.zip` có digest `sha256:41029c1b…88c2ec9`, khớp bản đã nghiệm thu. Release đang được đánh dấu **pre-release**.

**§10.2 Bảo mật:** không đọc token/cookie/API key — PASS (audit); không có lưu lượng mạng từ app/Collector/script — PASS (§6 #5); không lưu prompt/response — PASS (Phase 1–2, không đổi); không inject/không cần admin — PASS; kiểm mã nguồn, dependency, artifact — PASS.

**§10.4 Triển khai:** build và test — PASS (673/673, CI xanh); kiểm thử trên tài khoản và máy thật — PASS; commit SHA và báo cáo audit — PASS, working tree sạch khi build (`Dirty: false`); uninstall khôi phục cấu hình — PASS (§6 #3); hướng dẫn rollback và bằng chứng khôi phục — PASS (README "Gỡ cài đặt", §6 #3–4).

## 9. Giới hạn và việc để sau

- Exe chưa ký số: SmartScreen cảnh báo lần đầu; Smart App Control bật có thể chặn hẳn (README đã ghi).
- RAM vượt mục tiêu 60 MB (đã chấp nhận).
- Các action `@v4` vẫn chạy trên Node.js 20 (GitHub cảnh báo đã ngừng hỗ trợ); nên nâng lên major mới và ghim lại SHA.
- Chủ dự án cần bật **Private vulnerability reporting** (Settings → Security) để kênh báo lỗi trong `SECURITY.md` hoạt động.
- Minor còn lại: chuỗi Settings khi thiếu file mod vẫn nhắc `scripts/publish.ps1`; spec/plan còn ghi "Settings → Connect"; vài điểm nhỏ về test thời gian và script dọn dẹp (ghi trong review).

## 10. Trạng thái máy sau nghiệm thu

- KhaiUSAGE 1.0.0 (`96f7a52`) đang chạy từ `%LOCALAPPDATA%\Programs\KhaiUSAGE`, khởi động cùng Windows, mod `khaiusage-feed` bật và đọc từ thư mục cài, 2 shortcut Start Menu.
- Dữ liệu `%LOCALAPPDATA%\KhaiUSAGE` giữ nguyên từ trước.
- Repo: `main` = `96f7a52` đã push; tag `v1.0.0` đã push; release `v1.0.0` đã Publish (pre-release).
