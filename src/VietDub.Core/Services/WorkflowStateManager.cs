using System;
using System.Collections.Generic;
using System.Linq;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    public enum WorkflowStep
    {
        OpenVideo = 1,
        LoadSubtitles = 2,
        Translate = 3,
        SynthesizeTts = 4,
        PreviewAndExport = 5
    }

    /// <summary>
    /// Quản lý trạng thái luồng thao tác (Workflow State Manager):
    /// Tính toán bước hiện tại trong quy trình 5 bước, kiểm soát gating (khóa/mở) các nút thao tác
    /// và cung cấp dữ liệu tiến độ trực quan cho giao diện người dùng.
    /// </summary>
    public class WorkflowStateManager
    {
        public WorkflowStep DetermineCurrentStep(
            bool hasVideo,
            bool hasSubtitles,
            int totalSubtitles,
            int translatedCount,
            int ttsReadyCount)
        {
            if (!hasVideo)
            {
                return WorkflowStep.OpenVideo;
            }

            if (!hasSubtitles || totalSubtitles == 0)
            {
                return WorkflowStep.LoadSubtitles;
            }

            if (translatedCount < totalSubtitles)
            {
                return WorkflowStep.Translate;
            }

            if (ttsReadyCount < totalSubtitles)
            {
                return WorkflowStep.SynthesizeTts;
            }

            return WorkflowStep.PreviewAndExport;
        }

        public bool CanStartTranslation(bool hasSubtitles, int totalSubtitles)
        {
            return hasSubtitles && totalSubtitles > 0;
        }

        public bool CanStartTts(int translatedCount)
        {
            return translatedCount > 0;
        }

        public bool CanExport(bool hasSubtitles, int totalSubtitles)
        {
            return hasSubtitles && totalSubtitles > 0;
        }

        public (int total, int translated, int missingTranslation, int ttsReady, int missingTts) GetStatistics(SubtitleTrack? track)
        {
            if (track == null || track.Count == 0)
            {
                return (0, 0, 0, 0, 0);
            }

            int total = track.Count;
            int translated = track.Items.Count(i => !string.IsNullOrWhiteSpace(i.TranslatedText));
            int missingTrans = total - translated;
            int ttsReady = track.Items.Count(i => i.AudioStatus == AudioSynthesisStatus.Completed && !string.IsNullOrEmpty(i.AudioFilePath));
            int missingTts = total - ttsReady;

            return (total, translated, missingTrans, ttsReady, missingTts);
        }
    }
}
