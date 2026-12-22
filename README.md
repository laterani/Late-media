# LATE MEDIA - TRÌNH PHÁT VIDEO THUYẾT MINH & DỊCH PHỤ ĐỀ AI

> **Late Media** (VietDub Player) là ứng dụng desktop hiện đại dành cho **Windows 10/11 64-bit**, tích hợp engine **LibVLC 3.x**, công nghệ dịch thuật AI tương thích chuẩn **OpenAI/Gemini/Groq/Ollama** và bộ tổng hợp giọng nói ngoại tuyến **Piper TTS**, mang đến trải nghiệm xem video kèm phụ đề và thuyết minh tiếng Việt tự động, mượt mà và an toàn tuyệt đối.

---

## 🌟 Tính Năng Chính

### 1. Trình phát Video VLC & Đồng Bộ Âm Thanh
- **Engine VLC 3.x Đỉnh Cao:** Phát mượt mà mọi định dạng (MP4, MKV, AVI, MOV, WebM, FLV), hỗ trợ tăng tốc phần cứng GPU, chụp ảnh màn hình, toàn màn hình (`F11`), tua tiến/lùi.
- **Preview Timeline Trực Quan:** Dải màu trực tiếp trên timeline hiển thị trạng thái từng phân đoạn (Chưa dịch, Đã dịch, Đã tạo TTS, Lỗi) kèm tính năng nhấp chuột để tua ngay tới câu thoại.
- **Đồng Bộ Thuyết Minh Mili-Giây & Audio Ducking:** Tự động hạ âm lượng video gốc khi thuyết minh cất lên và phục hồi ngay khi kết thúc; chống phát lặp, chống ngắt cụt câu thoại khi tua hoặc dừng.
- **Bù Trừ Tốc Độ Phát Thông Minh:** Tự động điều chỉnh nhẹ tốc độ đọc (`1.0x - 1.18x`) khi thời lượng audio dài hơn khoảng trống phụ đề mà vẫn giữ nguyên cao độ, không bị méo tiếng.

### 2. Dịch Thuật AI Đa Nhà Cung Cấp & Bảo Mật
- **Quản Lý Đa Hồ Sơ AI (Provider Profiles):** Hỗ trợ cấu hình độc lập cho Google Gemini, Groq, OpenAI, OpenRouter, hoặc Local Ollama (`http://localhost:11434`).
- **Mẫu Chỉ Thị Prompt (Prompt Templates):** 4 phong cách dịch thuật chuyên sâu (Phim điện ảnh, Ngắn gọn súc tích, Thuyết minh truyền cảm, Tài liệu học thuật) cùng chế độ tùy chỉnh.
- **Bảng Thuật Ngữ & Hồ Sơ Nhân Vật (Glossary & Profiles):** Quy định xưng hô theo nhân vật (Tôi - Cậu, Anh - Em) và bảng dịch thuật ngữ chuyên ngành nhất quán toàn bộ video.
- **Bảo Vệ Khóa Bằng Windows DPAPI:** Mỗi hồ sơ mã hóa bằng DPAPI riêng biệt kèm Entropy theo Id; tuyệt đối không fallback bằng Base64 thô.

### 3. Thuyết Minh Piper TTS Offline 100%
- **Không Cần Internet:** Hoạt động hoàn toàn cục bộ trên máy tính bằng mô hình giọng đọc tiếng Việt `vi_VN-vais1000-medium` (CC BY 4.0), bảo vệ quyền riêng tư tuyệt đối.
- **An Toàn Tiến Trình (Anti-Zombie):** Sử dụng `ProcessStartInfo.ArgumentList` chống lỗi ký tự đặc biệt; watchdog timeout 45s và hủy sạch cây tiến trình con (`Kill(entireProcessTree: true)`) khi hủy tác vụ.
- **Bộ Chuẩn Hóa Phát Âm Tiếng Việt:** Tự động phiên âm URL, Email, số thập phân, số La Mã, ký hiệu và từ viết tắt tiếng Anh sang âm vần tiếng Việt dễ đọc.

