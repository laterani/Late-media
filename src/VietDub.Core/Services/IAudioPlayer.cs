using System;

namespace VietDub.Core.Services
{
    /// <summary>
    /// Giao diện phát âm thanh trừu tượng cho phép phát thuyết minh độc lập với UI framework,
    /// hỗ trợ kiểm thử đơn vị tự động (Unit Test / Mocking) và chuyển đổi linh hoạt player backend.
    /// </summary>
    public interface IAudioPlayer : IDisposable
    {
        /// <summary>
        /// Kích hoạt khi phát xong tệp âm thanh.
        /// </summary>
        event EventHandler? MediaEnded;

        /// <summary>
        /// Kích hoạt khi xảy ra lỗi phát tệp âm thanh (định dạng hỏng, thiếu codec, tệp bị khóa).
        /// </summary>
        event EventHandler<Exception>? MediaFailed;

        /// <summary>
        /// Âm lượng phát (0.0 đến 1.0).
        /// </summary>
        double Volume { get; set; }

        /// <summary>
        /// Tỷ lệ tốc độ phát (SpeedRatio, ví dụ: 1.0 = chuẩn, 1.15 = nhanh hơn 15%).
        /// </summary>
        double SpeedRatio { get; set; }

        /// <summary>
        /// Vị trí phát hiện tại.
        /// </summary>
        TimeSpan Position { get; set; }

        /// <summary>
        /// Kiểm tra player có đang phát âm thanh không.
        /// </summary>
        bool IsPlaying { get; }

        /// <summary>
        /// Mở tệp âm thanh theo đường dẫn.
        /// </summary>
        void Open(string filePath);

        /// <summary>
        /// Bắt đầu phát.
        /// </summary>
        void Play();

        /// <summary>
        /// Tạm dừng.
        /// </summary>
        void Pause();

        /// <summary>
        /// Dừng phát và đặt lại vị trí về đầu.
        /// </summary>
        void Stop();

        /// <summary>
        /// Đóng tệp âm thanh và giải phóng tài nguyên/file lock.
        /// </summary>
        void Close();
    }
}
