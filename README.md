# Gmail Profile Manager — bản 0.1

Ứng dụng desktop Windows 10/11 x64, giao diện tiếng Việt. Mã nguồn C# / .NET 8 WinForms.

## Tải ứng dụng

1. Đăng nhập GitHub, mở tab **Actions → Build Windows**.
2. Chọn lượt chạy mới nhất có dấu xanh.
3. Trong **Artifacts**, tải **GmailProfileManager-Windows-x64**.
4. Giải nén toàn bộ ZIP, mở **GmailProfileManager.exe**.

Bản đóng gói chứa .NET runtime; người dùng không cần cài Python, Node hoặc .NET. Cần cài sẵn Chrome hoặc Edge. Bản thử nghiệm chưa có chữ ký nhà phát hành. Nếu Windows chặn chạy, kiểm tra chính sách thiết bị với quản trị viên; không tắt bảo vệ của Windows.

## Đã triển khai

- Tạo/sửa profile, nhóm bằng tên, ghi chú, URL khởi động, ngôn ngữ và kích thước cửa sổ.
- Mỗi profile có thư mục Chrome/Edge độc lập, giữ phiên làm việc qua lần mở.
- Chọn nhiều dòng bằng Ctrl/Shift để mở/đóng; giới hạn 1–20 cửa sổ trong Cài đặt.
- Nhân bản cấu hình bằng ID mới, không sao chép cookie hoặc phiên đăng nhập.
- Proxy HTTP, HTTPS và SOCKS5, gồm username/password. Mỗi profile chọn một proxy cố định hoặc Không dùng proxy.
- Nhập nhiều proxy; báo dòng sai và không nhập một phần khi có lỗi.
- Kiểm tra proxy qua HTTPS tới api.ipify.org: hiển thị IP đầu ra, thời gian và thời điểm kiểm tra.
- Đọc thông tin thực tế của tab: User-Agent, ngôn ngữ, platform, màn hình, viewport và timezone.
- Điền ba ô First Name, Last Name, Username theo CSS selector, sau khi người dùng chọn tab và xác nhận URL.
- Kết nối Gmail OAuth Desktop với PKCE và state; đọc/tìm thư, phân trang 25 thư, hiển thị nội dung văn bản.
- Nhập/xuất CSV, mã hóa dữ liệu bằng Windows DPAPI, sao lưu/khôi phục.

## Sử dụng profile và điền biểu mẫu

1. Tạo proxy nếu cần, sau đó tạo profile và chọn proxy tương ứng.
2. Chọn profile → Mở đã chọn.
3. Tự điều hướng tới biểu mẫu muốn điền.
4. Chọn profile → Điền biểu mẫu → chọn đúng tab.
5. Kiểm tra địa chỉ và ba CSS selector, nhập thông tin rồi bấm Lưu để điền.
6. Tự thao tác chuột, xử lý CAPTCHA/số điện thoại/OTP và gửi biểu mẫu trong trình duyệt.

Điền chỉ diễn ra một lần trên đúng URL đã xác nhận. Selector phải khớp đúng một ô text/email/search đang hiển thị. Không tự bấm nút, tự chuyển bước hoặc gửi biểu mẫu. Biểu mẫu bên trong iframe, shadow DOM hoặc giao diện không chuẩn chưa được hỗ trợ.

Không có chức năng tạo tài khoản hàng loạt hoặc chỉnh sửa fingerprint. Chrome/Edge hiển thị trạng thái tự động hóa mặc định; ứng dụng không che trạng thái này.

## Proxy

Các định dạng nhập:
- `host:port`
- `username:password@host:port`
- `host:port:username:password`
- Có thể thêm tiền tố `http://`, `https://`, `socks5://`.

Dùng ký tự URL-encoded trong định dạng URL nếu username/password chứa ký tự đặc biệt; định dạng host:port:user:pass cho phép dấu hai chấm trong password. IPv6 dùng dạng URL với host trong ngoặc vuông.

Ứng dụng tạo cầu nối chỉ lắng nghe localhost để cấp thông tin xác thực proxy, không đặt mật khẩu trên dòng lệnh Chrome. HTTP/HTTPS upstream cần hỗ trợ CONNECT. Một số proxy chỉ cho CONNECT tới port 443; trang HTTP thường có thể không hoạt động. SOCKS5 hỗ trợ xác thực username/password. Không tự đổi IP hoặc chuyển sang kết nối trực tiếp khi proxy lỗi.

Proxy này chỉ dành cho lưu lượng web qua proxy của profile; không phải VPN cho cả máy, không bảo đảm định tuyến WebRTC, DNS hoặc lưu lượng của chương trình khác. Kiểm tra IP trong ứng dụng không thay thế việc kiểm tra cấu hình mạng của nhà cung cấp. Gmail API và OAuth dùng kết nối mạng của ứng dụng/hệ thống.

