using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    public class TranslationProgress
    {
        public int CompletedItems { get; set; }
        public int TotalItems { get; set; }
        public int CurrentBatch { get; set; }
        public int TotalBatches { get; set; }
        public string StatusMessage { get; set; } = string.Empty;
        public double Percentage => TotalItems > 0 ? (double)CompletedItems / TotalItems * 100 : 0;
    }

    public interface ITranslationProvider
    {
        Task<bool> TestConnectionAsync(string baseUrl, string apiKey, string model, CancellationToken cancellationToken = default);
        Task<List<string>> GetAvailableModelsAsync(string baseUrl, string apiKey, CancellationToken cancellationToken = default);
        Task<Dictionary<int, string>> TranslateBatchAsync(
            string baseUrl,
            string apiKey,
            string model,
            string sourceLanguage,
            List<SubtitleItem> items,
            string? precedingContext,
            string? followingContext,
            CancellationToken cancellationToken = default);

        Task<Dictionary<int, string>> TranslateBatchAdvancedAsync(
            string baseUrl,
            string apiKey,
            string model,
            string sourceLanguage,
            List<SubtitleItem> items,
            string? precedingContext,
            string? followingContext,
            string? customPromptTemplate = null,
            string? glossary = null,
            bool preserveProperNouns = false,
            CancellationToken cancellationToken = default);
    }
}
