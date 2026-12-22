# HƯỚNG DẪN XỬ LÝ LỖI & CHẨN ĐOÁN KỸ THUẬT (TROUBLESHOOTING GUIDE)

Tài liệu này cung cấp các bước chẩn đoán và khắc phục nhanh các sự cố thường gặp trong quá trình sử dụng **VietDub Player**.

---

## 1. Xuất Gói Chẩn Đoán An Toàn (1-Click Safe Diagnostic Bundle)

Khi gặp lỗi kỹ thuật cần hỗ trợ từ đội ngũ phát triển, bạn có thể xuất toàn bộ log kỹ thuật mà **không lo bị lộ thông tin nhạy cảm**:
1. Mở ứng dụng VietDub Player.
2. Chuyển sang thẻ **"⚙️ Cài Đặt Hệ Thống"** (Tab 2).
3. Nhấp nút **"📦 Xuất gói chẩn đoán an toàn (.zip)"**.
4. Chọn vị trí lưu tệp ZIP.
5. **Cơ chế an toàn:** Hệ thống tự động khử bỏ (REDACTED) toàn bộ API Key, Bearer Token, mật khẩu; đồng thời ẩn toàn bộ câu thoại phụ đề của bạn (bảo vệ quyền riêng tư). Gói ZIP chỉ chứa log lỗi, thông số hệ điều hành và phiên bản thư viện.

---

## 2. Các Sự Cố Thường Gặp & Cách Khắc Phục

### ❌ Sự cố 1: Không thể phát video hoặc báo lỗi "Không thể khởi động engine LibVLC"
- **Nguyên nhân:** Tệp nhị phân VLC 64-bit (`libvlc.dll`, `libvlccore.dll` hoặc thư mục `plugins/`) bị thiếu, bị chặn bởi phần mềm diệt virus hoặc phiên bản VLC bị hỏng sau khi cập nhật.
- **Cách khắc phục:**
  1. Ứng dụng tích hợp sẵn cơ chế **Tự động Rollback**: Khi phát hiện engine VLC mới bị lỗi khởi tạo, app tự khôi phục về phiên bản ổn định từ `libvlc_backup`.
  2. Bạn có thể khôi phục thủ công bằng cách chạy PowerShell:
     ```powershell
     .\Update-LibVLC.ps1 -Rollback
     ```
  3. Hoặc tải bản VLC Windows 64-bit chính thức từ VideoLAN, chép đè `libvlc.dll`, `libvlccore.dll` và thư mục `plugins` vào thư mục `libvlc\win-x64\`.

---

### ❌ Sự cố 2: Lỗi gọi API dịch thuật (401 Unauthorized / 403 Forbidden)
- **Nguyên nhân:** Khóa API Key không hợp lệ, hết hạn, hoặc bị giới hạn quyền truy cập theo vùng địa lý.
- **Cách khắc phục:**
  1. Ứng dụng sẽ **dừng ngay lập tức** và không retry vô ích để tránh làm khóa tài khoản của bạn.
  2. Bấm vào nút **"🔑 Hướng dẫn lấy Key"** trên giao diện để mở trang tạo khóa API chính thức (Google AI Studio, Groq Console, OpenAI Platform).
  3. Dán khóa API mới và bấm **"Lưu Cấu Hình"**.
  4. Nếu dùng Ollama nội bộ (offline), đảm bảo dịch vụ Ollama đang chạy tại `http://localhost:11434` hoặc `http://127.0.0.1:11434`.

---

### ❌ Sự cố 3: Lỗi giới hạn tốc độ gọi API (429 Too Many Requests)
- **Nguyên nhân:** Bạn đã gửi quá nhiều yêu cầu vượt quá hạn mức miễn phí (Rate Limit Quota) của nhà cung cấp.
- **Cách khắc phục:**
  1. VietDub Player tự động kích hoạt thuật toán **Exponential Backoff kèm Jitter** và tôn trọng tiêu đề `Retry-After` từ máy chủ.
  2. Tăng tham số **"Độ trễ giữa các lô"** lên `2000ms` hoặc `3000ms` trong phần cài đặt.
  3. Giảm kích thước lô (Batch Size) xuống `10 - 15 câu/lô`.
  4. Chuyển đổi sang nhà cung cấp có tốc độ xử lý cao hơn như Groq hoặc Google Gemini Flash.

---

### ❌ Sự cố 4: Giọng đọc Piper TTS không phát ra âm thanh hoặc báo lỗi "Thiếu tệp piper.exe"
- **Nguyên nhân:** Thư mục Piper TTS chưa được thiết lập đúng cấu trúc hoặc thiếu mô hình giọng nói.
- **Cách khắc phục:**
  1. Kiểm tra thư mục `tools\piper\`: phải có tệp thực thi `piper.exe`.
  2. Kiểm tra thư mục `tools\piper\voices\` hoặc `voices\`: phải có đủ 2 tệp:
     - `vi_VN-vais1000-medium.onnx`
     - `vi_VN-vais1000-medium.onnx.json`
  3. Bấm nút **"🔊 Nghe thử giọng đọc"** trong Tab 1 để kiểm tra trước. Nếu thành công, bạn sẽ nghe thấy câu thoại mẫu.

---

### ❌ Sự cố 5: Lỗi không thể xuất video MP4 qua FFmpeg
- **Nguyên nhân:** Máy tính chưa cài đặt FFmpeg hoặc `ffmpeg.exe` chưa được thêm vào biến môi trường hệ thống `PATH`.
- **Cách khắc phục:**
  1. VietDub Player hỗ trợ tự động tìm kiếm `ffmpeg.exe` tại thư mục ứng dụng hoặc `tools\ffmpeg\ffmpeg.exe`.
  2. Bạn có thể tải FFmpeg bản portable từ [https://ffmpeg.org](https://ffmpeg.org) và đặt `ffmpeg.exe` vào thư mục `tools\ffmpeg\`.
  3. **Giải pháp thay thế tức thì:** Nhấp menu **"Xuất phụ đề & Audio"** -> chọn **"🎵 Xuất toàn bộ Audio thuyết minh (.wav)"**, sau đó dùng phần mềm dựng video yêu thích (CapCut, Premiere, DaVinci Resolve) để ghép vào video gốc.

---

### ❌ Sự cố 6: Lỗi giải mã khóa API sau khi đổi tài khoản Windows hoặc chuyển máy
- **Nguyên nhân:** Khóa API được bảo vệ bằng Windows DPAPI gắn liền với tài khoản người dùng đăng nhập hiện tại. Nếu tệp cấu hình được copy sang máy tính khác hoặc tài khoản khác, DPAPI sẽ từ chối giải mã để bảo vệ an toàn.
- **Cách khắc phục:**
  1. Ứng dụng sẽ hiển thị thông báo rõ ràng và xóa khóa hỏng một cách an toàn.
  2. Người dùng chỉ cần nhập lại API Key một lần duy nhất trên máy mới.
