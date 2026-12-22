# HƯỚNG DẪN NÂNG CẤP VÀ CẬP NHẬT LIBVLC (VIDEOLAN) ĐỘC LẬP

Tài liệu này giải thích kiến trúc liên kết động của VietDub Player và cung cấp hướng dẫn chi tiết về cách cập nhật LibVLC lên phiên bản mới nhất từ VideoLAN.

---

## 1. Kiến Trúc Liên Kết Động (Decoupled Dynamic Linking)

VietDub Player được thiết kế tuân thủ nghiêm ngặt chuẩn **LGPL-2.1+**:
- **Ứng dụng không nhúng tĩnh (static link) mã nguồn VLC.**
- Toàn bộ tính năng phát video, giải mã âm thanh và phần cứng GPU được thực thi thông qua thư viện liên kết động (`libvlc.dll`, `libvlccore.dll` và thư mục `plugins/`).
- **Ưu điểm lớn:** Bạn có thể nâng cấp, vá lỗi bảo mật hoặc thay thế engine VLC bất cứ lúc nào mà **hoàn toàn không cần phải lập trình lại hay sửa đổi mã nguồn ứng dụng**.

---

## 2. Các Cách Cập Nhật LibVLC Mới Nhất

### Cách 1: Tự động kiểm tra & nâng cấp 1-click (Khuyên dùng)
Dự án đã tích hợp sẵn script tự động kiểm tra kho chính thức của VideoLAN:

1. **Chỉ kiểm tra xem có bản mới hay không:**
   ```powershell
   .\Update-LibVLC.ps1 -CheckOnly
   ```
2. **Tự động tải bản mới, biên dịch và chạy kiểm thử tự động:**
   ```powershell
   .\Update-LibVLC.ps1
   ```
   Script sẽ tự động:
   - Truy vấn phiên bản ổn định mới nhất được VideoLAN phát hành.
   - Cập nhật gói nhị phân cho ứng dụng.
   - Tự động chạy bộ kiểm thử hồi quy (Regression Test) để đảm bảo phiên bản mới không làm hỏng bất kỳ tính năng nào.

---

### Cách 2: Cập nhật thủ công không cần biên dịch lại (Drop-in Replacement)
Khi VideoLAN phát hành bản sửa lỗi bảo mật khẩn cấp cho VLC Media Player:
1. Bạn tải bản cài đặt VLC 64-bit mới nhất từ trang chủ chính thức: [https://www.videolan.org](https://www.videolan.org).
2. Sau khi cài đặt, mở thư mục cài đặt của VLC (mặc định: `C:\Program Files\VideoLAN\VLC`).
3. Sao chép các thành phần sau:
   - Tệp: `libvlc.dll`
   - Tệp: `libvlccore.dll`
   - Thư mục: `plugins`
4. Dán đè vào thư mục của VietDub Player:
   - Đối với bản chạy Debug: `src\VietDub.WPF\bin\Debug\net8.0-windows\libvlc\win-x64\`
   - Đối với bản đóng gói phát hành: `publish\VietDubPlayer-Win-x64\libvlc\win-x64\`
5. Khởi động lại VietDub Player. Ứng dụng sẽ ngay lập tức chạy trên engine VLC mới nhất!

---

### Cách 3: Nâng cấp thông qua .NET CLI
Trong thư mục dự án, chạy lệnh:
```powershell
$dotnet = "$env:USERPROFILE\.dotnet\dotnet.exe"
& $dotnet add src\VietDub.WPF\VietDub.WPF.csproj package VideoLAN.LibVLC.Windows
& $dotnet build VietDub.sln
```

---

## 3. Lưu Ý Về Khả Năng Tương Thích Nhị Phân (ABI Compatibility)

1. **Cập nhật trong cùng thế hệ (Dòng VLC 3.x):**
   - Từ `3.0.20` lên `3.0.21`, `3.0.24`, `3.0.25`... hoàn toàn tương thích nhị phân 100% (Binary Compatible). Bạn có thể nâng cấp an toàn bất cứ lúc nào.
2. **Nâng cấp lên VLC 4.x trong tương lai:**
   - Khi VideoLAN chính thức phát hành dòng lớn VLC 4.0 ổn định, kiến trúc API của LibVLC sẽ có những cải tiến mới. VideoLAN sẽ phát hành phiên bản `LibVLCSharp 4.x` tương ứng. Lúc này ta chỉ cần cập nhật gói `LibVLCSharp` theo hướng dẫn chính thức từ VideoLAN.
3. **Nguyên tắc an toàn:**
   - Tuyệt đối không tự động dùng các bản thử nghiệm chưa phát hành (*Nightly builds*) trong môi trường sử dụng thực tế để tránh lỗi giật hình hoặc xung đột bộ nhớ. Luôn dùng các bản phát hành chính thức (*Stable Releases*).