### 4. Quản Lý & Biên Tập Phụ Đề Chuyên Nghiệp
- **Hỗ Trợ Đa Định Dạng:** Đọc/ghi chuẩn SRT, WebVTT (`.vtt`), và ASS/SSA; tự động nhận diện UTF-8, UTF-16, Windows-1252.
- **Bộ Soát Lỗi Chất Lượng (Quality Checker):** Cảnh báo câu quá dài (>120 ký tự), tốc độ đọc quá nhanh (>4 từ/s), bản dịch trống, xung đột thời gian (overlap) và ký tự emoji/HTML chưa làm sạch.
- **Công Cụ Biên Tập Nhanh:** Chỉnh sửa trực tiếp trên DataGrid, Undo/Redo (`Ctrl+Z` / `Ctrl+Y`), Tìm kiếm & Thay thế (`Ctrl+F`), Gộp câu (`Ctrl+M`), Tách câu (`Ctrl+D`), Dịch chuyển Delay (`+/- ms`).

### 5. Gói Dự Án Độc Lập & Xử Lý Hàng Loạt
- **Gói Dự Án `.vdp` (Project Workspace):** Đóng gói toàn bộ video, phụ đề gốc, phụ đề dịch, bảng từ điển và các tệp âm thanh WAV thành 1 tệp nén duy nhất để sao lưu hoặc chuyển đổi máy.
- **Tự Động Phục Hồi (Auto-Resume):** Ghi nhớ vị trí phát và trạng thái dịch/TTS gần nhất khi khởi động lại ứng dụng.
- **Hàng Đợi Xử Lý Hàng Loạt (Batch Queue):** Cho phép nạp danh sách hàng chục video, thiết lập giới hạn luồng chạy song song (Concurrency Limit), Tạm dừng/Tiếp tục/Hủy bỏ linh hoạt.

### 6. Xuất Tệp Đa Năng
- Xuất phụ đề tiếng Việt `.srt` hoặc WebVTT `.vtt`.
- Xuất phụ đề song ngữ `.srt` (2 dòng: tiếng Việt trên, tiếng Anh dưới).
- Xuất toàn bộ dải âm thanh thuyết minh `.wav` đồng bộ theo mốc thời gian video.
- Ghép trực tiếp thành video `.mp4` hoàn chỉnh bằng FFmpeg.

---

## 🚀 Tải Về & Cài Đặt Nhanh (Windows 10/11 x64)

