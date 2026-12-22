# LỘ TRÌNH PHÁT TRIỂN DỰ ÁN VIETDUB PLAYER

VietDub Player là ứng dụng desktop Windows (Windows 10/11 64-bit) mã nguồn mở, cho phép phát video với phụ đề, tự động dịch phụ đề sang tiếng Việt qua các API AI (OpenAI-compatible) và tạo giọng thuyết minh tiếng Việt đồng bộ bằng Piper TTS chạy offline.

---

## Giai đoạn 1: Khảo sát, Môi trường & Thiết kế Kiến trúc (Hiện tại)
- [x] Khảo sát môi trường hệ thống Windows: Winget, PATH, .NET SDK, Piper runtime.
- [x] Đánh giá thư viện: `LibVLCSharp.WPF`, `VideoLAN.LibVLC.Windows` (3.x stable), Piper TTS C++ standalone (`piper.exe`).
- [x] Lựa chọn mô hình giọng đọc tiếng Việt: `vi_VN-vais1000-medium` (CC BY 4.0 - thương mại và phi thương mại an toàn).
- [ ] Cài đặt .NET 8.0 SDK (LTS) trên máy.
- [ ] Tạo tài liệu kiến trúc kỹ thuật (`ARCHITECTURE.md`) và đánh giá giấy phép (`LICENSE_REVIEW.md`).

---

## Giai đoạn 2: Trình phát MVP Windows
- [ ] Khởi tạo solution .NET 8 WPF:
  - `VietDub.Core`: Chứa toàn bộ business logic (quản lý phụ đề, gọi API dịch, engine TTS, cấu hình, mã hóa bảo mật).
  - `VietDub.WPF`: Giao diện đồ họa WPF hiện đại (Modern UI / Fluent Design), điều khiển LibVLCSharp.
- [ ] Tích hợp LibVLC:
  - Khởi tạo LibVLC runtime và `LibVLCSharp.WPF.VideoView`.
  - Mở file video (hỗ trợ đường dẫn có dấu tiếng Việt, Unicode).
  - Các nút điều khiển: Phát / Tạm dừng / Tua tới / Tua lui / Thanh tiến trình kéo thả / Điều chỉnh âm lượng.
- [ ] Đọc và hiển thị phụ đề SRT:
  - Parser SRT chuẩn RFC/SubRip, hỗ trợ UTF-8, UTF-8 BOM, UTF-16.
  - Hiển thị phụ đề đè lên video hoặc vùng phụ đề riêng biệt.
  - Tinh chỉnh cỡ chữ, màu sắc, vị trí hiển thị phụ đề.
- [ ] Màn hình cấu hình API AI:
  - Nhập Base URL (OpenAI, Claude proxy, Gemini proxy, Groq...).
  - Nhập API Key (lưu bảo mật qua Windows Data Protection API - DPAPI, không lưu plain text).
  - Nút kiểm tra kết nối API và tự quét danh sách model khả dụng (`/v1/models`).
- [ ] Pipeline dịch phụ đề:
  - Chunking phụ đề thông minh: gom 15-30 câu/lô kèm ngữ cảnh liền kề để dịch mượt mà.
  - Prompt bảo toàn cấu trúc ID và timestamp, giữ nguyên tên riêng/thuật ngữ.
  - Lưu kết quả dịch thành file `.vi.srt` lưu trong cache/thư mục dự án.
  - Nút xuất file SRT tiếng Việt ra máy.

---

## Giai đoạn 3: Tích hợp Piper TTS (Offline)
- [x] Đóng gói hoặc tải tự động `piper_windows_amd64` (standalone runtime) vào thư mục `tools/piper/`.
- [x] Tích hợp mô hình giọng tiếng Việt `vi_VN-vais1000-medium` (.onnx và .onnx.json).
- [x] Giao diện cấu hình TTS: Chọn tốc độ đọc (speech rate: 0.8x - 1.5x), âm lượng thuyết minh, nút nghe thử giọng.
- [x] Xử lý sinh âm thanh từng câu phụ đề:
  - Sinh file `.wav` theo từng subtitle index.
  - Bộ nhớ đệm cache âm thanh theo hash MD5 (nội dung câu + model voice + tốc độ).
  - Tiến trình hiển thị số câu đã sinh audio, nút dừng (cancel) và thử lại khi lỗi.

---

## Giai đoạn 4: Đồng bộ Âm thanh Thuyết minh & Video
- [x] Đồng bộ phát audio theo clock thời gian thực của LibVLC MediaPlayer:
  - Scheduler kiểm tra timestamp hiện tại của video để kích hoạt câu audio tương ứng.
  - Hỗ trợ tua tới / tua lui: lập tức dừng câu audio cũ, đồng bộ ngay sang audio tại vị trí mới.
  - Hỗ trợ tạm dừng (Pause) và tiếp tục (Resume) video đồng bộ với audio thuyết minh.
- [x] Điều khiển hòa âm (Audio Mixing / Ducking):
  - Tùy chọn: Tắt tiếng gốc / Giữ tiếng gốc nhỏ (Audio Ducking: giảm âm lượng video gốc xuống 20% khi câu thuyết minh đang phát) / Khôi phục âm lượng gốc khi dứt câu.
  - Tùy chỉnh âm lượng thuyết minh (0-100%).

---

## Giai đoạn 5: Hoàn thiện, Đóng gói & Phát hành
- [ ] Kiểm thử toàn diện: Video tiếng Việt, file phụ đề lớn (>1000 câu), mạng gián đoạn, API rate limit.
- [ ] Đảm bảo bảo mật: Tuyệt đối không ghi API key vào log hoặc commit vào git.
- [ ] Hướng dẫn sử dụng chi tiết bằng tiếng Việt (`README.md`).
- [ ] Đóng gói phát hành bản chạy độc lập (Self-contained Windows x64 Publish).
