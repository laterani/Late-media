# ĐÁNH GIÁ GIẤY PHÉP VÀ BẢN QUYỀN (LICENSE REVIEW)

Tài liệu này xác minh điều kiện cấp phép của toàn bộ các thành phần phần mềm, thư viện phụ thuộc và mô hình học máy được sử dụng trong dự án **VietDub Player**.

---

## 1. Bảng Tổng Hợp Giấy Phép Phụ Thuộc

| Thành phần | Phiên bản dự kiến | Vai trò | Giấy phép | Quyền hạn & Điều kiện |
| :--- | :--- | :--- | :--- | :--- |
| **.NET 8.0 SDK / Runtime** | 8.0.x LTS | Nền tảng thực thi ứng dụng | **MIT License** | Miễn phí, mã nguồn mở, cho phép phân phối lại không giới hạn. |
| **LibVLC (VideoLAN)** | 3.0.x (x64 Windows) | Engine giải mã video/audio | **LGPL-2.1-or-later** | Được phép liên kết động (dynamic linking via DLL). Không yêu cầu mở mã nguồn ứng dụng chính nếu không sửa đổi mã nguồn LibVLC. |
| **LibVLCSharp / LibVLCSharp.WPF**| 3.9.x | Thư viện .NET binding cho LibVLC | **LGPL-2.1-or-later** | Sử dụng qua NuGet dạng DLL liên kết động. |
| **Piper TTS Engine** | Latest Release (C++) | Engine tổng hợp giọng nói offline | **MIT License** | Tự do sử dụng, nhúng và phân phối kèm theo thông báo bản quyền. |
| **Mô hình giọng `vi_VN-vais1000-medium`** | medium (22050Hz) | Dữ liệu âm thanh tiếng Việt Piper | **CC BY 4.0** (Creative Commons Attribution 4.0) | **Được phép phân phối và sử dụng thương mại lẫn phi thương mại**, yêu cầu ghi nhận nguồn tác giả (VAIS-1000 dataset). |
| **Mô hình giọng `vi_VN-vivos-x_low`** | x_low (16000Hz) | Mô hình thay thế | **CC BY-NC-SA 4.0** | **CẢNH BÁO:** Giấy phép cấm thương mại (Non-Commercial). Chỉ phù hợp cho nghiên cứu cá nhân. *Khuyến nghị không dùng làm mặc định*. |
| **NAudio** (nếu dùng phát audio) | 2.2.x | Điều khiển phát âm thanh thuyết minh | **MIT License** | Tự do sử dụng và phân phối. |

---

## 2. Phân tích Tuân thủ LibVLC (LGPL 2.1+)

- **Cơ chế liên kết:** Ứng dụng liên kết với LibVLC thông qua thư viện P/Invoke (`LibVLCSharp.dll`) nạp động các tệp nhị phân (`libvlc.dll`, `libvlccore.dll` và thư mục `plugins/`). 
- **Quy định LGPL:**
  1. Không nhúng tĩnh (static link) mã nguồn LibVLC vào tệp thực thi của VietDub Player.
  2. Người dùng có quyền thay thế các tệp DLL của LibVLC bằng phiên bản cập nhật khác mà không làm hỏng ứng dụng.
  3. Kèm theo tệp `COPYING.LIB` (văn bản LGPL 2.1) trong thư mục phát hành.
  4. Cung cấp tài liệu hướng dẫn nâng cấp LibVLC độc lập.

---

## 3. Lựa chọn Mô hình Giọng nói Tiếng Việt

- **Đánh giá pháp lý:**
  - Bộ dữ liệu **VIVOS** do AILab phát hành dưới giấy phép `CC BY-NC-SA 4.0` (cấm thương mại hóa). Nếu gói mô hình này vào bản phát hành, ứng dụng sẽ bị ràng buộc điều khoản cấm thương mại.
  - Bộ dữ liệu **VAIS-1000** (Voice AI Studio) phát hành dưới giấy phép `CC BY 4.0` (quốc tế). Giấy phép này cho phép chia sẻ, sao chép, chỉnh sửa và sử dụng cho mọi mục đích (kể cả thương mại) miễn là giữ thông tin ghi nhận tác giả.
- **Kết luận:** VietDub Player chọn **`vi_VN-vais1000-medium`** làm mô hình giọng đọc tiếng Việt chính thức mặc định. Tệp ghi nhận bản quyền `THIRD_PARTY_NOTICES.md` sẽ trích dẫn đầy đủ thông tin nguồn VAIS-1000.

---

## 4. Bảo vệ Dữ liệu và Bí mật người dùng

- **API Keys:** API Key của OpenAI/Gemini/Groq do người dùng cung cấp sẽ được mã hóa bằng DPAPI và lưu trong `%AppData%/VietDubPlayer/settings.dat`.
- Tuyệt đối không hardcode, không đưa API Key mẫu có hiệu lực vào mã nguồn công khai, và thêm các tệp cấu hình chứa key vào `.gitignore`.
