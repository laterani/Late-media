using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Models;
using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    public class RecordedTtsEngine : ITtsEngine
    {
        public string Name => "Recorded Mock Piper";
        public bool IsAvailable => true;
        public List<(string Text, double Speed)> SynthesizeCalls { get; } = new();

        public string GetVoicePath(string voiceName) => "voice.onnx";

        public Task<string> SynthesizeAsync(string text, string outputPath, string voice, double speed = 1, CancellationToken cancellationToken = default)
        {
            SynthesizeCalls.Add((text, speed));
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(outputPath, "RIFF_WAV_MOCK");
            return Task.FromResult(outputPath);
        }

        public Task<bool> TestAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    public class SmartTtsSpeedTests : IDisposable
    {
        private readonly string _tempDir;
        private readonly string _videoPath;

        public SmartTtsSpeedTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"vietdub_smart_speed_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDir);
            _videoPath = Path.Combine(_tempDir, "video.mp4");
            File.WriteAllText(_videoPath, "VIDEO");
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_tempDir))
                {
                    Directory.Delete(_tempDir, true);
                }
            }
            catch { }
        }

        [Fact]
        public async Task TtsBatchService_WhenAutoFitEnabled_AdjustsSpeedForTightSlot()
        {
            var mockEngine = new RecordedTtsEngine();
            var service = new TtsBatchService(mockEngine);

            var track = new SubtitleTrack();
            // Câu 1: Rất dài nhưng chỉ có 1.5 giây slot
            track.Add(new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(1),
                EndTime = TimeSpan.FromSeconds(2.5),
                TranslatedText = "Đây là một câu thuyết minh tiếng Việt cực kỳ dài và nhiều từ ngữ phức tạp"
            });
            // Câu 2: Câu kế tiếp bắt đầu ở 2.5s
            track.Add(new SubtitleItem
            {
                Index = 2,
                StartTime = TimeSpan.FromSeconds(2.5),
                EndTime = TimeSpan.FromSeconds(5.0),
                TranslatedText = "Câu số hai"
            });

            var settings = new AppSettings
            {
                SpeechRate = 1.0,
                AutoFitSpeechRate = true,
                MaxAutoSpeechRate = 1.25,
                CustomCacheDirectory = _tempDir
            };

            await service.GenerateAudioForTrackAsync(_videoPath, track, settings);

            // Kiểm tra tốc độ được truyền vào SynthesizeAsync cho câu 1
            Assert.NotEmpty(mockEngine.SynthesizeCalls);
            var call1 = mockEngine.SynthesizeCalls[0];
            Assert.True(call1.Speed > 1.0, $"Tốc độ của câu 1 phải được tăng lên (> 1.0), thực tế là: {call1.Speed}");
            Assert.True(call1.Speed <= 1.25, "Tốc độ không được vượt quá MaxAutoSpeechRate");
        }

        [Fact]
        public async Task TtsBatchService_WhenAutoFitDisabled_KeepsBaseRate()
        {
            var mockEngine = new RecordedTtsEngine();
            var service = new TtsBatchService(mockEngine);

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(1),
                EndTime = TimeSpan.FromSeconds(2.5),
                TranslatedText = "Đây là một câu thuyết minh tiếng Việt cực kỳ dài"
            });

            var settings = new AppSettings
            {
                SpeechRate = 1.0,
                AutoFitSpeechRate = false, // TẮT TÍNH NĂNG
                CustomCacheDirectory = _tempDir
            };

            await service.GenerateAudioForTrackAsync(_videoPath, track, settings);

            Assert.NotEmpty(mockEngine.SynthesizeCalls);
            Assert.Equal(1.0, mockEngine.SynthesizeCalls[0].Speed);
        }
    }
}
