using System;
using System.Threading;
using System.Threading.Tasks;

namespace VietDub.Core.Services
{
    public class TtsProgress
    {
        public int CompletedItems { get; set; }
        public int TotalItems { get; set; }
        public int CurrentItemIndex { get; set; }
        public string StatusMessage { get; set; } = string.Empty;
        public double Percentage => TotalItems > 0 ? (double)CompletedItems / TotalItems * 100 : 0;
    }

    public interface ITtsEngine
    {
        string Name { get; }
        bool IsAvailable { get; }
        string GetVoicePath(string voiceName);
        Task<string> SynthesizeAsync(
            string text,
            string outputPath,
            string voiceName,
            double speechRate = 1.0,
            CancellationToken cancellationToken = default);
        Task<bool> TestAsync(CancellationToken cancellationToken = default);
    }
}
