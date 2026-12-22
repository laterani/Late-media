using System;
using System.Collections.Generic;

namespace VietDub.Core.Models
{
    public enum QualityIssueSeverity
    {
        Info,
        Warning,
        Error
    }

    public enum QualityIssueType
    {
        SentenceTooLong,       // Câu quá dài
        ReadingSpeedTooFast,   // Tốc độ đọc quá nhanh so với thời lượng
        EmptyTranslation,      // Câu dịch bị trống
        TimestampOverlap,      // Chồng lấn thời gian với câu khác
        InvalidTtsCharacters   // Ký tự không phù hợp cho TTS (emoji, ký tự điều khiển, tag lỗi)
    }

    /// <summary>
    /// Bản ghi lỗi hoặc cảnh báo chất lượng cho một câu phụ đề.
    /// </summary>
    public class SubtitleQualityIssue
    {
        public int SubtitleIndex { get; set; }
        public TimeSpan StartTime { get; set; }
        public TimeSpan EndTime { get; set; }
        public QualityIssueType IssueType { get; set; }
        public QualityIssueSeverity Severity { get; set; }
        public string Message { get; set; } = string.Empty;
        public string Suggestion { get; set; } = string.Empty;
        public string SampleText { get; set; } = string.Empty;
        public double CurrentValue { get; set; }
        public double ThresholdValue { get; set; }
    }

    /// <summary>
    /// Báo cáo tổng thể chất lượng phụ đề của toàn bộ track.
    /// </summary>
    public class SubtitleQualityReport
    {
        public int TotalSubtitlesChecked { get; set; }
        public List<SubtitleQualityIssue> Issues { get; set; } = new();
        public int ErrorCount => Issues.FindAll(i => i.Severity == QualityIssueSeverity.Error).Count;
        public int WarningCount => Issues.FindAll(i => i.Severity == QualityIssueSeverity.Warning).Count;
        public int InfoCount => Issues.FindAll(i => i.Severity == QualityIssueSeverity.Info).Count;
        public bool HasIssues => Issues.Count > 0;
        public string Summary => $"Đã kiểm tra {TotalSubtitlesChecked} câu: {ErrorCount} lỗi, {WarningCount} cảnh báo, {InfoCount} lưu ý.";
    }
}
