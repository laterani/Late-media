using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    public class BufferCheckResult
    {
        public bool IsReady { get; set; }
        public TimeSpan CurrentTime { get; set; }
        public TimeSpan TargetSubtitleTime { get; set; }
        public TimeSpan TargetTtsTime { get; set; }
        public TimeSpan SubtitleBufferedUntil { get; set; }
        public TimeSpan TtsBufferedUntil { get; set; }
        public int PendingTranslations { get; set; }
        public int PendingTts { get; set; }
        public string StatusSummary { get; set; } = string.Empty;
    }

    public class PipelineProgress
    {
        public string Stage { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public double SubtitleProgressPercent { get; set; }
        public double TtsProgressPercent { get; set; }
        public int CurrentBatch { get; set; }
        public int TotalBatches { get; set; }
        public bool IsBufferSatisfied { get; set; }
    }

    /// <summary>
    /// Dịch vụ điều phối tự động: Gom lô dịch AI -> Tự ghép vào TTS -> Quản lý bộ đệm và luồng cuốn chiếu.
    /// Đảm bảo không dịch lại câu đã có, không tạo lại TTS đã có, và chống vượt giới hạn RPM.
    /// </summary>
    public class DubbingPipelineService
    {
        private readonly ITranslationProvider _translationProvider;
        private readonly ITtsEngine _ttsEngine;
        private readonly TranslationService _translationService;
        private readonly TtsBatchService _ttsBatchService;

        public DubbingPipelineService(
            ITranslationProvider? translationProvider = null,
            ITtsEngine? ttsEngine = null)
        {
            _translationProvider = translationProvider ?? new OpenAICompatibleProvider();
            _ttsEngine = ttsEngine ?? new PiperTtsEngine();
            _translationService = new TranslationService(_translationProvider);
            _ttsBatchService = new TtsBatchService(_ttsEngine);
        }

        /// <summary>
        /// Kiểm tra xem tại vị trí currentTime, phụ đề đã được dịch đủ 5 phút và TTS đã có đủ 2 phút hay chưa.
        /// </summary>
        public BufferCheckResult CheckBufferStatus(
            string? videoPath,
            SubtitleTrack track,
            TimeSpan currentTime,
            AppSettings settings,
            TimeSpan? customSubWindow = null,
            TimeSpan? customTtsWindow = null)
        {
            var result = new BufferCheckResult
            {
                CurrentTime = currentTime
            };

            if (track == null || track.Count == 0)
            {
                result.IsReady = true;
                result.StatusSummary = "Không có phụ đề.";
                return result;
            }

            TimeSpan subWindow = customSubWindow ?? TimeSpan.FromMinutes(settings.PreBufferSubtitleMinutes > 0 ? settings.PreBufferSubtitleMinutes : 5);
            TimeSpan ttsWindow = customTtsWindow ?? TimeSpan.FromMinutes(settings.PreBufferTtsMinutes > 0 ? settings.PreBufferTtsMinutes : 2);

            TimeSpan lastEndTime = track.Items.Last().EndTime;
            result.TargetSubtitleTime = TimeSpan.FromTicks(Math.Min(lastEndTime.Ticks, currentTime.Ticks + subWindow.Ticks));
            result.TargetTtsTime = TimeSpan.FromTicks(Math.Min(lastEndTime.Ticks, currentTime.Ticks + ttsWindow.Ticks));

            string audioDir = string.Empty;
            if (!string.IsNullOrEmpty(videoPath))
            {
                string projectDir = ProjectManager.GetProjectDirectory(videoPath, settings.CustomCacheDirectory);
                audioDir = ProjectManager.GetAudioDirectory(projectDir);
            }

            // Kiểm tra các câu trong cửa sổ phụ đề [currentTime, TargetSubtitleTime]
            var subItems = track.Items
                .Where(i => i.EndTime >= currentTime && i.StartTime <= result.TargetSubtitleTime)
                .ToList();

            var untranslated = subItems
                .Where(i => string.IsNullOrWhiteSpace(i.TranslatedText))
                .ToList();
            result.PendingTranslations = untranslated.Count;

            // Tính thời điểm phụ đề đã dịch liên tục xa nhất
            TimeSpan subBufferedUntil = currentTime;
            foreach (var item in track.Items.Where(i => i.EndTime >= currentTime))
            {
                if (string.IsNullOrWhiteSpace(item.TranslatedText))
                {
                    break;
                }
                subBufferedUntil = item.EndTime;
            }
            result.SubtitleBufferedUntil = subBufferedUntil;

            // Kiểm tra các câu trong cửa sổ TTS [currentTime, TargetTtsTime]
            var ttsItems = track.Items
                .Where(i => i.EndTime >= currentTime && i.StartTime <= result.TargetTtsTime)
                .ToList();

            int pendingTts = 0;
            foreach (var item in ttsItems)
            {
                if (IsAudioAvailable(item, audioDir, settings, track))
                {
                    item.AudioStatus = AudioSynthesisStatus.Completed;
                }
                else
                {
                    pendingTts++;
                }
            }
            result.PendingTts = pendingTts;

            // Tính thời điểm TTS đã tạo liên tục xa nhất
            TimeSpan ttsBufferedUntil = currentTime;
            foreach (var item in track.Items.Where(i => i.EndTime >= currentTime))
            {
                if (!IsAudioAvailable(item, audioDir, settings, track))
                {
                    break;
                }
                ttsBufferedUntil = item.EndTime;
            }
            result.TtsBufferedUntil = ttsBufferedUntil;

            // Đạt điều kiện sẵn sàng khi không còn câu nào chưa dịch trong 5 phút và chưa TTS trong 2 phút
            result.IsReady = (result.PendingTranslations == 0 && result.PendingTts == 0);

            result.StatusSummary = result.IsReady
                ? "Bộ đệm sẵn sàng để phát."
                : $"Cần dịch {result.PendingTranslations} câu (đến {result.TargetSubtitleTime:mm\\:ss}) và tạo TTS {result.PendingTts} câu (đến {result.TargetTtsTime:mm\\:ss}).";

            return result;
        }

        /// <summary>
        /// Chuẩn bị bộ đệm ban đầu: Dịch tối thiểu 5 phút và tạo TTS tối thiểu 2 phút trước khi cho phép video chạy.
        /// </summary>
        public async Task<bool> EnsureBufferAsync(
            string videoPath,
            SubtitleTrack track,
            TimeSpan currentTime,
            AppSettings settings,
            IProgress<PipelineProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (track == null || track.Count == 0) return true;

            var status = CheckBufferStatus(videoPath, track, currentTime, settings);
            if (status.IsReady)
            {
                progress?.Report(new PipelineProgress
                {
                    Stage = "Sẵn sàng",
                    Message = "Bộ đệm đã sẵn sàng.",
                    IsBufferSatisfied = true,
                    SubtitleProgressPercent = 100,
                    TtsProgressPercent = 100
                });
                return true;
            }

            string projectDir = ProjectManager.GetProjectDirectory(videoPath, settings.CustomCacheDirectory);
            string audioDir = ProjectManager.GetAudioDirectory(projectDir);

            // 1. Lấy danh sách các câu cần dịch trong khoảng [currentTime, TargetSubtitleTime]
            var itemsToTranslate = track.Items
                .Where(i => i.EndTime >= currentTime && i.StartTime <= status.TargetSubtitleTime && string.IsNullOrWhiteSpace(i.TranslatedText))
                .ToList();

            int batchSize = Math.Max(5, Math.Min(30, settings.BatchSize));
            var batches = new List<List<SubtitleItem>>();
            for (int i = 0; i < itemsToTranslate.Count; i += batchSize)
            {
                batches.Add(itemsToTranslate.Skip(i).Take(batchSize).ToList());
            }

            int currentBatch = 0;
            foreach (var batch in batches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                currentBatch++;

                progress?.Report(new PipelineProgress
                {
                    Stage = "Dịch phụ đề",
                    Message = $"Đang dịch lô {currentBatch}/{batches.Count} ({batch.Count} câu)...",
                    CurrentBatch = currentBatch,
                    TotalBatches = batches.Count,
                    SubtitleProgressPercent = (double)(currentBatch - 1) / Math.Max(1, batches.Count) * 100,
                    IsBufferSatisfied = false
                });

                // Dịch lô này
                await TranslateSingleBatchAsync(track, batch, settings, cancellationToken);

                // Sau đó TỰ GHÉP VÀO TTS: Lập tức chuyển các câu vừa dịch sang tạo âm thanh TTS
                // Chỉ tạo cho các câu ĐÃ CÓ BẢN DỊCH tiếng Việt thành công
                var ttsEligible = batch.Where(i => i.StartTime <= status.TargetTtsTime && !string.IsNullOrWhiteSpace(i.TranslatedText)).ToList();
                if (ttsEligible.Count > 0)
                {
                    progress?.Report(new PipelineProgress
                    {
                        Stage = "Tạo thuyết minh",
                        Message = $"Tự động tạo thuyết minh {ttsEligible.Count} câu vừa dịch...",
                        CurrentBatch = currentBatch,
                        TotalBatches = batches.Count,
                        IsBufferSatisfied = false
                    });

                    await GenerateTtsForItemsAsync(audioDir, ttsEligible, settings, cancellationToken, track);
                }

                // Kiểm tra lại trạng thái bộ đệm
                var recheck = CheckBufferStatus(videoPath, track, currentTime, settings);
                if (recheck.IsReady)
                {
                    // Lưu trạng thái cache dự án
                    ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);

                    progress?.Report(new PipelineProgress
                    {
                        Stage = "Sẵn sàng",
                        Message = $"Đã đệm đủ 5 phút dịch và 2 phút thuyết minh! Bắt đầu phát...",
                        IsBufferSatisfied = true,
                        SubtitleProgressPercent = 100,
                        TtsProgressPercent = 100
                    });
                    return true;
                }

                // Điều tiết tốc độ giữa các lô dịch để không vượt RPM rate limit
                if (currentBatch < batches.Count && settings.RequestDelayMs > 0)
                {
                    await Task.Delay(settings.RequestDelayMs, cancellationToken);
                }
            }

            // 2. Kiểm tra nếu vẫn còn câu chưa có bản dịch do lỗi/sót, thử dịch lại lần nữa
            var uncompletedTranslations = track.Items
                .Where(i => i.EndTime >= currentTime && i.StartTime <= status.TargetSubtitleTime && string.IsNullOrWhiteSpace(i.TranslatedText))
                .ToList();

            if (uncompletedTranslations.Count > 0)
            {
                progress?.Report(new PipelineProgress
                {
                    Stage = "Dịch lại câu sót",
                    Message = $"Đang dịch lại {uncompletedTranslations.Count} câu bị sót/lỗi...",
                    IsBufferSatisfied = false
                });

                await TranslateSingleBatchAsync(track, uncompletedTranslations, settings, cancellationToken);
            }

            // 3. Nếu đã dịch xong các câu nhưng vẫn còn câu chưa có TTS trong khoảng 2 phút -> tạo lại TTS
            var remainingTts = track.Items
                .Where(i => i.EndTime >= currentTime && i.StartTime <= status.TargetTtsTime && 
                            !string.IsNullOrWhiteSpace(i.TranslatedText) && 
                            !IsAudioAvailable(i, audioDir, settings, track))
                .ToList();

            if (remainingTts.Count > 0)
            {
                progress?.Report(new PipelineProgress
                {
                    Stage = "Hoàn tất thuyết minh",
                    Message = $"Đang hoàn tất thuyết minh {remainingTts.Count} câu cho 2 phút đầu...",
                    IsBufferSatisfied = false
                });

                await GenerateTtsForItemsAsync(audioDir, remainingTts, settings, cancellationToken, track);
            }

            // Lưu trạng thái cache dự án
            ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);

            var finalCheck = CheckBufferStatus(videoPath, track, currentTime, settings);
            progress?.Report(new PipelineProgress
            {
                Stage = "Sẵn sàng",
                Message = "Bộ đệm ban đầu đã hoàn tất, video bắt đầu phát!",
                IsBufferSatisfied = true,
                SubtitleProgressPercent = 100,
                TtsProgressPercent = 100
            });

            return true;
        }

        /// <summary>
        /// Thực hiện 1 bước cuốn chiếu (Streaming Step) trong lúc video đang phát:
        /// Tiếp tục dịch trước 6-8 phút và tạo TTS trước 3-4 phút mà không làm quá tải CPU hay API.
        /// </summary>
        public async Task<bool> RunRollingBufferStepAsync(
            string videoPath,
            SubtitleTrack track,
            TimeSpan currentTime,
            AppSettings settings,
            IProgress<PipelineProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(videoPath) || track == null || track.Count == 0)
                return false;

            string projectDir = ProjectManager.GetProjectDirectory(videoPath, settings.CustomCacheDirectory);
            string audioDir = ProjectManager.GetAudioDirectory(projectDir);

            // Cửa sổ mục tiêu duy trì: Dịch trước 7 phút, TTS trước 3.5 phút
            TimeSpan forwardSubWindow = TimeSpan.FromMinutes(7);
            TimeSpan forwardTtsWindow = TimeSpan.FromMinutes(3.5);

            TimeSpan targetSubTime = currentTime + forwardSubWindow;
            TimeSpan targetTtsTime = currentTime + forwardTtsWindow;

            // 1. Tìm các câu chưa dịch trong cửa sổ 7 phút
            var pendingTranslate = track.Items
                .Where(i => i.EndTime >= currentTime && i.StartTime <= targetSubTime && string.IsNullOrWhiteSpace(i.TranslatedText))
                .Take(Math.Max(5, Math.Min(20, settings.BatchSize)))
                .ToList();

            if (pendingTranslate.Count > 0)
            {
                // Dịch 1 lô
                progress?.Report(new PipelineProgress
                {
                    Stage = "Cuốn chiếu",
                    Message = $"Đang dịch cuốn chiếu {pendingTranslate.Count} câu phía trước...",
                    IsBufferSatisfied = true
                });

                await TranslateSingleBatchAsync(track, pendingTranslate, settings, cancellationToken);

                // Tự ghép vào TTS cho những câu đã dịch trong khoảng TTS
                var ttsEligible = pendingTranslate.Where(i => i.StartTime <= targetTtsTime).ToList();
                if (ttsEligible.Count > 0)
                {
                    await GenerateTtsForItemsAsync(audioDir, ttsEligible, settings, cancellationToken, track);
                }

                // Lưu trạng thái
                ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);

                // Nghỉ điều tiết tốc độ để an toàn RPM
                if (settings.RequestDelayMs > 0)
                {
                    await Task.Delay(settings.RequestDelayMs, cancellationToken);
                }

                return true;
            }

            // 2. Nếu đã dịch đủ, tìm các câu đã có bản dịch nhưng chưa có TTS trong cửa sổ 3.5 phút
            var pendingTts = track.Items
                .Where(i => i.EndTime >= currentTime && i.StartTime <= targetTtsTime && 
                            !string.IsNullOrWhiteSpace(i.TranslatedText) && 
                            !IsAudioAvailable(i, audioDir, settings, track))
                .Take(5) // Mỗi bước chỉ làm tối đa 5 câu để không chiếm CPU
                .ToList();

            if (pendingTts.Count > 0)
            {
                progress?.Report(new PipelineProgress
                {
                    Stage = "Cuốn chiếu TTS",
                    Message = $"Đang tạo cuốn chiếu giọng đọc cho {pendingTts.Count} câu...",
                    IsBufferSatisfied = true
                });

                await GenerateTtsForItemsAsync(audioDir, pendingTts, settings, cancellationToken, track);
                ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Thực hiện 1 bước tự động dịch và tạo giọng đọc thuyết minh (TTS) ngầm lần lượt:
        /// - Ưu tiên các câu tại vị trí đang phát (currentTime) trở đi, sau đó đến các câu trước đó.
        /// - Dịch theo từng lô nhỏ (2-5 câu) rồi ngay lập tức tạo TTS cho các câu đó để sẵn sàng phát.
        /// - Tự động bỏ qua các câu đã có sẵn bản dịch hoặc audio, không lặp lại tốn tài nguyên.
        /// </summary>
        public async Task<bool> RunSequentialBackgroundStepAsync(
            string videoPath,
            SubtitleTrack track,
            TimeSpan currentTime,
            AppSettings settings,
            IProgress<PipelineProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(videoPath) || track == null || track.Count == 0)
                return false;

            string projectDir = ProjectManager.GetProjectDirectory(videoPath, settings.CustomCacheDirectory);
            string audioDir = ProjectManager.GetAudioDirectory(projectDir);

            // Sắp xếp ưu tiên: Các câu từ currentTime trở đi, tiếp theo là các câu trước currentTime
            var priorityItems = track.Items
                .Where(i => i.EndTime >= currentTime)
                .Concat(track.Items.Where(i => i.EndTime < currentTime))
                .ToList();

            // 1. Kiểm tra xem có câu nào cần dịch không (chỉ dịch khi có API key)
            if (!string.IsNullOrWhiteSpace(settings.ApiKey))
            {
                int batchSize = Math.Max(2, Math.Min(5, settings.BatchSize));
                var pendingTranslate = priorityItems
                    .Where(i => string.IsNullOrWhiteSpace(i.TranslatedText))
                    .Take(batchSize)
                    .ToList();

                if (pendingTranslate.Count > 0)
                {
                    int translatedSoFar = track.Items.Count(i => !string.IsNullOrWhiteSpace(i.TranslatedText));
                    progress?.Report(new PipelineProgress
                    {
                        Stage = "Dịch tự động ngầm",
                        Message = $"Đang dịch ngầm #{pendingTranslate.First().Index} - #{pendingTranslate.Last().Index} ({translatedSoFar}/{track.Count} câu)...",
                        CurrentBatch = pendingTranslate.First().Index,
                        TotalBatches = track.Count,
                        SubtitleProgressPercent = (double)translatedSoFar / track.Count * 100,
                        IsBufferSatisfied = true
                    });

                    // Dịch lô này
                    await TranslateSingleBatchAsync(track, pendingTranslate, settings, cancellationToken);

                    // Ngay lập tức tạo giọng đọc TTS cho các câu vừa dịch thành công
                    var newlyTranslated = pendingTranslate.Where(i => !string.IsNullOrWhiteSpace(i.TranslatedText)).ToList();
                    if (newlyTranslated.Count > 0)
                    {
                        await GenerateTtsForItemsAsync(audioDir, newlyTranslated, settings, cancellationToken, track);
                    }

                    // Lưu trạng thái dự án
                    ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);

                    int ttsDone = track.Items.Count(i => i.AudioStatus == AudioSynthesisStatus.Completed);
                    int subDone = track.Items.Count(i => !string.IsNullOrWhiteSpace(i.TranslatedText));
                    progress?.Report(new PipelineProgress
                    {
                        Stage = "Đang xử lý ngầm",
                        Message = $"Đang chạy ngầm: {subDone}/{track.Count} câu dịch, {ttsDone}/{track.Count} câu thuyết minh",
                        SubtitleProgressPercent = (double)subDone / track.Count * 100,
                        TtsProgressPercent = (double)ttsDone / track.Count * 100,
                        IsBufferSatisfied = true
                    });

                    return true;
                }
            }

            // 2. Kiểm tra các câu đã có bản dịch (hoặc tiếng Việt sẵn) nhưng chưa tạo TTS (bỏ qua câu bị lỗi để tránh lặp vô tận)
            var pendingTts = priorityItems
                .Where(i => !string.IsNullOrWhiteSpace(i.GetVietnameseDubbingText(settings.SourceLanguage)) &&
                            i.AudioStatus != AudioSynthesisStatus.Failed &&
                            !IsAudioAvailable(i, audioDir, settings, track))
                .Take(3)
                .ToList();

            if (pendingTts.Count > 0)
            {
                int ttsSoFar = track.Items.Count(i => i.AudioStatus == AudioSynthesisStatus.Completed);
                progress?.Report(new PipelineProgress
                {
                    Stage = "Tạo TTS ngầm",
                    Message = $"Đang tạo giọng đọc ngầm câu #{pendingTts.First().Index} ({ttsSoFar}/{track.Count})...",
                    CurrentBatch = pendingTts.First().Index,
                    TotalBatches = track.Count,
                    TtsProgressPercent = (double)ttsSoFar / track.Count * 100,
                    IsBufferSatisfied = true
                });

                await GenerateTtsForItemsAsync(audioDir, pendingTts, settings, cancellationToken, track);
                ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);

                int ttsDone = track.Items.Count(i => i.AudioStatus == AudioSynthesisStatus.Completed);
                int subDone = track.Items.Count(i => !string.IsNullOrWhiteSpace(i.TranslatedText));
                progress?.Report(new PipelineProgress
                {
                    Stage = "Đang xử lý ngầm",
                    Message = $"Đang chạy ngầm: {subDone}/{track.Count} câu dịch, {ttsDone}/{track.Count} câu thuyết minh",
                    SubtitleProgressPercent = (double)subDone / track.Count * 100,
                    TtsProgressPercent = (double)ttsDone / track.Count * 100,
                    IsBufferSatisfied = true
                });

                return true;
            }

            // 3. Toàn bộ các câu đã hoàn thành
            int totalSubs = track.Count;
            int doneSubs = track.Items.Count(i => !string.IsNullOrWhiteSpace(i.TranslatedText));
            int doneTts = track.Items.Count(i => i.AudioStatus == AudioSynthesisStatus.Completed);

            if (doneSubs >= totalSubs && doneTts >= totalSubs)
            {
                progress?.Report(new PipelineProgress
                {
                    Stage = "Hoàn tất",
                    Message = $"Đã hoàn thành toàn bộ {totalSubs}/{totalSubs} câu thuyết minh!",
                    SubtitleProgressPercent = 100,
                    TtsProgressPercent = 100,
                    IsBufferSatisfied = true
                });
            }

            return false;
        }

        /// <summary>
        /// Dịch toàn bộ track hoặc các câu chưa có theo cơ chế gom lô và tự động ghép TTS từng lô.
        /// </summary>
        public async Task<int> TranslateAndSynthesizeAllAsync(
            string videoPath,
            SubtitleTrack track,
            AppSettings settings,
            bool forceAll = false,
            IProgress<PipelineProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(videoPath) || track == null || track.Count == 0)
                return 0;

            string projectDir = ProjectManager.GetProjectDirectory(videoPath, settings.CustomCacheDirectory);
            string audioDir = ProjectManager.GetAudioDirectory(projectDir);

            var itemsToTranslate = forceAll
                ? track.Items.ToList()
                : track.Items.Where(i => string.IsNullOrWhiteSpace(i.TranslatedText)).ToList();

            int totalItems = itemsToTranslate.Count;
            if (totalItems == 0)
            {
                progress?.Report(new PipelineProgress
                {
                    Stage = "Hoàn tất",
                    Message = "Tất cả các câu đã có bản dịch tiếng Việt.",
                    IsBufferSatisfied = true,
                    SubtitleProgressPercent = 100,
                    TtsProgressPercent = 100
                });
                return 0;
            }

            int batchSize = Math.Max(5, Math.Min(30, settings.BatchSize));
            var batches = new List<List<SubtitleItem>>();
            for (int i = 0; i < totalItems; i += batchSize)
            {
                batches.Add(itemsToTranslate.Skip(i).Take(batchSize).ToList());
            }

            int completed = 0;
            int currentBatch = 0;

            foreach (var batch in batches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                currentBatch++;

                progress?.Report(new PipelineProgress
                {
                    Stage = "Dịch & Ghép TTS",
                    Message = $"Đang dịch lô {currentBatch}/{batches.Count} ({batch.Count} câu)...",
                    CurrentBatch = currentBatch,
                    TotalBatches = batches.Count,
                    SubtitleProgressPercent = (double)completed / totalItems * 100,
                    IsBufferSatisfied = false
                });

                // Dịch lô
                await TranslateSingleBatchAsync(track, batch, settings, cancellationToken);
                completed += batch.Count;

                // Tự động ghép ngay vào TTS cho lô vừa dịch
                progress?.Report(new PipelineProgress
                {
                    Stage = "Dịch & Ghép TTS",
                    Message = $"Tự ghép tạo thuyết minh cho lô {currentBatch}/{batches.Count}...",
                    CurrentBatch = currentBatch,
                    TotalBatches = batches.Count,
                    SubtitleProgressPercent = (double)completed / totalItems * 100,
                    IsBufferSatisfied = false
                });

                await GenerateTtsForItemsAsync(audioDir, batch, settings, cancellationToken, track);

                // Lưu lại tiến độ dự án
                ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);

                // Điều tiết tốc độ giữa các lô để chống Rate Limit RPM
                if (currentBatch < batches.Count && settings.RequestDelayMs > 0)
                {
                    await Task.Delay(settings.RequestDelayMs, cancellationToken);
                }
            }

            progress?.Report(new PipelineProgress
            {
                Stage = "Hoàn tất",
                Message = $"Đã hoàn tất dịch và ghép thuyết minh cho {completed} câu!",
                IsBufferSatisfied = true,
                SubtitleProgressPercent = 100,
                TtsProgressPercent = 100
            });

            return completed;
        }

        private async Task TranslateSingleBatchAsync(
            SubtitleTrack track,
            List<SubtitleItem> batch,
            AppSettings settings,
            CancellationToken cancellationToken)
        {
            if (batch.Count == 0) return;

            // Chỗ nào đã có sẵn dịch rồi thì BỎ QUA để tránh lặp lại làm tốn tài nguyên và thời gian
            var needTranslate = batch.Where(i => string.IsNullOrWhiteSpace(i.TranslatedText)).ToList();
            if (needTranslate.Count == 0) return;

            int firstId = needTranslate.First().Index;
            int lastId = needTranslate.Last().Index;

            var preceding = track.Items
                .Where(i => i.Index < firstId)
                .TakeLast(2)
                .Select(i => $"{i.Index}: {i.OriginalText}")
                .ToList();
            string? precedingContext = preceding.Count > 0 ? string.Join("\n", preceding) : null;

            var following = track.Items
                .Where(i => i.Index > lastId)
                .Take(2)
                .Select(i => $"{i.Index}: {i.OriginalText}")
                .ToList();
            string? followingContext = following.Count > 0 ? string.Join("\n", following) : null;

            if (!OfflineModeService.CanCallTranslationApi(settings, out string offlineReason))
            {
                SafeDiagnosticLogger.Log(LogSeverity.Warning, $"[Offline Mode] Bỏ qua gọi API dịch: {offlineReason}");
                throw new InvalidOperationException(offlineReason);
            }

            Dictionary<int, string> translatedDict;
            if (_translationProvider is OpenAICompatibleProvider oaiProvider)
            {
                translatedDict = await oaiProvider.TranslateBatchAdvancedAsync(
                    settings.BaseUrl,
                    settings.ApiKey,
                    settings.SelectedModel,
                    settings.SourceLanguage,
                    needTranslate,
                    precedingContext,
                    followingContext,
                    settings.PromptTemplate,
                    settings.GlossaryTerms,
                    preserveProperNouns: settings.PreserveProperNouns,
                    cancellationToken: cancellationToken);
            }
            else
            {
                translatedDict = await _translationProvider.TranslateBatchAsync(
                    settings.BaseUrl,
                    settings.ApiKey,
                    settings.SelectedModel,
                    settings.SourceLanguage,
                    needTranslate,
                    precedingContext,
                    followingContext,
                    cancellationToken);
            }

            foreach (var item in needTranslate)
            {
                if (translatedDict.TryGetValue(item.Index, out var text) && !string.IsNullOrWhiteSpace(text))
                {
                    item.TranslatedText = text;
                }
            }

            // KIỂM TRA & DỊCH LẠI: Nếu vẫn còn câu bị thiếu hoặc lỗi trong lô, thử dịch lại riêng cho các câu đó
            var stillMissing = needTranslate.Where(i => string.IsNullOrWhiteSpace(i.TranslatedText)).ToList();
            if (stillMissing.Count > 0)
            {
                for (int retry = 1; retry <= 2 && stillMissing.Count > 0; retry++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await Task.Delay(1200, cancellationToken);

                    Dictionary<int, string> retryDict;
                    if (_translationProvider is OpenAICompatibleProvider oaiProviderRetry)
                    {
                        retryDict = await oaiProviderRetry.TranslateBatchAdvancedAsync(
                            settings.BaseUrl,
                            settings.ApiKey,
                            settings.SelectedModel,
                            settings.SourceLanguage,
                            stillMissing,
                            precedingContext,
                            followingContext,
                            settings.PromptTemplate,
                            settings.GlossaryTerms,
                            preserveProperNouns: settings.PreserveProperNouns,
                            cancellationToken: cancellationToken);
                    }
                    else
                    {
                        retryDict = await _translationProvider.TranslateBatchAsync(
                            settings.BaseUrl,
                            settings.ApiKey,
                            settings.SelectedModel,
                            settings.SourceLanguage,
                            stillMissing,
                            precedingContext,
                            followingContext,
                            cancellationToken);
                    }

                    foreach (var item in stillMissing)
                    {
                        if (retryDict.TryGetValue(item.Index, out var text) && !string.IsNullOrWhiteSpace(text))
                        {
                            item.TranslatedText = text;
                        }
                    }

                    stillMissing = needTranslate.Where(i => string.IsNullOrWhiteSpace(i.TranslatedText)).ToList();
                }
            }
        }

        private async Task GenerateTtsForItemsAsync(
            string audioDir,
            IEnumerable<SubtitleItem> items,
            AppSettings settings,
            CancellationToken cancellationToken,
            SubtitleTrack? track = null)
        {
            var itemsList = items.ToList();
            for (int i = 0; i < itemsList.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = itemsList[i];

                // Chỉ tạo thuyết minh tiếng Việt khi câu ĐÃ CÓ BẢN DỊCH tiếng Việt (hoặc ngôn ngữ gốc là Tiếng Việt)
                string? text = item.GetVietnameseDubbingText(settings.SourceLanguage);
                if (string.IsNullOrWhiteSpace(text)) continue;

                var nextItem = track?.GetNextItem(item) ??
                    (i + 1 < itemsList.Count && itemsList[i + 1].StartTime > item.StartTime ? itemsList[i + 1] : null);

                double targetRate = TtsBatchService.GetTargetSpeechRate(item, nextItem, text, settings);
                string hash = PiperTtsEngine.ComputeAudioHash(text, settings.SelectedVoice, targetRate);
                string outputFile = Path.Combine(audioDir, $"{item.Index}_{hash}.wav");

                // Câu nào đã có sẵn file audio hợp lệ trên đĩa thì BỎ QUA HOÀN TOÀN, không tạo lại
                if (File.Exists(outputFile) && new FileInfo(outputFile).Length > 0)
                {
                    item.AudioFilePath = outputFile;
                    item.AudioStatus = AudioSynthesisStatus.Completed;
                    continue;
                }

                // Thử tìm file cũ xem có vừa slot không
                if (settings.AutoFitSpeechRate)
                {
                    string baseHash = PiperTtsEngine.ComputeAudioHash(text, settings.SelectedVoice, settings.SpeechRate);
                    string baseFile = Path.Combine(audioDir, $"{item.Index}_{baseHash}.wav");
                    if (File.Exists(baseFile) && new FileInfo(baseFile).Length > 0)
                    {
                        var duration = WavAudioHelper.GetWavDuration(baseFile);
                        var slot = WavAudioHelper.GetAvailableSlot(item, nextItem);
                        if (duration > TimeSpan.Zero && duration <= slot + TimeSpan.FromMilliseconds(200))
                        {
                            item.AudioFilePath = baseFile;
                            item.AudioStatus = AudioSynthesisStatus.Completed;
                            continue;
                        }
                    }
                }

                // Chỗ bị lỗi hoặc chưa có sẵn -> TẠO LẠI (TTS lại)
                item.AudioStatus = AudioSynthesisStatus.Processing;
                bool success = false;

                try
                {
                    // Thử tạo với cơ chế retry (tối đa 2 lần)
                    for (int attempt = 1; attempt <= 2 && !success; attempt++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            // Xóa file rỗng hoặc lỗi cũ nếu có
                            if (File.Exists(outputFile) && new FileInfo(outputFile).Length == 0)
                            {
                                try { File.Delete(outputFile); }
                                catch (Exception ex) { SafeDiagnosticLogger.Debug($"Lỗi dọn tệp rỗng cũ: {outputFile}", ex); }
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
                                            catch (Exception ex)
                                            {
                                                SafeDiagnosticLogger.Debug($"Không thể tinh chỉnh tốc độ TTS refined: {ex.Message}");
                                            }
                                        }
                                    }
                                }

                                item.AudioFilePath = outputFile;
                                item.AudioStatus = AudioSynthesisStatus.Completed;
                                success = true;
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            SafeDiagnosticLogger.Warning($"Tạo TTS lần {attempt} cho câu #{item.Index} thất bại: {ex.Message}");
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
                            try { File.Delete(outputFile); }
                            catch (Exception ex) { SafeDiagnosticLogger.Debug($"Lỗi xóa tệp lỗi: {outputFile}", ex); }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    item.AudioStatus = AudioSynthesisStatus.Cancelled;
                    for (int k = i + 1; k < itemsList.Count; k++)
                    {
                        if (itemsList[k].AudioStatus == AudioSynthesisStatus.Processing ||
                            itemsList[k].AudioStatus == AudioSynthesisStatus.Pending)
                        {
                            itemsList[k].AudioStatus = AudioSynthesisStatus.Cancelled;
                        }
                    }
                    throw;
                }
            }
        }

        /// <summary>
        /// Thử lại tạo giọng đọc thuyết minh cho tất cả các câu bị lỗi (Failed) hoặc bị hủy (Cancelled).
        /// </summary>
        public async Task<int> RetryFailedTtsAsync(
            string videoPath,
            SubtitleTrack track,
            AppSettings settings,
            IProgress<PipelineProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(videoPath) || track == null || track.Count == 0)
                return 0;

            var failedItems = track.Items
                .Where(i => i.AudioStatus == AudioSynthesisStatus.Failed || i.AudioStatus == AudioSynthesisStatus.Cancelled)
                .ToList();

            if (failedItems.Count == 0) return 0;

            string projectDir = ProjectManager.GetProjectDirectory(videoPath, settings.CustomCacheDirectory);
            string audioDir = ProjectManager.GetAudioDirectory(projectDir);

            progress?.Report(new PipelineProgress
            {
                Stage = "Thử lại lỗi",
                Message = $"Đang thử lại giọng đọc cho {failedItems.Count} câu bị lỗi...",
                IsBufferSatisfied = false
            });

            foreach (var item in failedItems)
            {
                item.AudioStatus = AudioSynthesisStatus.Pending;
            }

            await GenerateTtsForItemsAsync(audioDir, failedItems, settings, cancellationToken, track);
            ProjectManager.SaveProjectState(videoPath, track, settings.CustomCacheDirectory, settings);

            int recovered = failedItems.Count(i => i.AudioStatus == AudioSynthesisStatus.Completed);
            progress?.Report(new PipelineProgress
            {
                Stage = "Hoàn tất thử lại",
                Message = $"Đã khôi phục {recovered}/{failedItems.Count} câu thuyết minh.",
                IsBufferSatisfied = true
            });

            return recovered;
        }

        private static bool IsAudioAvailable(SubtitleItem item, string audioDir, AppSettings settings, SubtitleTrack? track = null)
        {
            if (!string.IsNullOrEmpty(item.AudioFilePath) && File.Exists(item.AudioFilePath) && new FileInfo(item.AudioFilePath).Length > 0)
            {
                return true;
            }

            if (string.IsNullOrEmpty(audioDir)) return false;

            // Xác định text tiếng Việt để kiểm tra file hash
            string? text = item.GetVietnameseDubbingText(settings.SourceLanguage);
            if (string.IsNullOrWhiteSpace(text)) return false;

            var nextItem = track?.GetNextItem(item);
            double targetRate = TtsBatchService.GetTargetSpeechRate(item, nextItem, text, settings);
            string hash = PiperTtsEngine.ComputeAudioHash(text, settings.SelectedVoice, targetRate);
            string expectedFile = Path.Combine(audioDir, $"{item.Index}_{hash}.wav");

            if (File.Exists(expectedFile) && new FileInfo(expectedFile).Length > 0)
            {
                item.AudioFilePath = expectedFile;
                item.AudioStatus = AudioSynthesisStatus.Completed;
                return true;
            }

            // Fallback: Nếu đã có file âm thanh tạo với tốc độ cơ sở
            string baseHash = PiperTtsEngine.ComputeAudioHash(text, settings.SelectedVoice, settings.SpeechRate);
            string baseFile = Path.Combine(audioDir, $"{item.Index}_{baseHash}.wav");
            if (File.Exists(baseFile) && new FileInfo(baseFile).Length > 0)
            {
                item.AudioFilePath = baseFile;
                item.AudioStatus = AudioSynthesisStatus.Completed;
                return true;
            }

            return false;
        }
    }
}
