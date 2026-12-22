using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    /// <summary>
    /// Công cụ kiểm tra chất lượng phụ đề (Subtitle Quality Checker):
    /// - Phát hiện câu quá dài (ký tự hoặc số từ vượt ngưỡng).
    /// - Phát hiện tốc độ đọc quá nhanh so với thời lượng (vượt tốc độ TTS an toàn).
    /// - Phát hiện câu dịch trống khi câu gốc có nội dung.
    /// - Phát hiện thời gian chồng lấn giữa các câu (Timestamp Overlap).
    /// - Phát hiện ký tự không phù hợp cho TTS (emoji, thẻ HTML chưa làm sạch, ký tự đặc biệt).
    /// </summary>
    public static class SubtitleQualityChecker
    {
        public const int MaxRecommendedCharsPerSentence = 120;
        public const int MaxRecommendedWordsPerSentence = 25;
        public const double MaxSafeCharsPerSecond = 24.0;
        public const double MaxSafeSpeedRate = 1.35;

        private static readonly Regex HtmlTagRegex = new(@"<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex UnsafeTtsSymbolRegex = new(@"[♪♫★☆●◆■▲▼§@#$%^&*_=+~`|\\{}\[\]<>]", RegexOptions.Compiled);
        private static readonly Regex EmojiRegex = new(@"[\uD83C-\uDBFF\uDC00-\uDFFF]+", RegexOptions.Compiled);

        public static SubtitleQualityReport CheckQuality(
            SubtitleTrack track,
            double maxSpeechRate = MaxSafeSpeedRate,
            bool checkTranslations = true)
        {
            var report = new SubtitleQualityReport
            {
                TotalSubtitlesChecked = track.Count
            };

            for (int i = 0; i < track.Items.Count; i++)
            {
                var current = track.Items[i];
                string targetText = !string.IsNullOrWhiteSpace(current.TranslatedText)
                    ? current.TranslatedText
                    : current.OriginalText;

                double durationSec = (current.EndTime - current.StartTime).TotalSeconds;

                // 1. Kiểm tra câu quá dài (Sentence Too Long)
                if (targetText.Length > MaxRecommendedCharsPerSentence)
                {
                    report.Issues.Add(new SubtitleQualityIssue
                    {
                        SubtitleIndex = current.Index,
                        StartTime = current.StartTime,
                        EndTime = current.EndTime,
                        IssueType = QualityIssueType.SentenceTooLong,
                        Severity = targetText.Length > 180 ? QualityIssueSeverity.Error : QualityIssueSeverity.Warning,
                        Message = $"Câu quá dài ({targetText.Length} ký tự). Khuyến nghị dưới {MaxRecommendedCharsPerSentence} ký tự.",
                        Suggestion = "Cân nhắc tách câu thành 2 phân đoạn phụ đề nhỏ hơn để người nghe dễ theo dõi.",
                        SampleText = targetText,
                        CurrentValue = targetText.Length,
                        ThresholdValue = MaxRecommendedCharsPerSentence
                    });
                }

                // 2. Kiểm tra tốc độ đọc (Reading Speed Too Fast)
                if (durationSec > 0.1)
                {
                    double charsPerSec = targetText.Length / durationSec;
                    double estimatedRate = WavAudioHelper.CalculateSmartSpeechRate(targetText, current.EndTime - current.StartTime, 1.0, 1.5);

                    if (charsPerSec > MaxSafeCharsPerSecond || estimatedRate > maxSpeechRate)
                    {
                        report.Issues.Add(new SubtitleQualityIssue
                        {
                            SubtitleIndex = current.Index,
                            StartTime = current.StartTime,
                            EndTime = current.EndTime,
                            IssueType = QualityIssueType.ReadingSpeedTooFast,
                            Severity = estimatedRate > 1.45 ? QualityIssueSeverity.Error : QualityIssueSeverity.Warning,
                            Message = $"Tốc độ đọc dự kiến quá nhanh ({charsPerSec:F1} ký tự/giây, hệ số {estimatedRate:F2}x).",
                            Suggestion = "Kéo dài mốc kết thúc của câu phụ đề hoặc rút gọn bớt từ ngữ trong bản dịch.",
                            SampleText = targetText,
                            CurrentValue = charsPerSec,
                            ThresholdValue = MaxSafeCharsPerSecond
                        });
                    }
                }
                else
                {
                    report.Issues.Add(new SubtitleQualityIssue
                    {
                        SubtitleIndex = current.Index,
                        StartTime = current.StartTime,
                        EndTime = current.EndTime,
                        IssueType = QualityIssueType.ReadingSpeedTooFast,
                        Severity = QualityIssueSeverity.Error,
                        Message = "Thời lượng hiển thị câu quá ngắn (< 0.1 giây), không đủ để phát âm thanh.",
                        Suggestion = "Tăng thời lượng câu ít nhất 0.5 giây.",
                        SampleText = targetText,
                        CurrentValue = durationSec,
                        ThresholdValue = 0.5
                    });
                }

                // 3. Kiểm tra câu dịch trống (Empty Translation)
                if (checkTranslations && !string.IsNullOrWhiteSpace(current.OriginalText) && string.IsNullOrWhiteSpace(current.TranslatedText))
                {
                    report.Issues.Add(new SubtitleQualityIssue
                    {
                        SubtitleIndex = current.Index,
                        StartTime = current.StartTime,
                        EndTime = current.EndTime,
                        IssueType = QualityIssueType.EmptyTranslation,
                        Severity = QualityIssueSeverity.Warning,
                        Message = "Câu phụ đề chưa có bản dịch tiếng Việt.",
                        Suggestion = "Nhấn 'Dịch lại' hoặc nhập bản dịch thủ công trong bảng phụ đề.",
                        SampleText = current.OriginalText,
                        CurrentValue = 0,
                        ThresholdValue = 1
                    });
                }

                // 4. Kiểm tra thời gian chồng lấn (Timestamp Overlap)
                if (i < track.Items.Count - 1)
                {
                    var next = track.Items[i + 1];
                    if (current.EndTime > next.StartTime)
                    {
                        var overlap = current.EndTime - next.StartTime;
                        report.Issues.Add(new SubtitleQualityIssue
                        {
                            SubtitleIndex = current.Index,
                            StartTime = current.StartTime,
                            EndTime = current.EndTime,
                            IssueType = QualityIssueType.TimestampOverlap,
                            Severity = overlap.TotalMilliseconds > 500 ? QualityIssueSeverity.Error : QualityIssueSeverity.Warning,
                            Message = $"Thời gian chồng lấn {overlap.TotalMilliseconds:F0}ms với câu #{next.Index} ({next.StartTime:hh\\:mm\\:ss\\.fff}).",
                            Suggestion = "Điều chỉnh mốc kết thúc của câu này sớm hơn hoặc lùi mốc bắt đầu của câu kế tiếp.",
                            SampleText = $"{current.OriginalText} <-> {next.OriginalText}",
                            CurrentValue = overlap.TotalMilliseconds,
                            ThresholdValue = 0
                        });
                    }
                }

                // 5. Kiểm tra ký tự không phù hợp cho TTS (Invalid TTS Characters)
                if (HtmlTagRegex.IsMatch(targetText))
                {
                    report.Issues.Add(new SubtitleQualityIssue
                    {
                        SubtitleIndex = current.Index,
                        StartTime = current.StartTime,
                        EndTime = current.EndTime,
                        IssueType = QualityIssueType.InvalidTtsCharacters,
                        Severity = QualityIssueSeverity.Warning,
                        Message = "Nội dung chứa thẻ HTML hoặc styling chưa được loại bỏ (vd: <i>, <b>, <font>).",
                        Suggestion = "Hệ thống sẽ tự động làm sạch thẻ khi chuyển sang Piper TTS, nhưng bạn nên xóa thẻ trong bảng phụ đề.",
                        SampleText = targetText,
                        CurrentValue = 1,
                        ThresholdValue = 0
                    });
                }
                else if (EmojiRegex.IsMatch(targetText) || UnsafeTtsSymbolRegex.IsMatch(targetText))
                {
                    report.Issues.Add(new SubtitleQualityIssue
                    {
                        SubtitleIndex = current.Index,
                        StartTime = current.StartTime,
                        EndTime = current.EndTime,
                        IssueType = QualityIssueType.InvalidTtsCharacters,
                        Severity = QualityIssueSeverity.Info,
                        Message = "Nội dung chứa biểu tượng cảm xúc (emoji) hoặc ký hiệu âm nhạc (♪, ★) có thể khiến TTS phát âm sai.",
                        Suggestion = "Xóa biểu tượng trang trí khỏi nội dung thuyết minh.",
                        SampleText = targetText,
                        CurrentValue = 1,
                        ThresholdValue = 0
                    });
                }
            }

            return report;
        }
    }
}
