using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    public class TranslationService
    {
        private readonly ITranslationProvider _provider;

        public TranslationService(ITranslationProvider? provider = null)
        {
            _provider = provider ?? new OpenAICompatibleProvider();
        }

        public async Task<int> TranslateTrackAsync(
            SubtitleTrack track,
            AppSettings settings,
            bool forceTranslateAll = false,
            IProgress<TranslationProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            if (track == null || track.Count == 0) return 0;

            var itemsToTranslate = forceTranslateAll
                ? track.Items.ToList()
                : track.Items.Where(i => string.IsNullOrWhiteSpace(i.TranslatedText)).ToList();

            int totalItems = itemsToTranslate.Count;
            if (totalItems == 0)
            {
                progress?.Report(new TranslationProgress
                {
                    CompletedItems = 0,
                    TotalItems = 0,
                    StatusMessage = "Tất cả các câu đã được dịch."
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
            int currentBatchIndex = 0;

            foreach (var batch in batches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                currentBatchIndex++;

                progress?.Report(new TranslationProgress
                {
                    CompletedItems = completed,
                    TotalItems = totalItems,
                    CurrentBatch = currentBatchIndex,
                    TotalBatches = batches.Count,
                    StatusMessage = $"Đang dịch lô {currentBatchIndex}/{batches.Count} ({batch.Count} câu)..."
                });

                // Lấy ngữ cảnh câu trước và câu sau để dịch tự nhiên
                int firstId = batch.First().Index;
                int lastId = batch.Last().Index;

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

                var translatedDict = await _provider.TranslateBatchAdvancedAsync(
                    settings.BaseUrl,
                    settings.ApiKey,
                    settings.SelectedModel,
                    settings.SourceLanguage,
                    batch,
                    precedingContext,
                    followingContext,
                    settings.PromptTemplate,
                    settings.GlossaryTerms,
                    settings.PreserveProperNouns,
                    cancellationToken);

                foreach (var item in batch)
                {
                    if (translatedDict.TryGetValue(item.Index, out var text) && !string.IsNullOrWhiteSpace(text))
                    {
                        item.TranslatedText = text;
                    }
                }

                // KIỂM TRA & DỊCH LẠI: Nếu vẫn còn câu bị thiếu trong lô, thử dịch lại riêng cho các câu đó
                var missingInBatch = batch.Where(i => string.IsNullOrWhiteSpace(i.TranslatedText)).ToList();
                if (missingInBatch.Count > 0)
                {
                    for (int retry = 1; retry <= 2 && missingInBatch.Count > 0; retry++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        await Task.Delay(1200, cancellationToken);
                        var retryDict = await _provider.TranslateBatchAdvancedAsync(
                            settings.BaseUrl,
                            settings.ApiKey,
                            settings.SelectedModel,
                            settings.SourceLanguage,
                            missingInBatch,
                            precedingContext,
                            followingContext,
                            settings.PromptTemplate,
                            settings.GlossaryTerms,
                            settings.PreserveProperNouns,
                            cancellationToken);

                        foreach (var item in missingInBatch)
                        {
                            if (retryDict.TryGetValue(item.Index, out var text) && !string.IsNullOrWhiteSpace(text))
                            {
                                item.TranslatedText = text;
                            }
                        }
                        missingInBatch = batch.Where(i => string.IsNullOrWhiteSpace(i.TranslatedText)).ToList();
                    }
                }

                completed += batch.Count;

                progress?.Report(new TranslationProgress
                {
                    CompletedItems = completed,
                    TotalItems = totalItems,
                    CurrentBatch = currentBatchIndex,
                    TotalBatches = batches.Count,
                    StatusMessage = $"Hoàn thành lô {currentBatchIndex}/{batches.Count}."
                });

                // Điều tiết tốc độ giữa các lô để tránh vượt giới hạn lượt gọi API (RPM rate limit)
                if (currentBatchIndex < batches.Count && settings.RequestDelayMs > 0)
                {
                    await Task.Delay(settings.RequestDelayMs, cancellationToken);
                }
            }

            return completed;
        }

        /// <summary>
        /// Dịch một danh sách các câu cụ thể (ví dụ trong cửa sổ bộ đệm thời gian).
        /// Bỏ qua các câu đã có bản dịch trừ khi forceTranslateAll = true.
        /// </summary>
        public async Task<int> TranslateItemsAsync(
            SubtitleTrack track,
            IEnumerable<SubtitleItem> items,
            AppSettings settings,
            bool forceTranslateAll = false,
            IProgress<TranslationProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var itemsList = items.ToList();
            if (itemsList.Count == 0) return 0;

            var itemsToTranslate = forceTranslateAll
                ? itemsList
                : itemsList.Where(i => string.IsNullOrWhiteSpace(i.TranslatedText)).ToList();

            int totalItems = itemsToTranslate.Count;
            if (totalItems == 0) return 0;

            int batchSize = Math.Max(5, Math.Min(30, settings.BatchSize));
            var batches = new List<List<SubtitleItem>>();
            for (int i = 0; i < totalItems; i += batchSize)
            {
                batches.Add(itemsToTranslate.Skip(i).Take(batchSize).ToList());
            }

            int completed = 0;
            int currentBatchIndex = 0;

            foreach (var batch in batches)
            {
                cancellationToken.ThrowIfCancellationRequested();
                currentBatchIndex++;

                progress?.Report(new TranslationProgress
                {
                    CompletedItems = completed,
                    TotalItems = totalItems,
                    CurrentBatch = currentBatchIndex,
                    TotalBatches = batches.Count,
                    StatusMessage = $"Đang dịch lô {currentBatchIndex}/{batches.Count} ({batch.Count} câu)..."
                });

                int firstId = batch.First().Index;
                int lastId = batch.Last().Index;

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

                var translatedDict = await _provider.TranslateBatchAdvancedAsync(
                    settings.BaseUrl,
                    settings.ApiKey,
                    settings.SelectedModel,
                    settings.SourceLanguage,
                    batch,
                    precedingContext,
                    followingContext,
                    settings.PromptTemplate,
                    settings.GlossaryTerms,
                    settings.PreserveProperNouns,
                    cancellationToken);

                foreach (var item in batch)
                {
                    if (translatedDict.TryGetValue(item.Index, out var text) && !string.IsNullOrWhiteSpace(text))
                    {
                        item.TranslatedText = text;
                    }
                }

                // KIỂM TRA & DỊCH LẠI: Nếu vẫn còn câu bị thiếu trong lô, thử dịch lại riêng cho các câu đó
                var missingInBatch = batch.Where(i => string.IsNullOrWhiteSpace(i.TranslatedText)).ToList();
                if (missingInBatch.Count > 0)
                {
                    for (int retry = 1; retry <= 2 && missingInBatch.Count > 0; retry++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        await Task.Delay(1200, cancellationToken);
                        var retryDict = await _provider.TranslateBatchAdvancedAsync(
                            settings.BaseUrl,
                            settings.ApiKey,
                            settings.SelectedModel,
                            settings.SourceLanguage,
                            missingInBatch,
                            precedingContext,
                            followingContext,
                            settings.PromptTemplate,
                            settings.GlossaryTerms,
                            settings.PreserveProperNouns,
                            cancellationToken);

                        foreach (var item in missingInBatch)
                        {
                            if (retryDict.TryGetValue(item.Index, out var text) && !string.IsNullOrWhiteSpace(text))
                            {
                                item.TranslatedText = text;
                            }
                        }
                        missingInBatch = batch.Where(i => string.IsNullOrWhiteSpace(i.TranslatedText)).ToList();
                    }
                }

                completed += batch.Count;

                progress?.Report(new TranslationProgress
                {
                    CompletedItems = completed,
                    TotalItems = totalItems,
                    CurrentBatch = currentBatchIndex,
                    TotalBatches = batches.Count,
                    StatusMessage = $"Hoàn thành lô {currentBatchIndex}/{batches.Count}."
                });

                if (currentBatchIndex < batches.Count && settings.RequestDelayMs > 0)
                {
                    await Task.Delay(settings.RequestDelayMs, cancellationToken);
                }
            }

            return completed;
        }

        /// <summary>
        /// Dịch lại một câu phụ đề duy nhất (độc lập hoặc từ menu ngữ cảnh).
        /// </summary>
        public async Task<bool> ReTranslateSingleItemAsync(
            SubtitleTrack track,
            int itemIndex,
            AppSettings settings,
            CancellationToken cancellationToken = default)
        {
            var item = track.Items.FirstOrDefault(i => i.Index == itemIndex);
            if (item == null) return false;

            var preceding = track.Items
                .Where(i => i.Index < itemIndex)
                .TakeLast(2)
                .Select(i => $"{i.Index}: {i.OriginalText}")
                .ToList();
            string? precedingContext = preceding.Count > 0 ? string.Join("\n", preceding) : null;

            var following = track.Items
                .Where(i => i.Index > itemIndex)
                .Take(2)
                .Select(i => $"{i.Index}: {i.OriginalText}")
                .ToList();
            string? followingContext = following.Count > 0 ? string.Join("\n", following) : null;

            var dict = await _provider.TranslateBatchAdvancedAsync(
                settings.BaseUrl,
                settings.ApiKey,
                settings.SelectedModel,
                settings.SourceLanguage,
                new List<SubtitleItem> { item },
                precedingContext,
                followingContext,
                settings.PromptTemplate,
                settings.GlossaryTerms,
                settings.PreserveProperNouns,
                cancellationToken);

            if (dict.TryGetValue(item.Index, out var text) && !string.IsNullOrWhiteSpace(text))
            {
                item.TranslatedText = text;
                item.AudioStatus = AudioSynthesisStatus.NotStarted;
                item.AudioFilePath = null;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Dịch lại một vùng các câu được chọn (Multi-selection re-translate).
        /// </summary>
        public async Task<int> ReTranslateSelectedItemsAsync(
            SubtitleTrack track,
            IEnumerable<int> itemIndices,
            AppSettings settings,
            IProgress<TranslationProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var targetItems = track.Items.Where(i => itemIndices.Contains(i.Index)).ToList();
            if (targetItems.Count == 0) return 0;

            return await TranslateItemsAsync(track, targetItems, settings, forceTranslateAll: true, progress, cancellationToken);
        }
    }
}
