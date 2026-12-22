# THÔNG BÁO BẢN QUYỀN VÀ GIẤY PHÉP BÊN THỨ BA (THIRD PARTY NOTICES)

Dự án VietDub Player sử dụng các thư viện mã nguồn mở, công cụ bên ngoài và bộ dữ liệu sau đây:

---

## 1. LibVLC & LibVLCSharp
- **Tác giả:** VideoLAN Organization (https://www.videolan.org)
- **Giấy phép:** GNU Lesser General Public License version 2.1 or later (LGPL-2.1+)
- **Cách sử dụng:** Liên kết động thông qua thư viện P/Invoke `LibVLCSharp` và các tệp nhị phân native `libvlc.dll`, `libvlccore.dll`.
- **Thông báo:** Mã nguồn của LibVLC và LibVLCSharp có thể truy cập công khai tại https://code.videolan.org/videolan/LibVLCSharp. Người dùng có quyền thay thế các tệp thư viện động LibVLC bằng các phiên bản tương thích khác.

---

## 2. Piper TTS & Mô hình Giọng Nói
- **Piper TTS Engine:**
  - **Tác giả:** Michael Hansen (Rhasspy)
  - **Giấy phép:** MIT License
  - **Nguồn:** https://github.com/rhasspy/piper
- **Mô hình Giọng Nói Tiếng Việt (`vi_VN-vais1000-medium`):**
  - **Bộ dữ liệu:** VAIS-1000 Vietnamese Speech Synthesis Corpus
  - **Tác giả:** Voice AI Studio (VAIS)
  - **Giấy phép:** Creative Commons Attribution 4.0 International (CC BY 4.0)
  - **Nguồn:** https://huggingface.co/rhasspy/piper-voices

---

## 3. Microsoft .NET Runtime & Libraries
- **Nhà phát triển:** Microsoft Corporation
- **Giấy phép:** MIT License
- **Các gói thư viện:**
  - `System.Security.Cryptography.ProtectedData` (MIT License)
  - `System.Text.Json` (MIT License)
  - `System.IO.FileSystem.AccessControl` (MIT License)

---

## 4. FFmpeg Multimedia Framework (Tùy chọn bên ngoài)
- **Tác giả:** Dự án FFmpeg (https://ffmpeg.org)
- **Giấy phép:** GNU Lesser General Public License (LGPL 2.1+) hoặc GNU General Public License (GPL 2.0+) tùy cấu hình build.
- **Cách sử dụng:** VietDub Player gọi `ffmpeg.exe` dưới dạng tiến trình độc lập bên ngoài (Out-of-Process CLI) qua `ProcessStartInfo.ArgumentList` để ghép video và audio. Ứng dụng không nhúng tĩnh hoặc sửa đổi mã nguồn FFmpeg.

---

## 5. Dữ liệu Mẫu (Sample Media)
- Video mẫu `sample_video.mp4` được trích từ phim hoạt hình ngắn mã nguồn mở **Big Buck Bunny** © 2008, Blender Foundation (https://www.blender.org), giấy phép Creative Commons Attribution 3.0.
