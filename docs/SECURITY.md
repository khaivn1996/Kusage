# Bảo mật — KhaiUSAGE

Tài liệu này mô tả KhaiUSAGE làm và không làm gì, dữ liệu nằm ở đâu, và cách tự kiểm chứng. Không có phần mềm nào có rủi ro bằng 0; mục tiêu là giảm bề mặt tấn công và tránh dùng lại credential ngoài cơ chế chính thức. Yêu cầu gốc: `docs/PLAN.md` §7.

## Mô hình đe dọa (ngắn)

Phần mềm chạy với quyền user thường, trên máy của chính người dùng. Rủi ro đáng quan tâm: (1) file thực thi bị thay thế trên đường phân phối; (2) script cài đặt làm hỏng cấu hình Claude Code; (3) rò rỉ dữ liệu quota hoặc cấu hình. Ngoài phạm vi: kẻ tấn công đã có quyền chạy mã dưới tài khoản người dùng.

## KhaiUSAGE không làm gì

- Không gửi network request, không telemetry, không tự cập nhật. `KhaiUSAGE.exe`, `KhaiUSAGE.Collector.exe` và các script không mở kết nối. (Nút **Open official usage** chỉ mở URL cố định `https://claude.ai/settings/usage` bằng trình duyệt mặc định.)
- Không đăng nhập Claude, không đọc hay lưu token, cookie, API key; không mở `~/.claude/.credentials.json`.
- Không lưu prompt, response, hội thoại hay JSON thô: Collector chỉ giữ `used_percentage` và `resets_at` của hai window (5 giờ, 7 ngày).
- Không cần Administrator, không cài service, không inject DLL, không hook Explorer, không đọc bộ nhớ tiến trình khác. Overlay là cửa sổ riêng; taskbar chỉ được đọc bằng API công khai và UI Automation chỉ đọc.
- Không đổi ExecutionPolicy của máy: `setup.cmd`/`uninstall.cmd` dùng `-ExecutionPolicy Bypass` cho riêng tiến trình PowerShell con.
- Không kill tiến trình KhaiUSAGE đang chạy: setup/uninstall gọi `KhaiUSAGE.exe --exit`, và nhờ người dùng chọn Exit ở tray nếu không thoát được.

## Ngoại lệ về network: tiến trình `claude`

Để cài/gỡ/kiểm tra mod, app và setup chạy lệnh `claude plugin ...` (Claude Code CLI hoặc bản đi kèm Claude Desktop). Đó là công cụ chính thức của Anthropic; lưu lượng mạng của nó (nếu có) không phải lưu lượng của KhaiUSAGE. Khi KhaiUSAGE gọi, tiến trình con được đặt `CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1` để giảm lưu lượng không cần thiết. Mod `khaiusage-feed` chạy bên trong Claude Code, chỉ chuyển hai window quota tới Collector cục bộ qua stdin, không gọi model và không gọi network.

## Những gì KhaiUSAGE chạm tới trên máy

| Vị trí | Hành vi |
|---|---|
| `%LOCALAPPDATA%\Programs\KhaiUSAGE` | Chương trình (setup chép vào, uninstall xoá). |
| `%LOCALAPPDATA%\KhaiUSAGE` | Dữ liệu (xem dưới). Chỉ ghi dữ liệu cần thiết. |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, giá trị `KhaiUSAGE` | Ghi/xoá khi bật/tắt Start with Windows. Registry khác chỉ đọc (cài đặt Widgets của taskbar; chính sách Claude Code để cảnh báo). |
| Start Menu của user | Shortcut `KhaiUSAGE` và `Uninstall KhaiUSAGE`. |
| Cấu hình Claude Code | Cài/gỡ mod bằng `claude plugin ...`, không sửa tay `settings.json`. Chỉ nút **Disconnect** (và `--uninstall`) xoá khoá `statusLine` cũ của KhaiUSAGE, sau khi backup. `--install` không sửa `settings.json`. |

