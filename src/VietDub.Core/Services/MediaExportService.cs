using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Common;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    /// <summary>
    /// Service phụ trách toàn bộ hoạt động xuất tệp truyền thông:
    /// Xuất SRT tiếng Việt, SRT song ngữ, WebVTT (.vtt), dải audio WAV đồng bộ, và xuất Video MP4 qua FFmpeg.
    /// Toàn bộ thao tác ghi tệp đều đảm bảo Atomic Write và xử lý CancellationToken xuyên suốt.
    /// </summary>
    public class MediaExportService
    {
        public bool ExportVietnameseSrt(string destinationPath, IEnumerable<SubtitleItem> items)
        {
            try
            {
                SubtitleParser.SaveSrtFile(destinationPath, items, useTranslatedText: true, reindexSequential: true);
                SafeDiagnosticLogger.Information($"Đã xuất phụ đề tiếng Việt thành công: {destinationPath}");
                return true;
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Error($"Lỗi xuất phụ đề tiếng Việt: {destinationPath}", ex);
                return false;
            }
        }

        public bool ExportBilingualSrt(string destinationPath, IEnumerable<SubtitleItem> items)
        {
            try
            {
                string content = SubtitleParser.ExportBilingualSrt(items);
                SecureStorage.WriteFileAtomic(destinationPath, content, new UTF8Encoding(true));
                SafeDiagnosticLogger.Information($"Đã xuất phụ đề song ngữ thành công: {destinationPath}");
                return true;
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Error($"Lỗi xuất phụ đề song ngữ: {destinationPath}", ex);
                return false;
            }
        }

        public bool ExportWebVtt(string destinationPath, IEnumerable<SubtitleItem> items, bool useTranslatedText = true)
        {
            try
            {
                string content = SubtitleParser.ExportWebVtt(items, useTranslatedText);
                SecureStorage.WriteFileAtomic(destinationPath, content, new UTF8Encoding(false));
                SafeDiagnosticLogger.Information($"Đã xuất WebVTT thành công: {destinationPath}");
                return true;
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Error($"Lỗi xuất WebVTT: {destinationPath}", ex);
                return false;
            }
        }

        public async Task<(bool success, string message)> ExportFullTimelineAudioAsync(
            SubtitleTrack track,
            string destinationWavPath,
            TimeSpan totalDuration,
            CancellationToken cancellationToken = default)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool ok = await Task.Run(() => WavAudioHelper.ExportFullTimelineWav(track, destinationWavPath, totalDuration), cancellationToken);
                if (ok && File.Exists(destinationWavPath))
                {
                    return (true, $"Đã xuất track âm thanh thành công: {Path.GetFileName(destinationWavPath)}");
                }
                return (false, "Không thể tổng hợp track âm thanh.");
            }
            catch (OperationCanceledException)
            {
                return (false, "Thao tác xuất tệp âm thanh đã bị hủy bởi người dùng.");
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Error($"Lỗi xuất full timeline audio: {destinationWavPath}", ex);
                return (false, $"Lỗi không mong muốn: {ex.Message}");
            }
        }

        public async Task<(bool success, string message)> ExportDubbedVideoWithFfmpegAsync(
            string videoPath,
            string audioTrackPath,
            string outputPath,
            string? subtitlePath = null,
            CancellationToken cancellationToken = default)
        {
            try
            {
                return await WavAudioHelper.ExportDubbedVideoWithFfmpegAsync(
                    videoPath,
                    audioTrackPath,
                    outputPath,
                    subtitlePath,
                    cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return (false, "Tiến trình FFmpeg đã bị hủy bởi người dùng.");
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Error($"Lỗi xuất video FFmpeg: {outputPath}", ex);
                return (false, $"Lỗi xuất video: {ex.Message}");
            }
        }
    }
}
