# KIẾN TRÚC HỆ THỐNG VIETDUB PLAYER

Tài liệu mô tả kiến trúc kỹ thuật, lựa chọn công nghệ và thiết kế các module cốt lõi của ứng dụng **VietDub Player**.

---

## 1. Tổng quan & Triết lý Thiết kế

VietDub Player được thiết kế theo nguyên tắc:
1. **Module hóa cao (Decoupling):** Tách biệt tuyệt đối giữa Giao diện (Presentation), Lõi xử lý (Core Logic) và Các engine bên ngoài (LibVLC, Piper TTS, AI API).
2. **Offline-first & Bảo mật:** Toàn bộ quá trình phát video và tổng hợp giọng nói (TTS) chạy hoàn toàn trên máy cục bộ (không gửi video hay dữ liệu cá nhân ra ngoài). Chỉ có văn bản phụ đề cần dịch mới được gửi tới endpoint API do người dùng chỉ định.
3. **Mã nguồn mở & Giấy phép an toàn:** Không dùng thư viện trả phí, tuân thủ giấy phép LGPL/MIT/CC-BY.
4. **Khả năng mở rộng:** Lõi `VietDub.Core` độc lập với giao diện, sẵn sàng tái sử dụng khi mở rộng sang Android trong tương lai mà không cần viết lại logic.

---

## 2. Đánh giá và Lựa chọn Công nghệ

### 2.1. Nền tảng Giao diện: WPF (.NET 8.0) thay vì .NET MAUI
- **Khảo sát thực tế:** Gói `LibVLCSharp.MAUI` hiện chỉ hỗ trợ native views cho Android và iOS/MacCatalyst. Trên Windows (WinUI 3), `LibVLCSharp.MAUI` không cung cấp sẵn `VideoView` ổn định, việc gắn HWND vào SwapChainPanel của WinUI 3 thường gặp lỗi airspace (không hiển thị được overlay XAML đè lên video) và giật khung hình.
- **Quyết định:** Sử dụng **WPF trên .NET 8.0 LTS** kết hợp `LibVLCSharp.WPF` và `VideoLAN.LibVLC.Windows`. Đây là giải pháp trưởng thành và ổn định nhất của VideoLAN cho Windows Desktop, hỗ trợ trọn vẹn GPU Hardware Acceleration, render phụ đề trực tiếp và overlay các control XAML mượt mà.

### 2.2. Engine Video: LibVLC 3.x
- **Lý do:** Khả năng tương thích gần như mọi định dạng video/audio (MP4, MKV, AVI, WebM...), hỗ trợ đồng hồ phát chính xác đến mili-giây, cho phép điều chỉnh tốc độ (playback rate), âm lượng và đọc thông tin track phụ đề tích hợp.

