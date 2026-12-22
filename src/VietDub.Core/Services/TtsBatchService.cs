using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    public class TtsBatchService
    {
        private readonly ITtsEngine _ttsEngine;

        public TtsBatchService(ITtsEngine? ttsEngine = null)
        {
            _ttsEngine = ttsEngine ?? new PiperTtsEngine();
        }

        /// <summary>
        /// Tính toán tốc độ đọc mục tiêu cho một câu phụ đề dựa trên cài đặt và độ dài slot phụ đề.
        /// </summary>
        public static double GetTargetSpeechRate(
            SubtitleItem item,
            SubtitleItem? nextItem,
            string text,
            AppSettings settings)
        {
            if (!settings.AutoFitSpeechRate)
            {
                return settings.SpeechRate;
            }

            TimeSpan slot = WavAudioHelper.GetAvailableSlot(item, nextItem);
            return WavAudioHelper.CalculateSmartSpeechRate(
                text,
                slot,
                settings.SpeechRate,
                settings.MaxAutoSpeechRate);
        }

        public async Task<int> GenerateAudioForTrackAsync(
            string videoPath,
            SubtitleTrack track,
            AppSettings settings,
            bool forceRegenerateAll = false,
            IProgress<TtsProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(videoPath) || track == null || track.Count == 0)
                return 0;

            string projectDir = ProjectManager.GetProjectDirectory(videoPath, settings.CustomCacheDirectory);
            string audioDir = ProjectManager.GetAudioDirectory(projectDir);

            var itemsToGenerate = new List<SubtitleItem>();
            foreach (var item in track.Items)
            {
                // Chỉ tạo thuyết minh tiếng Việt khi câu ĐÃ CÓ BẢN DỊCH tiếng Việt (hoặc ngôn ngữ gốc là Tiếng Việt)
                string? text = item.GetVietnameseDubbingText(settings.SourceLanguage);
                if (string.IsNullOrWhiteSpace(text)) continue;

                var nextItem = track.GetNextItem(item);
                double targetRate = GetTargetSpeechRate(item, nextItem, text, settings);
                string hash = PiperTtsEngine.ComputeAudioHash(text, settings.SelectedVoice, targetRate);
                string expectedFile = Path.Combine(audioDir, $"{item.Index}_{hash}.wav");

                bool canReuse = false;
                if (!forceRegenerateAll && File.Exists(expectedFile) && new FileInfo(expectedFile).Length > 0)
                {
                    canReuse = true;
                }
                else if (!forceRegenerateAll && settings.AutoFitSpeechRate)
                {
                    // Thử tìm file đã tạo với base rate xem có vừa slot không
                    string baseHash = PiperTtsEngine.ComputeAudioHash(text, settings.SelectedVoice, settings.SpeechRate);
                    string baseFile = Path.Combine(audioDir, $"{item.Index}_{baseHash}.wav");
                    if (File.Exists(baseFile) && new FileInfo(baseFile).Length > 0)
                    {
                        var duration = WavAudioHelper.GetWavDuration(baseFile);
                        var slot = WavAudioHelper.GetAvailableSlot(item, nextItem);
                        if (duration > TimeSpan.Zero && duration <= slot + TimeSpan.FromMilliseconds(200))
                        {
                            expectedFile = baseFile;
                            canReuse = true;
                        }
                    }
                }

                if (canReuse)
                {
                    item.AudioFilePath = expectedFile;
                    item.AudioStatus = AudioSynthesisStatus.Completed;
                }
                else
                {
                    item.AudioStatus = AudioSynthesisStatus.Pending;
                    itemsToGenerate.Add(item);
                }
            }

            int total = itemsToGenerate.Count;
            if (total == 0)
            {
                progress?.Report(new TtsProgress
                {
                    CompletedItems = track.Count,
                    TotalItems = track.Count,
                    StatusMessage = "Tất cả các câu đã có file âm thanh thuyết minh khớp thời lượng."
                });
                return 0;
            }

            int completed = 0;
            for (int i = 0; i < itemsToGenerate.Count; i++)
            {
                var item = itemsToGenerate[i];
                if (cancellationToken.IsCancellationRequested)
                {
                    MarkRemainingAsCancelled(itemsToGenerate, i);
                    ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);
                    cancellationToken.ThrowIfCancellationRequested();
                }

                string? text = item.GetVietnameseDubbingText(settings.SourceLanguage);
                if (string.IsNullOrWhiteSpace(text)) continue;

                var nextItem = track.GetNextItem(item);
                double targetRate = GetTargetSpeechRate(item, nextItem, text, settings);
                string hash = PiperTtsEngine.ComputeAudioHash(text, settings.SelectedVoice, targetRate);
                string outputFile = Path.Combine(audioDir, $"{item.Index}_{hash}.wav");

                item.AudioStatus = AudioSynthesisStatus.Processing;
                progress?.Report(new TtsProgress
                {
                    CompletedItems = completed,
                    TotalItems = total,
                    CurrentItemIndex = item.Index,
                    StatusMessage = $"Đang tạo giọng nói câu {item.Index}/{track.Count} (Tốc độ {targetRate:0.00}x)..."
                });

                bool success = false;
                try
                {
                    for (int attempt = 1; attempt <= 2 && !success; attempt++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            if (File.Exists(outputFile) && new FileInfo(outputFile).Length == 0)
                            {
                                try { File.Delete(outputFile); } catch { }
                            }

                            await _ttsEngine.SynthesizeAsync(text, outputFile, settings.SelectedVoice, targetRate, cancellationToken);
                            if (File.Exists(outputFile) && new FileInfo(outputFile).Length > 0)
                            {
                                // Kiểm tra thời lượng thực tế của file WAV nếu bật AutoFit
                                if (settings.AutoFitSpeechRate)
                                {
                                    var actualDuration = WavAudioHelper.GetWavDuration(outputFile);
                                    TimeSpan availableSlot = WavAudioHelper.GetAvailableSlot(item, nextItem);
                                    double targetSeconds = Math.Max(0.6, availableSlot.TotalSeconds - 0.15);

                                    // Nếu file thực tế vẫn bị đọc quá chậm so với slot cho phép, tự động tinh chỉnh nhẹ lần 2
                                    double maxRefined = Math.Min(settings.MaxAutoSpeechRate, 1.30);
                                    if (actualDuration.TotalSeconds > targetSeconds + 0.30 && targetRate < maxRefined)
                                    {
                                        double rawRefined = targetRate * (actualDuration.TotalSeconds / targetSeconds);
                                        double smoothedRefined = targetRate + (rawRefined - targetRate) * 0.45;
                                        double refinedRate = Math.Clamp(
                                            Math.Round(smoothedRefined, 2),
                                            targetRate + 0.05,
                                            maxRefined);

                                        if (refinedRate > targetRate)
                                        {
                                            string refinedHash = PiperTtsEngine.ComputeAudioHash(text, settings.SelectedVoice, refinedRate);
                                            string refinedOutputFile = Path.Combine(audioDir, $"{item.Index}_{refinedHash}.wav");
                                            try
                                            {
                                                await _ttsEngine.SynthesizeAsync(text, refinedOutputFile, settings.SelectedVoice, refinedRate, cancellationToken);
                                                if (File.Exists(refinedOutputFile) && new FileInfo(refinedOutputFile).Length > 0)
                                                {
                                                    outputFile = refinedOutputFile;
                                                }
                                            }
                                            catch { }
                                        }
                                    }
                                }

                                item.AudioFilePath = outputFile;
                                item.AudioStatus = AudioSynthesisStatus.Completed;
                                success = true;
                                completed++;
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch
                        {
                            if (attempt < 2 && !cancellationToken.IsCancellationRequested)
                            {
                                await Task.Delay(500, cancellationToken);
                            }
                        }
                    }

                    if (!success)
                    {
                        item.AudioStatus = AudioSynthesisStatus.Failed;
                        if (File.Exists(outputFile) && new FileInfo(outputFile).Length == 0)
                        {
                            try { File.Delete(outputFile); } catch { }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    item.AudioStatus = AudioSynthesisStatus.Cancelled;
                    MarkRemainingAsCancelled(itemsToGenerate, i + 1);
                    ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);
                    throw;
                }

                progress?.Report(new TtsProgress
                {
                    CompletedItems = completed,
                    TotalItems = total,
                    CurrentItemIndex = item.Index,
                    StatusMessage = success
                        ? $"Đã tạo xong câu {item.Index}/{track.Count}."
                        : $"Tạo thất bại câu {item.Index}/{track.Count}."
                });
            }

            // Lưu trạng thái sau khi tạo xong
            ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);

            return completed;
        }

        /// <summary>
        /// Tạo giọng đọc cho một danh sách các câu cụ thể (ví dụ các câu trong cửa sổ đệm hoặc một lô vừa dịch xong).
        /// Tự động tính toán tốc độ đọc vừa khớp thời lượng phụ đề cho từng câu.
        /// </summary>
        public async Task<int> GenerateAudioForItemsAsync(
            string videoPath,
            IEnumerable<SubtitleItem> items,
            AppSettings settings,
            SubtitleTrack? track = null,
            bool forceRegenerateAll = false,
            IProgress<TtsProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var itemsList = items.ToList();
            if (string.IsNullOrEmpty(videoPath) || itemsList.Count == 0)
                return 0;

            string projectDir = ProjectManager.GetProjectDirectory(videoPath, settings.CustomCacheDirectory);
            string audioDir = ProjectManager.GetAudioDirectory(projectDir);

            var itemsToGenerate = new List<SubtitleItem>();
            for (int i = 0; i < itemsList.Count; i++)
            {
                var item = itemsList[i];
                string? text = item.GetVietnameseDubbingText(settings.SourceLanguage);
                if (string.IsNullOrWhiteSpace(text)) continue;

                var nextItem = track?.GetNextItem(item) ??
                    (i + 1 < itemsList.Count && itemsList[i + 1].StartTime > item.StartTime ? itemsList[i + 1] : null);

                double targetRate = GetTargetSpeechRate(item, nextItem, text, settings);
                string hash = PiperTtsEngine.ComputeAudioHash(text, settings.SelectedVoice, targetRate);
                string expectedFile = Path.Combine(audioDir, $"{item.Index}_{hash}.wav");

                bool canReuse = false;
                if (!forceRegenerateAll && File.Exists(expectedFile) && new FileInfo(expectedFile).Length > 0)
                {
                    canReuse = true;
                }
                else if (!forceRegenerateAll && settings.AutoFitSpeechRate)
                {
                    string baseHash = PiperTtsEngine.ComputeAudioHash(text, settings.SelectedVoice, settings.SpeechRate);
                    string baseFile = Path.Combine(audioDir, $"{item.Index}_{baseHash}.wav");
                    if (File.Exists(baseFile) && new FileInfo(baseFile).Length > 0)
                    {
                        var duration = WavAudioHelper.GetWavDuration(baseFile);
                        var slot = WavAudioHelper.GetAvailableSlot(item, nextItem);
                        if (duration > TimeSpan.Zero && duration <= slot + TimeSpan.FromMilliseconds(200))
                        {
                            expectedFile = baseFile;
                            canReuse = true;
                        }
                    }
                }

                if (canReuse)
                {
                    item.AudioFilePath = expectedFile;
                    item.AudioStatus = AudioSynthesisStatus.Completed;
                }
                else
                {
                    item.AudioStatus = AudioSynthesisStatus.Pending;
                    itemsToGenerate.Add(item);
                }
            }

            int total = itemsToGenerate.Count;
            if (total == 0) return 0;

            int completed = 0;
            for (int i = 0; i < itemsToGenerate.Count; i++)
            {
                var item = itemsToGenerate[i];
                if (cancellationToken.IsCancellationRequested)
                {
                    MarkRemainingAsCancelled(itemsToGenerate, i);
                    if (track != null)
                    {
                        ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                }

                string? text = item.GetVietnameseDubbingText(settings.SourceLanguage);
                if (string.IsNullOrWhiteSpace(text)) continue;

                var nextItem = track?.GetNextItem(item) ??
                    (i + 1 < itemsList.Count && itemsList[i + 1].StartTime > item.StartTime ? itemsList[i + 1] : null);

                double targetRate = GetTargetSpeechRate(item, nextItem, text, settings);
                string hash = PiperTtsEngine.ComputeAudioHash(text, settings.SelectedVoice, targetRate);
                string outputFile = Path.Combine(audioDir, $"{item.Index}_{hash}.wav");

                item.AudioStatus = AudioSynthesisStatus.Processing;
                progress?.Report(new TtsProgress
                {
                    CompletedItems = completed,
                    TotalItems = total,
                    CurrentItemIndex = item.Index,
                    StatusMessage = $"Đang tạo giọng nói câu #{item.Index} (Tốc độ {targetRate:0.00}x)..."
                });

                bool success = false;
                try
                {
                    for (int attempt = 1; attempt <= 2 && !success; attempt++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            if (File.Exists(outputFile) && new FileInfo(outputFile).Length == 0)
                            {
                                try { File.Delete(outputFile); } catch { }
                            }

                            await _ttsEngine.SynthesizeAsync(text, outputFile, settings.SelectedVoice, targetRate, cancellationToken);
                            if (File.Exists(outputFile) && new FileInfo(outputFile).Length > 0)
                            {
                                // Kiểm tra thời lượng thực tế của file WAV nếu bật AutoFit
                                if (settings.AutoFitSpeechRate)
                                {
                                    var actualDuration = WavAudioHelper.GetWavDuration(outputFile);
                                    TimeSpan availableSlot = WavAudioHelper.GetAvailableSlot(item, nextItem);
                                    double targetSeconds = Math.Max(0.6, availableSlot.TotalSeconds - 0.15);

                                    // Nếu file thực tế vẫn bị đọc quá chậm so với slot cho phép, tự động tinh chỉnh nhẹ lần 2
                                    double maxRefined = Math.Min(settings.MaxAutoSpeechRate, 1.30);
                                    if (actualDuration.TotalSeconds > targetSeconds + 0.30 && targetRate < maxRefined)
                                    {
                                        double rawRefined = targetRate * (actualDuration.TotalSeconds / targetSeconds);
                                        double smoothedRefined = targetRate + (rawRefined - targetRate) * 0.45;
                                        double refinedRate = Math.Clamp(
                                            Math.Round(smoothedRefined, 2),
                                            targetRate + 0.05,
                                            maxRefined);

                                        if (refinedRate > targetRate)
                                        {
                                            string refinedHash = PiperTtsEngine.ComputeAudioHash(text, settings.SelectedVoice, refinedRate);
                                            string refinedOutputFile = Path.Combine(audioDir, $"{item.Index}_{refinedHash}.wav");
                                            try
                                            {
                                                await _ttsEngine.SynthesizeAsync(text, refinedOutputFile, settings.SelectedVoice, refinedRate, cancellationToken);
                                                if (File.Exists(refinedOutputFile) && new FileInfo(refinedOutputFile).Length > 0)
                                                {
                                                    outputFile = refinedOutputFile;
                                                }
                                            }
                                            catch { }
                                        }
                                    }
                                }

                                item.AudioFilePath = outputFile;
                                item.AudioStatus = AudioSynthesisStatus.Completed;
                                success = true;
                                completed++;
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch
                        {
                            if (attempt < 2 && !cancellationToken.IsCancellationRequested)
                            {
                                await Task.Delay(500, cancellationToken);
                            }
                        }
                    }

                    if (!success)
                    {
                        item.AudioStatus = AudioSynthesisStatus.Failed;
                        if (File.Exists(outputFile) && new FileInfo(outputFile).Length == 0)
                        {
                            try { File.Delete(outputFile); } catch { }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    item.AudioStatus = AudioSynthesisStatus.Cancelled;
                    MarkRemainingAsCancelled(itemsToGenerate, i + 1);
                    if (track != null)
                    {
                        ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);
                    }
                    throw;
                }

                progress?.Report(new TtsProgress
                {
                    CompletedItems = completed,
                    TotalItems = total,
                    CurrentItemIndex = item.Index,
                    StatusMessage = success
                        ? $"Đã tạo xong câu #{item.Index}."
                        : $"Tạo thất bại câu #{item.Index}."
                });
            }

            return completed;
        }

        /// <summary>
        /// Thử lại tạo thuyết minh cho riêng các câu đang ở trạng thái lỗi (Failed) hoặc bị hủy (Cancelled).
        /// Hoàn toàn không tạo lại các câu đã hoàn tất (Completed).
        /// </summary>
        public async Task<int> RetryFailedItemsAsync(
            string videoPath,
            SubtitleTrack track,
            AppSettings settings,
            IProgress<TtsProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(videoPath) || track == null || track.Count == 0)
                return 0;

            var failedItems = track.Items
                .Where(i => i.AudioStatus == AudioSynthesisStatus.Failed || i.AudioStatus == AudioSynthesisStatus.Cancelled)
                .ToList();

            if (failedItems.Count == 0)
            {
                progress?.Report(new TtsProgress
                {
                    CompletedItems = track.Items.Count(i => i.AudioStatus == AudioSynthesisStatus.Completed),
                    TotalItems = track.Count,
                    StatusMessage = "Không có câu nào bị lỗi cần thử lại."
                });
                return 0;
            }

            foreach (var item in failedItems)
            {
                item.AudioStatus = AudioSynthesisStatus.Pending;
            }

            return await GenerateAudioForItemsAsync(
                videoPath,
                failedItems,
                settings,
                track,
                forceRegenerateAll: true,
                progress,
                cancellationToken);
        }

        /// <summary>
        /// Tạo hoặc thử lại giọng đọc thuyết minh cho riêng một câu phụ đề duy nhất.
        /// </summary>
        public async Task<bool> RetrySingleItemAsync(
            string videoPath,
            SubtitleItem item,
            SubtitleTrack track,
            AppSettings settings,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(videoPath) || item == null)
                return false;

            string? text = item.GetVietnameseDubbingText(settings.SourceLanguage);
            if (string.IsNullOrWhiteSpace(text))
                return false;

            string projectDir = ProjectManager.GetProjectDirectory(videoPath, settings.CustomCacheDirectory);
            string audioDir = ProjectManager.GetAudioDirectory(projectDir);

            var nextItem = track?.GetNextItem(item);
            double targetRate = GetTargetSpeechRate(item, nextItem, text, settings);
            string hash = PiperTtsEngine.ComputeAudioHash(text, settings.SelectedVoice, targetRate);
            string outputFile = Path.Combine(audioDir, $"{item.Index}_{hash}.wav");

            item.AudioStatus = AudioSynthesisStatus.Processing;

            try
            {
                if (File.Exists(outputFile))
                {
                    try { File.Delete(outputFile); } catch { }
                }

                await _ttsEngine.SynthesizeAsync(text, outputFile, settings.SelectedVoice, targetRate, cancellationToken);

                if (File.Exists(outputFile) && new FileInfo(outputFile).Length > 0)
                {
                    item.AudioFilePath = outputFile;
                    item.AudioStatus = AudioSynthesisStatus.Completed;
                    if (track != null)
                    {
                        ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);
                    }
                    return true;
                }
                else
                {
                    item.AudioStatus = AudioSynthesisStatus.Failed;
                    return false;
                }
            }
            catch (OperationCanceledException)
            {
                item.AudioStatus = AudioSynthesisStatus.Cancelled;
                throw;
            }
            catch
            {
                item.AudioStatus = AudioSynthesisStatus.Failed;
                return false;
            }
        }

        private static void MarkRemainingAsCancelled(List<SubtitleItem> items, int startIndex)
        {
            for (int k = startIndex; k < items.Count; k++)
            {
                if (items[k].AudioStatus == AudioSynthesisStatus.Processing ||
                    items[k].AudioStatus == AudioSynthesisStatus.Pending)
                {
                    items[k].AudioStatus = AudioSynthesisStatus.Cancelled;
                }
            }
        }
    }
}
