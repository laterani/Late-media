using System;

namespace VietDub.Core.Models
{
    public enum BatchItemStatus
    {
        Queued,
        Processing,
        Paused,
        Completed,
        Failed,
        Cancelled
    }

    /// <summary>
    /// Mục công việc trong hàng đợi xử lý hàng loạt nhiều video.
    /// </summary>
    public class BatchQueueItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string VideoPath { get; set; } = string.Empty;
        public string SubtitlePath { get; set; } = string.Empty;
        public string OutputVideoPath { get; set; } = string.Empty;
        public BatchItemStatus Status { get; set; } = BatchItemStatus.Queued;
        public double ProgressPercent { get; set; } = 0;
        public string CurrentStep { get; set; } = "Chờ xử lý";
        public string ErrorMessage { get; set; } = string.Empty;
        public DateTime AddedAt { get; set; } = DateTime.UtcNow;
        public DateTime? CompletedAt { get; set; }
        public int TotalSubtitles { get; set; }
        public int TranslatedSubtitles { get; set; }
        public int SynthesizedAudios { get; set; }

        public string DisplayName => System.IO.Path.GetFileName(VideoPath);
    }

    public class BatchQueueConfig
    {
        public int MaxConcurrentTasks { get; set; } = 1; // Giới hạn số task chạy song song (mặc định 1 để bảo vệ RAM/GPU)
        public bool AutoExportVideo { get; set; } = true;
        public bool OverwriteExisting { get; set; } = false;
    }
}