### 2.3. Engine Thuyết minh: Piper TTS Standalone (Local C++)
- **So sánh Web vs Local:** Trang web [piper.ttstool.com](https://piper.ttstool.com/) là một giao diện web demo trực quan, không có API công khai ổn định và phụ thuộc vào kết nối mạng/máy chủ bên ngoài.
- **Giải pháp:** Sử dụng bản phát hành chính thức **`piper_windows_amd64`** từ Rhasspy (chạy native C++ ONNX Runtime). 
  - Tốc độ cực nhanh trên CPU (Real-Time Factor < 0.2x).
  - Hoạt động 100% offline, không cần cài đặt Python.
  - Mô hình giọng nói tiếng Việt được chọn: **`vi_VN-vais1000-medium`** (Dataset giấy phép CC BY 4.0 - thương mại và phi thương mại an toàn).

### 2.4. Bảo vệ Thông tin xác thực (Secret Storage)
- Trên Windows: Sử dụng **Windows Data Protection API (DPAPI)** thông qua lớp `System.Security.Cryptography.ProtectedData` (`DataProtectionScope.CurrentUser`).
- Khóa bí mật API Key được mã hóa bằng khóa riêng của tài khoản Windows của người dùng, không lưu dạng văn bản thô (plain text) trên ổ đĩa hay trong tệp cấu hình.

---

## 3. Kiến trúc Phân tầng (Layered Architecture)

```mermaid
flowchart TD
    subgraph UI_Layer ["Tầng Giao Diện (VietDub.WPF)"]
        MainWindow["Cửa sổ chính (MainWindow)"]
        PlayerControl["Trình phát Video & Subtitle Overlay"]
        TranslationPanel["Bảng điều khiển Dịch thuật"]
        TtsPanel["Bảng điều khiển Thuyết minh"]
        SettingsDialog["Hộp thoại Cài đặt (API & Voices)"]
    end

    subgraph Core_Layer ["Tầng Lõi Nghiệp Vụ (VietDub.Core)"]
        SubManager["Subtitle Pipeline Manager"]
        SyncEngine["Audio-Video Synchronization Engine"]
        Translator["OpenAI-Compatible Translation Client"]
        TtsService["Piper TTS Service"]
        ConfigManager["Settings & DPAPI Secret Storage"]
        CacheManager["Audio & Translation Cache Manager"]
    end

    subgraph Native_Engines ["Các Engine Native / Dịch Vụ Ngoài"]
        LibVLC["LibVLC Engine (libvlc.dll)"]
        PiperCLI["Piper Standalone CLI (piper.exe + ONNX)"]
        AI_Endpoint["AI Provider API (OpenAI/Claude/Gemini proxy/Groq)"]
    end

    UI_Layer --> Core_Layer
    PlayerControl --> LibVLC
    SyncEngine --> LibVLC
    TtsService --> PiperCLI
    Translator --> AI_Endpoint
```

---

## 4. Thiết kế Chi tiết các Module

### 4.1. Subtitle Pipeline
1. **Đọc tệp (SRT Parsing):**
   - Hỗ trợ mã hóa UTF-8 (có/không BOM), UTF-16, ASCII.
   - Phân tích cú pháp: `Index`, `StartTime`, `EndTime`, `Text`.
2. **Gom cụm thông minh (Contextual Chunking):**
   - Gom các câu phụ đề thành từng lô (Batch: 15–25 câu) để gọi API một lần.
   - Cung cấp ngữ cảnh liền kề (1 câu trước, 1 câu sau) giúp mô hình AI hiểu mạch truyện, danh xưng và đại từ nhân xưng.
3. **Bảo toàn cấu trúc & Timestamp:**
   - Prompt yêu cầu trả về định dạng JSON hoặc cấu trúc định danh câu `[ID] -> Nội dung dịch`.
   - Thuật toán ánh xạ (Reassembly) kiểm tra số lượng câu trả về và gán chính xác vào timestamp gốc.
4. **Xuất bản:**
   - Cho phép người dùng chỉnh sửa từng câu trước khi xuất ra tệp `.vi.srt`.

### 4.2. Bộ điều phối Đồng bộ (Audio-Video Sync Engine)
1. **Đồng hồ thời gian thực (Real-time Clock):**
   - Lắng nghe sự kiện `TimeChanged` từ `LibVLC MediaPlayer` (tần suất ~50-100ms).
2. **Lập lịch phát Thuyết minh (Playback Scheduler):**
   - Tìm câu phụ đề có `StartTime <= currentTime < EndTime`.
   - Nếu câu đó có audio cache: kích hoạt phát audio.
3. **Xử lý sự kiện tua (Seek / Jump):**
   - Khi người dùng tua thanh trượt hoặc nhảy thời gian, scheduler lập tức ra lệnh hủy (Abort/Stop) câu audio đang phát, xác định lại vị trí thời gian mới và chỉ phát audio thuộc khoảng thời gian hiện tại.
4. **Hòa âm (Audio Ducking):**
   - Khi audio thuyết minh bắt đầu phát, tự động giảm âm lượng video gốc xuống mức cấu hình (ví dụ 20%).
   - Khi audio thuyết minh kết thúc, phục hồi âm lượng video gốc về 100%.

### 4.3. Quản lý Bộ nhớ đệm (Cache Management)
- Thư mục lưu trữ: `%AppData%/VietDubPlayer/Cache/{VideoHash}/` hoặc thư mục do người dùng chỉ định.
- Cấu trúc:
  - `subtitles_vi.srt`: Bản dịch tiếng Việt hoàn chỉnh.
  - `audio/{MD5(Text + Voice + Speed)}.wav`: Tệp âm thanh từng câu.
  - `project_state.json`: Trạng thái xử lý (câu nào đã dịch, câu nào đã sinh audio).
- Có nút xóa cache để giải phóng dung lượng ổ đĩa.
