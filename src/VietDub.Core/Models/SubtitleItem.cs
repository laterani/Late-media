using System;

namespace VietDub.Core.Models
{
    public enum AudioSynthesisStatus
    {
        Pending = 0,
        NotStarted = 0,
        Processing = 1,
        Generating = 1,
        Completed = 2,
        Failed = 3,
        Cancelled = 4
    }

    public class SubtitleItem
    {
        public int Index { get; set; }
        public TimeSpan StartTime { get; set; }
        public TimeSpan EndTime { get; set; }
        public string OriginalText { get; set; } = string.Empty;
        public string TranslatedText { get; set; } = string.Empty;
        public bool IsTranslated => !string.IsNullOrWhiteSpace(TranslatedText);
        public AudioSynthesisStatus AudioStatus { get; set; } = AudioSynthesisStatus.NotStarted;
        public string? AudioFilePath { get; set; }
        public TimeSpan? ActualAudioDuration { get; set; }
        public double SpeechRateUsed { get; set; } = 1.0;
        public TimeSpan Duration => EndTime - StartTime;

        public bool IsEmptyTranslation => string.IsNullOrWhiteSpace(TranslatedText);

        /// <summary>
        /// Chuỗi mô tả trạng thái kiểm tra chất lượng câu (độ dài, tốc độ, bản dịch).
        /// </summary>
        public string ValidationWarning
        {
            get
            {
                if (IsEmptyTranslation) return "⚠️ Bản dịch trống";
                if (Duration <= TimeSpan.Zero) return "⚠️ Thời lượng ≤ 0";

                string text = GetVietnameseDubbingText() ?? "";
                if (string.IsNullOrWhiteSpace(text)) return "⚠️ Chưa có nội dung";

                double words = text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).Length;
                double wps = Duration.TotalSeconds > 0 ? words / Duration.TotalSeconds : 0;

                if (wps > 4.0) return $"⚠️ Quá nhanh ({wps:0.0} từ/s)";
                if (wps > 3.3) return $"⚡ Hơi nhanh ({wps:0.0} từ/s)";
                return "✓ Bình thường";
            }
        }

        /// <summary>
        /// Hiển thị thời lượng âm thanh thực tế so với thời lượng phụ đề.
        /// </summary>
        public string FormattedAudioDuration
        {
            get
            {
                if (ActualAudioDuration.HasValue && ActualAudioDuration.Value > TimeSpan.Zero)
                {
                    return $"{ActualAudioDuration.Value.TotalSeconds:0.00}s / {Duration.TotalSeconds:0.00}s";
                }
                return $"- / {Duration.TotalSeconds:0.00}s";
            }
        }

        private const string VietnameseMarks = "àáảãạăắằẳẵặâấầẩẫậđèéẻẽẹêếềểễệìíỉĩịòóỏõọôốồổỗộơớờởỡợùúủũụưứừửữựỳýỷỹỵÀÁẢÃẠĂẮẰẲẴẶÂẤẦẨẪẬĐÈÉẺẼẸÊẾỀỂỄỆÌÍỈĨỊÒÓỎÕỌÔỐỒỔỖỘƠỚỜỞỠỢÙÚỦŨỤƯỨỪỬỮỰỲÝỶỸỴ";

        public static bool ContainsVietnameseMarks(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            foreach (char c in text)
            {
                if (VietnameseMarks.IndexOf(c) >= 0) return true;
            }
            return false;
        }

        public string? GetVietnameseDubbingText(string? sourceLanguage = null)
        {
            if (!string.IsNullOrWhiteSpace(TranslatedText))
            {
                return TranslatedText;
            }

            if (!string.IsNullOrWhiteSpace(OriginalText))
            {
                if (string.Equals(sourceLanguage, "Vietnamese", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(sourceLanguage, "vi", StringComparison.OrdinalIgnoreCase) ||
                    ContainsVietnameseMarks(OriginalText))
                {
                    return OriginalText;
                }
            }

            return null;
        }

        public static string GetStatusDisplayName(AudioSynthesisStatus status)
        {
            return status switch
            {
                AudioSynthesisStatus.Pending => "Chưa tạo",
                AudioSynthesisStatus.Processing => "⚙️ Đang tạo...",
                AudioSynthesisStatus.Completed => "✓ Sẵn sàng",
                AudioSynthesisStatus.Failed => "✗ Lỗi tạo",
                AudioSynthesisStatus.Cancelled => "⊘ Đã hủy",
                _ => "Chưa tạo"
            };
        }

        public SubtitleItem Clone()
        {
            return new SubtitleItem
            {
                Index = Index,
                StartTime = StartTime,
                EndTime = EndTime,
                OriginalText = OriginalText,
                TranslatedText = TranslatedText,
                AudioStatus = AudioStatus,
                AudioFilePath = AudioFilePath,
                ActualAudioDuration = ActualAudioDuration,
                SpeechRateUsed = SpeechRateUsed
            };
        }
    }
}
