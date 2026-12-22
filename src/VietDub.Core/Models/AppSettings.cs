using System;

namespace VietDub.Core.Models
{
    public enum SubtitleDisplayMode
    {
        VietnameseOnly = 0, // Mỗi tiếng Việt
        OriginalOnly = 1,   // Mỗi phụ đề gốc
        Bilingual = 2,      // Cả hai (Song ngữ)
        Off = 3             // Tắt phụ đề
    }

    public class AppSettings
    {
        public int ConfigVersion { get; set; } = 1;
        public string BaseUrl { get; set; } = "https://api.openai.com/v1";
        public string EncryptedApiKey { get; set; } = string.Empty;
        public string SelectedModel { get; set; } = "gpt-4o-mini";
        public string SourceLanguage { get; set; } = "Auto";
        public int BatchSize { get; set; } = 15;
        public string SelectedVoice { get; set; } = "vi_VN-vais1000-medium";
        public double SpeechRate { get; set; } = 1.0;
        public bool AutoFitSpeechRate { get; set; } = true; // Tự động căn chỉnh tốc độ đọc vừa khớp thời lượng phụ đề
        public double MaxAutoSpeechRate { get; set; } = 1.25; // Giới hạn tốc độ tối đa an toàn (1.05x - 1.35x, mặc định 1.25x - chuẩn êm tai, rõ chữ)
        public int DubbingVolumePercent { get; set; } = 100; // Âm lượng thuyết minh (0-100%)
        public int OriginalAudioVolumePercent { get; set; } = 20; // Giảm âm tiếng gốc khi phát thuyết minh (0-50%)
        public int SubtitleFontSize { get; set; } = 22;
        public SubtitleDisplayMode SubtitleMode { get; set; } = SubtitleDisplayMode.VietnameseOnly;
        public string CustomCacheDirectory { get; set; } = string.Empty;
        public bool AutoPlayDubbing { get; set; } = true;
        public bool EnableAudioDucking { get; set; } = false; // Mặc định KHÔNG giảm âm video gốc khi thuyết minh nói
        public bool AutoCheckVlcUpdates { get; set; } = true;
        public string CurrentVlcVersion { get; set; } = "3.0.24";

        // Cài đặt bộ đệm & điều tiết tốc độ (Pre-buffering & Throttling)
        public int PreBufferSubtitleMinutes { get; set; } = 5; // Dịch sẵn tối thiểu 5 phút
        public int PreBufferTtsMinutes { get; set; } = 2;      // TTS sẵn tối thiểu 2 phút
        public int RequestDelayMs { get; set; } = 2500;       // Giãn cách giữa các lần gọi API tránh vượt RPM limit
        public bool EnableStreamingDubbing { get; set; } = true; // Vừa chạy vừa làm thuyết minh cuốn chiếu

        // Cài đặt Dịch thuật nâng cao & Thuật ngữ
        public string PromptTemplate { get; set; } = string.Empty; // Mẫu prompt tùy chỉnh
        public string GlossaryTerms { get; set; } = string.Empty;  // Từ điển thuật ngữ, tên riêng, xưng hô
        public bool PreserveProperNouns { get; set; } = false;      // Giữ nguyên tên riêng không phiên âm

        // Cài đặt TTS nâng cao
        public double Pitch { get; set; } = 1.0;                    // Cao độ giọng đọc (1.0 = bình thường)
        public bool AutoSplitLongSentences { get; set; } = true;    // Tự động tách câu quá dài cho TTS

        // Chủ đề giao diện & Phiên làm việc gần nhất
        public string AppTheme { get; set; } = "Dark"; // "Dark" hoặc "Light"
        public string? LastOpenedVideoPath { get; set; }
        public string? LastOpenedSubtitlePath { get; set; }
        public string? LastOpenedProjectPath { get; set; }
        public long LastPlaybackPositionMs { get; set; } = 0;
        public bool AutoResumeLastProject { get; set; } = true;

        // Quản lý Profile nhà cung cấp AI đa nền tảng
        public string ActiveProfileId { get; set; } = string.Empty;
        public System.Collections.Generic.List<ProviderProfile> ProviderProfiles { get; set; } = new();

        // Chế độ ngoại tuyến & Quyền riêng tư ghi log
        public bool ForceOfflineMode { get; set; } = false;
        public bool LogSubtitleContent { get; set; } = false; // Mặc định FALSE: Không ghi nội dung phụ đề vào log kỹ thuật để bảo vệ quyền riêng tư

        // Lưu ý: ApiKey thô chỉ tồn tại trong bộ nhớ RAM, không serialize lưu ra file JSON
        [System.Text.Json.Serialization.JsonIgnore]
        public string ApiKey { get; set; } = string.Empty;

        // Cờ đánh dấu nếu file cấu hình có khóa đã lưu nhưng giải mã DPAPI thất bại (vd: chuyển máy/đổi user)
        [System.Text.Json.Serialization.JsonIgnore]
        public bool DecryptionFailed { get; set; } = false;
    }
}