Dữ liệu trong `%LOCALAPPDATA%\KhaiUSAGE`: `usage.json` (snapshot quota), `settings.json` (cài đặt app), `notify-state.json` (ngưỡng đã cảnh báo), `install-marker.json` (đánh dấu đã cài), `crash.log` / `crash.log.1` (lỗi không lường trước: thời điểm, version, loại lỗi, stack trace; không có dữ liệu quota), `backups\claude-settings.*.json`, và `overlay-state.txt` (chỉ khi chạy với `--data-dir`).

Lưu ý `backups\`: mỗi file là bản sao đầy đủ `settings.json` của Claude Code lúc Disconnect, có thể chứa bí mật trong mục `env`. Chỉ lưu local, không đưa lên GitHub hay đính kèm khi báo lỗi; xoá khi không cần.

## Chuỗi cung ứng và phát hành

- Dependency: NuGet ngoài SDK được kiểm tra bằng `dotnet list KhaiUSAGE.sln package --vulnerable --include-transitive` trong CI (fail nếu có lỗ hổng). Mod không có dependency runtime.
- Release: tag `v*` → workflow `release.yml` kiểm tag khớp `<Version>` trong `Directory.Build.props`, chạy build/test, dựng zip + `SHA256SUMS.txt` + `BUILDINFO.txt` (version, commit, dirty) và tạo **draft** Release; chủ dự án tự Publish. Token chỉ có `contents: read`, riêng job release có `contents: write`.
- Actions: các GitHub Actions (`actions/checkout` v7.0.1, `actions/setup-dotnet` v6.1.0, `actions/upload-artifact` v7.0.2, đều chạy trên Node.js 24) được **ghim theo commit SHA** đầy đủ (40 ký tự), kèm comment phiên bản (`uses: owner/repo@<sha> # vX.Y.Z`). Cập nhật: tra tag mới bằng `git ls-remote --tags https://github.com/<owner>/<repo>`, lấy SHA của commit (dòng `^{}` nếu là annotated tag), thay cả SHA lẫn comment phiên bản trong `ci.yml` và `release.yml`.
- Exe và zip **chưa ký số (Authenticode)** nên SmartScreen cảnh báo lần đầu. Người dùng kiểm SHA-256 của zip (`Get-FileHash ... -Algorithm SHA256`) với `SHA256SUMS.txt`; hash zip cũng nằm trong release notes. Hash này chỉ có ý nghĩa nếu lấy từ trang Release chính thức.

## Sai lệch đã được chấp nhận: RAM

Ngân sách `docs/PLAN.md` §9 đặt RAM idle ≤ 60 MB. Bản WPF đo được khoảng 250 MB working set / 146 MB private khi overlay đang hiện (`PHASE3-REPORT.md` §5). Chủ dự án quyết định giữ WPF, nên đây là sai lệch được chấp nhận, không phải lỗi bảo mật. CPU và network nằm trong ngân sách.

## Tự kiểm chứng

- Mã nguồn đầy đủ, MIT. Tìm điểm nhạy cảm: `Grep` các từ `HttpClient`, `WebClient`, `Socket`, `.credentials`, `Registry.`, `Process.Start` trong `src\` và `scripts\`.
- Xem kết nối của app: `Get-NetTCPConnection -OwningProcess (Get-Process KhaiUSAGE).Id` và `Get-NetUDPEndpoint -OwningProcess ...`.
- So hash zip, đối chiếu commit trong `BUILDINFO.txt` với tag trên GitHub.

## Báo lỗi bảo mật

Dùng tính năng báo lỗ hổng riêng tư của GitHub trên repo: tab **Security** → **Report a vulnerability** (<https://github.com/khaivn1996/Kusage/security/advisories/new>). Đừng đăng công khai chi tiết lỗ hổng trên issue tracker; khi báo đừng đính kèm `backups\` hay `usage.json` thật.

> **Ghi chú cho chủ dự án:** nút "Report a vulnerability" chỉ xuất hiện khi private vulnerability reporting được bật trong Settings → Code security (Advanced Security) → **Private vulnerability reporting** → Enable. Tài liệu này không khẳng định tính năng đã được bật; hãy bật để kênh báo lỗi này hoạt động. Nếu chưa bật, người báo chỉ còn cách liên hệ trực tiếp chủ dự án.