- **Cách 1 — Trình cài đặt 1 tệp `.exe` (Khuyên dùng):** Tải `LateMedia-Setup-Win-x64-v1.0.0.exe` tại mục [GitHub Releases](https://github.com/laterani/Late-media/releases/latest) và mở trực tiếp để cài (tự kèm .NET 8, LibVLC và Piper TTS offline).
- **Cách 2 — Bản Portable `.zip`:** Tải `LateMedia-Win-x64-v1.0.0-Portable.zip` tại [GitHub Releases](https://github.com/laterani/Late-media/releases/latest), giải nén và chạy `VietDub.WPF.exe`.

---

## 💻 Yêu Cầu Hệ Thống

- **Hệ điều hành:** Windows 10 hoặc Windows 11 (64-bit).
- **Môi trường chạy:** .NET 8.0 Desktop Runtime x64 (hoặc tự động có sẵn trong bản đóng gói Portable Self-Contained).
- **Bộ nhớ RAM:** Tối thiểu 4 GB (Khuyến nghị 8 GB trở lên).
- **Dung lượng trống:** ~500 MB cho ứng dụng và giọng đọc Piper TTS.

---

## 🚀 Hướng Dẫn Cài Đặt & Chạy Ứng Dụng

### Cách 1: Sử dụng Script chạy nhanh (PowerShell)
Mở PowerShell tại thư mục dự án:
```powershell
.\Run-VietDub.ps1
```

### Cách 2: Biên dịch và chạy từ mã nguồn (.NET SDK)
Yêu cầu đã cài [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0):
```powershell
# 1. Tải Piper TTS và mô hình giọng đọc tiếng Việt offline (nếu chưa có)
.\tools\piper\download_piper.ps1

# 2. Khôi phục gói NuGet và biên dịch
dotnet build VietDub.sln -c Release

# 3. Khởi chạy ứng dụng
dotnet run --project src/VietDub.WPF/VietDub.WPF.csproj
```

### Cách 3: Chạy toàn bộ bộ kiểm thử tự động (206 Tests)
```powershell
dotnet test VietDub.sln
```

---

## 📦 Hướng Dẫn Đóng Gói Phát Hành (Self-Contained Portable)

Để tạo bản phát hành chạy độc lập, không yêu cầu người dùng phải cài trước .NET Runtime:

```powershell
dotnet publish src/VietDub.WPF/VietDub.WPF.csproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -o publish/VietDubPlayer-Win-x64
```

Sau khi hoàn tất, thư mục `publish/VietDubPlayer-Win-x64` sẽ chứa toàn bộ tệp chạy sẵn sàng đóng gói ZIP và phân phối cho người dùng cuối.

---

## ⌨️ Phím Tắt Tiện Dụng

| Phím tắt | Chức năng |
| :--- | :--- |
| `Space` | Phát / Tạm dừng video |
| `F11` / `Alt+Enter` | Bật / Tắt chế độ xem Toàn màn hình |
| `Left Arrow` / `Right Arrow` | Tua lùi / Tua tiến 5 giây |
| `Up Arrow` / `Down Arrow` | Tăng / Giảm âm lượng video |
| `Ctrl + Z` / `Ctrl + Y` | Hoàn tác (Undo) / Làm lại (Redo) thao tác sửa phụ đề |
| `Ctrl + F` | Bật / Tắt thanh Tìm kiếm & Thay thế |
| `Ctrl + M` | Gộp các câu phụ đề đang chọn |
| `Ctrl + D` | Tách câu phụ đề hiện tại làm đôi |
| `Ctrl + O` | Mở gói dự án (.vdp) |
| `Ctrl + S` | Lưu gói dự án (.vdp) |
| `S` | Chụp ảnh khung hình video hiện tại (Snapshot) |
| `M` | Bật / Tắt thuyết minh tiếng Việt |

---

## 🛡️ Kiến Trúc An Toàn & Bảo Mật

1. **Bảo Mật API Key:** Được mã hóa an toàn bằng Windows DPAPI, không lưu plaintext, không fallback Base64, tự động lọc khỏi mọi log chẩn đoán.
2. **Chống Tấn Công Zip Slip:** Mọi quy trình giải nén (Cập nhật VLC, Import gói dự án `.vdp`, Cập nhật ứng dụng) đều xác thực FullPath và chặn tuyệt đối các đường dẫn chứa `..`.
3. **An Toàn Tiến Trình Hệ Thống:** Mọi tiến trình ngoài (Piper TTS, FFmpeg, Explorer) đều sử dụng `ProcessStartInfo.ArgumentList`, triệt tiêu nguy cơ Command Injection.
4. **Ghi Tệp Nguyên Tử (Atomic Write):** Ghi dữ liệu ra tệp `.tmp` trước khi thay thế tệp chính thức, loại trừ nguy cơ hỏng file khi mất điện đột ngột hoặc tắt app.
5. **Chế Độ Ngoại Tuyến (Offline Mode):** Tự động phát hiện mạng, cho phép ngắt kết nối Internet chủ động mà vẫn xem video, chỉnh sửa phụ đề và thuyết minh offline bằng Piper TTS.

---

## 📚 Tài Liệu Kèm Theo

- [TROUBLESHOOTING.md](TROUBLESHOOTING.md) — Hướng dẫn xử lý lỗi kỹ thuật & chẩn đoán chi tiết.
- [UPGRADE_VLC.md](UPGRADE_VLC.md) — Hướng dẫn nâng cấp độc lập thư viện LibVLC từ VideoLAN.
- [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) — Thông báo bản quyền và giấy phép mã nguồn mở bên thứ ba.
- [ARCHITECTURE.md](ARCHITECTURE.md) — Tài liệu thiết kế kiến trúc hệ thống chuyên sâu.
