KhaiUSAGE - quota Claude (5 giờ / 7 ngày) trên khay hệ thống và thanh tác vụ Windows 11
Mã nguồn, bản phát hành, báo lỗi: https://github.com/khaivn1996/Kusage (version/commit: BUILDINFO.txt)

CÀI ĐẶT
1. Chuột phải file zip -> Extract All. Đừng chạy từ bên trong file zip.
2. Bấm đúp setup.cmd trong thư mục đã giải nén, đọc kết quả, bấm Enter để đóng.
Setup chép chương trình vào %LOCALAPPDATA%\Programs\KhaiUSAGE, tạo shortcut Start Menu, bật khởi
động cùng Windows, nối mod Claude Code (nếu có) rồi mở KhaiUSAGE. Không cần quyền Administrator
(đừng chọn "Run as administrator"), không cần cài .NET. Icon nằm ở khay hệ thống (bấm ^ nếu không thấy).
Nếu setup báo "mod chưa nối": mở Claude Desktop, vào tab Code một lần, rồi chạy lại setup.cmd hoặc
mở KhaiUSAGE -> Settings -> Claude Code -> Install mod. Số liệu hiện sau lần dùng Claude Code kế tiếp
(mở phiên Claude Code mới hoặc gõ /reload-plugins).

SMARTSCREEN
KhaiUSAGE chưa được ký số nên Windows có thể cảnh báo. Chỉ dùng zip từ trang Release, kiểm hash
(trong PowerShell) và so với SHA256SUMS.txt trên trang Release:
    Get-FileHash .\KhaiUSAGE-<phiên bản>-win-x64.zip -Algorithm SHA256
Nếu SmartScreen vẫn hiện: "More info" -> "Run anyway".
Setup bỏ dấu "tải từ Internet" trên các file của gói trước khi chép.

NÂNG CẤP
Tải zip mới, giải nén, bấm đúp setup.cmd. KhaiUSAGE đang chạy sẽ được yêu cầu tự thoát (nếu không
được, setup nhờ bạn chọn Exit ở biểu tượng khay rồi bấm Enter). Cài đặt, số liệu và lựa chọn cũ được giữ.

GỠ CÀI ĐẶT
Start Menu -> KhaiUSAGE -> Uninstall KhaiUSAGE (hoặc uninstall.cmd trong thư mục cài / thư mục zip).
Gỡ mod Claude Code, statusLine KhaiUSAGE cũ (nếu còn), khởi động cùng Windows, shortcut, thư mục
chương trình. Dữ liệu %LOCALAPPDATA%\KhaiUSAGE được giữ, trừ khi bạn trả lời y khi được hỏi.
Nếu gỡ mod bị lỗi, thư mục chương trình được giữ lại: chạy lại uninstall sau.

QUYỀN RIÊNG TƯ
KhaiUSAGE không gửi gì lên mạng, không đọc thông tin đăng nhập Claude. Nó chỉ nhận phần trăm quota
mà mod khaiusage-feed đưa cho Collector cục bộ, lưu trong %LOCALAPPDATA%\KhaiUSAGE.

Yêu cầu: Windows 11 64-bit. setup.cmd chạy PowerShell với -ExecutionPolicy Bypass chỉ cho lần chạy đó.
Giấy phép: MIT (xem LICENSE).
