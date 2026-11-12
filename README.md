# Gmail Profile Manager

Ứng dụng desktop Windows có giao diện tiếng Việt, quản lý hồ sơ trình duyệt thông thường và đọc Gmail qua OAuth.

## Trạng thái

Dự án mới khởi tạo. Chưa có ứng dụng hoặc bản phát hành `.exe`.

## Phạm vi phát triển

- Quản lý profile, nhóm, ghi chú và URL khởi động.
- Mở và đóng nhiều profile Chrome/Edge độc lập.
- Cấu hình proxy cố định theo profile và kiểm tra kết nối.
- Kết nối Gmail bằng OAuth để xem, tìm kiếm và đọc thư.
- Trợ lý điền biểu mẫu theo yêu cầu của người dùng; người dùng tự bấm nút, xử lý xác minh và gửi biểu mẫu.
- Xem thông tin môi trường trình duyệt thực tế.
- Nhập/xuất CSV và nhật ký không chứa thông tin bí mật.
- Đóng gói ứng dụng Windows có giao diện, mở bằng `.exe`.

## Giới hạn thiết kế

Không giả mạo fingerprint, không xoay IP/proxy để né giới hạn, không tự động tạo tài khoản hàng loạt. Không tự xử lý CAPTCHA hoặc OTP.

## Dữ liệu riêng tư

Không đưa mật khẩu, token OAuth, cấu hình proxy có thông tin đăng nhập, cookie hoặc thư mục dữ liệu trình duyệt vào Git. OAuth cần được người dùng cấp quyền qua Google.