Đóng profile trước khi đổi proxy. Sau khi thoát ứng dụng, các profile do ứng dụng quản lý được yêu cầu đóng để dừng cầu nối proxy.

## Thiết lập đọc Gmail

1. Tạo project trong [Google Cloud Console](https://console.cloud.google.com/).
2. Bật **Gmail API**.
3. Cấu hình **Google Auth Platform / OAuth consent**, thêm tài khoản vào **Test users** nếu ứng dụng ở chế độ thử nghiệm.
4. Tạo **OAuth Client ID → Desktop app**, tải JSON.
5. Trong phần mềm: **Cài đặt & Sao lưu → Nhập OAuth Desktop JSON**.
6. Mở **Đọc Gmail OAuth → Kết nối Gmail**, tự đăng nhập trên trình duyệt và cấp quyền.
7. Chọn tài khoản, nhập truy vấn như `in:inbox`, `is:unread`, `from:sender@example.com`, bấm **Tìm / Làm mới**.
8. Chọn thư → **Đọc thư**. **Trang tiếp** hiển thị trang kế tiếp nếu có.

Chỉ xin scope `gmail.readonly`; không gửi, xóa thư hoặc đánh dấu đã đọc. Không tải tệp đính kèm ở bản này. Thư HTML chuyển thành văn bản, không chạy script hay tải ảnh ngoài. Nội dung thư được giữ trong bộ nhớ của phiên làm việc.

Quyền Gmail có thể cần Google xác minh khi phân phối rộng. OAuth ở chế độ Testing có thể yêu cầu cấp quyền lại sau khi token hết hạn. Đăng nhập, cấp quyền, cấu hình Cloud và chấp nhận ứng dụng là thao tác của chủ tài khoản.

**Ngắt kết nối** xóa token trong dữ liệu hiện tại của ứng dụng. Muốn thu hồi quyền thực sự, dùng trang kết nối bên thứ ba trong tài khoản Google. Token có thể còn trong bản sao lưu mã hóa; thu hồi trên Google sẽ làm các token đó mất hiệu lực.

## Dữ liệu và sao lưu

Dữ liệu ở `%LOCALAPPDATA%\GmailProfileManager`:
- `state.dat`: danh sách, cấu hình proxy và OAuth được mã hóa DPAPI theo người dùng Windows.
- `state.dat.bak`: bản dữ liệu trước lần lưu gần nhất.
- `profiles\<ID>`: hồ sơ trình duyệt do Chrome/Edge quản lý.

Sao lưu trong ứng dụng chỉ chứa state được mã hóa; không chứa thư mục profile. Chỉ phục hồi trên cùng máy/tài khoản Windows có khả năng giải mã DPAPI. Xóa dòng profile giữ thư mục trình duyệt trên đĩa và không xóa tài khoản Google.

CSV chỉ có Name, Group, Browser, Url, FirstName, LastName, Username, Notes. Không có token, mật khẩu proxy hoặc cookie. Văn bản có nguy cơ thành công thức Excel được thêm dấu nháy đơn khi xuất. Có thể xuất danh sách rỗng để lấy file mẫu.

Không đưa state, file OAuth thật hoặc thư mục profile lên Git.

## Giới hạn và kiểm thử

Build Windows tự chạy kiểm thử mã hóa/backup, CSV Unicode và công thức, phân tích proxy, tunnel HTTP có xác thực, nội dung MIME, mở giao diện và thử điền biểu mẫu localhost trong Edge. Kiểm thử localhost xác nhận không gửi form, không điền ô password và từ chối URL đã thay đổi.

Chưa kiểm chứng đăng nhập Gmail thật hoặc proxy thương mại vì cần quyền và thông tin của người dùng. HTTPS/SOCKS5 bridge có mã triển khai nhưng cần kiểm tra với nhà cung cấp thực tế. Chưa có cập nhật tự động, đồng bộ cloud, import/export cookie, hoặc phân quyền thành viên.

## Build từ mã nguồn

Cài .NET 8 SDK trên Windows:

```powershell
dotnet build src/GmailProfileManager -c Release
dotnet publish src/GmailProfileManager -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist/GmailProfileManager
```

Kiểm thử: chạy bản build với tham số `--self-test`, xem `test-results.txt`.

Tài liệu nền tảng: [Google OAuth Desktop](https://developers.google.com/identity/protocols/oauth2/native-app), [Gmail API](https://developers.google.com/workspace/gmail/api/reference/rest), [Microsoft single-file deployment](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview).
