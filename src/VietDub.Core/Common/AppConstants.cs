using System;
using System.IO;

namespace VietDub.Core.Common
{
    /// <summary>
    /// Các hằng số, tham số cấu hình và giới hạn an toàn tập trung của ứng dụng VietDub Player.
    /// Giúp loại bỏ hard-code rải rác và đảm bảo tính nhất quán trên toàn bộ giải pháp.
    /// </summary>
    public static class AppConstants
    {
        #region Application Info & Versions

        /// <summary>
        /// Phiên bản hiện tại của ứng dụng.
        /// </summary>
        public const string CurrentAppVersion = "1.0.0";

        /// <summary>
        /// Tên ứng dụng hiển thị.
        /// </summary>
        public const string ApplicationName = "Late Media";

        /// <summary>
        /// Phiên bản lược đồ trạng thái dự án (Project State Schema Version).
        /// </summary>
        public const int ProjectSchemaVersion = 2;

        /// <summary>
        /// Phần mở rộng định dạng tệp gói dự án đóng gói.
        /// </summary>
        public const string ProjectPackageExtension = ".vdp";

        #endregion

        #region File & Directory Names

        public const string ProjectStateFileName = "project_state.json";
        public const string OriginalSubtitlesFileName = "subtitles_original.srt";
        public const string TranslatedSubtitlesFileName = "subtitles_vi.srt";
        public const string GlossaryFileName = "glossary.json";
        public const string SettingsFileName = "vietdub_settings.json";

        public const string AudioSubdir = "audio";
        public const string VoicesSubdir = "voices";
        public const string LibVlcSubdir = "libvlc";
        public const string LogsSubdir = "logs";
        public const string ToolsSubdir = "tools";

        #endregion

        #region Subtitle & Quality Thresholds

        /// <summary>
        /// Độ dài ký tự tối đa khuyến nghị cho một câu phụ đề trước khi cảnh báo hoặc tự động tách.
        /// </summary>
        public const int MaxRecommendedSentenceLength = 120;

        /// <summary>
        /// Tốc độ đọc tối đa khuyến nghị (từ / giây) trước khi cảnh báo đọc quá nhanh.
        /// </summary>
        public const double MaxWordsPerSecond = 4.0;

        /// <summary>
        /// Tốc độ đọc tối đa khuyến nghị (ký tự / giây) cho thuyết minh tiếng Việt.
        /// </summary>
        public const double MaxCharsPerSecond = 22.0;

        /// <summary>
        /// Thời lượng câu phụ đề tối thiểu để coi là hợp lệ (mili-giây).
        /// </summary>
        public const int MinSubtitleDurationMs = 150;

        /// <summary>
        /// Giới hạn bù trừ tốc độ phát Piper TTS tối đa (1.18x) để giọng đọc vẫn tự nhiên không bị biến dạng cao độ.
        /// </summary>
        public const double MaxSpeechSpeedSmoothingRatio = 1.18;

        #endregion

        #region Audio Ducking Defaults

        /// <summary>
        /// Mức âm lượng video gốc khi bị giảm âm nền (Ducking) mặc định (%).
        /// </summary>
        public const int DefaultDuckingVolumePercent = 20;

        /// <summary>
        /// Mức âm lượng video gốc mặc định khi phục hồi (%).
        /// </summary>
        public const int DefaultVideoVolumePercent = 80;

        /// <summary>
        /// Mức âm lượng thuyết minh mặc định (%).
        /// </summary>
        public const int DefaultDubbingVolumePercent = 100;

        #endregion

        #region Timeouts & Retries

        /// <summary>
        /// Thời gian chờ tối đa khi thực thi tiến trình Piper TTS (giây) trước khi watchdog kích hoạt kill.
        /// </summary>
        public const int PiperProcessTimeoutSeconds = 45;

        /// <summary>
        /// Thời gian timeout mặc định cho các yêu cầu HTTP API (giây).
        /// </summary>
        public const int DefaultHttpTimeoutSeconds = 60;

        /// <summary>
        /// Số lần thử lại tối đa cho các lỗi tạm thời (429, 5xx, Network Timeout).
        /// </summary>
        public const int DefaultMaxApiRetries = 3;

        /// <summary>
        /// Số lượng câu phụ đề tối đa trong một đợt dịch gửi tới AI (Batch size).
        /// </summary>
        public const int DefaultBatchSubtitlesSize = 25;

        /// <summary>
        /// Số tác vụ xử lý hàng loạt đồng thời tối đa.
        /// </summary>
        public const int MaxBatchProcessingConcurrency = 4;

        #endregion

        #region Official Update Endpoints & Cryptographic Signing

        /// <summary>
        /// URL manifest cập nhật chính thức thuộc quyền sở hữu của laterani/Late-media (SEC-10).
        /// </summary>
        public const string OfficialUpdateManifestUrl = "https://raw.githubusercontent.com/laterani/Late-media/main/update_manifest.json";

        /// <summary>
        /// Danh sách tên miền HTTPS được phép phục vụ gói cập nhật ứng dụng.
        /// </summary>
        public static readonly string[] AllowedUpdateHosts =
        {
            "raw.githubusercontent.com",
            "github.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com"
        };

        /// <summary>
        /// Khóa công khai RSA-2048 (định dạng SubjectPublicKeyInfo DER Base64) để xác minh chữ ký số RSA-SHA256 của bản cập nhật.
        /// Chuỗi ký chuẩn: "{Version}|{DownloadUrl}|{Sha256ChecksumLower}".
        /// </summary>
        public const string UpdateSigningPublicKeySpkiBase64 =
            "MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAnqKdWzm/PrjTH1OQyCXNQGUwX0wlHl+PV2a66RaNKAzJQ95jAGzLJ/0KJyKAHM26Xtk9m8ZqTADg9EPhdmV5UfcWm8fUx+atEYL2bAewYSZeiKMf4tvsdeeaAzMa2R194fYA65pEB7PaN6n232JrTiFGvLXW2isZ9iSZtLZUVbTa/ZJ1meT0HVoFIpcy05NM/4Q2wDeE6mlPagV3iLMh1xFx5cekUfCOfgcss6WvxqI9bFKJAgmsmcm37eMzcLCdVBd7KH8q4g5MPQghRDz2FS2vztO5TW2KPhTLfQDQPLhN+koge+lxNxfUtyN0oRHChuPTjQdYwXVpfYup5COcEQIDAQAB";

        #endregion
    }
}
