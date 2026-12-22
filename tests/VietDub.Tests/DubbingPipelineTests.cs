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
    public class MockTranslationProvider : ITranslationProvider
    {
        public int CallCount { get; private set; }

        public Task<bool> TestConnectionAsync(string baseUrl, string apiKey, string model, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(true);
        }

        public Task<List<string>> GetAvailableModelsAsync(string baseUrl, string apiKey, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new List<string> { "gemini-3.8-flash" });
        }

        public Task<Dictionary<int, string>> TranslateBatchAdvancedAsync(
            string baseUrl,
            string apiKey,
            string model,
            string sourceLang,
            List<SubtitleItem> batch,
            string? promptTemplate = null,
            string? glossaryTerms = null,
            string? customSystemPrompt = null,
            string? targetLanguage = "Vietnamese",
            bool preserveProperNouns = false,
            CancellationToken ct = default)
        {
            return TranslateBatchAsync(baseUrl, apiKey, model, sourceLang, batch, null, null, ct);
        }

        public Task<Dictionary<int, string>> TranslateBatchAsync(
            string baseUrl,
            string apiKey,
            string model,
            string sourceLanguage,
            List<SubtitleItem> items,
            string? precedingContext,
            string? followingContext,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            var dict = new Dictionary<int, string>();
            foreach (var item in items)
            {
                dict[item.Index] = $"[Dịch] {item.OriginalText}";
            }
            return Task.FromResult(dict);
        }
    }

    public class MockTtsEngine : ITtsEngine
    {
        public string Name => "Mock Piper TTS";
        public bool IsAvailable => true;
        public int SynthesizeCount { get; private set; }

        public string GetVoicePath(string voiceName) => "mock_voice.onnx";

        public Task<string> SynthesizeAsync(string text, string outputPath, string voice, double speed = 1, CancellationToken cancellationToken = default)
        {
            SynthesizeCount++;
            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(outputPath, "RIFF_WAV_MOCK_DATA");
            return Task.FromResult(outputPath);
        }

        public Task<bool> TestAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(true);
        }
    }

    public class DubbingPipelineTests : IDisposable
    {
        private readonly string _tempDir;
        private readonly string _mockVideoPath;

        public DubbingPipelineTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"vietdub_pipeline_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDir);
            _mockVideoPath = Path.Combine(_tempDir, "sample_video.mp4");
            File.WriteAllText(_mockVideoPath, "MOCK_VIDEO_DATA");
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
        public void CheckBufferStatus_WhenEmpty_ReturnsReady()
        {
            var service = new DubbingPipelineService(new MockTranslationProvider(), new MockTtsEngine());
            var track = new SubtitleTrack();
            var settings = new AppSettings();

            var status = service.CheckBufferStatus(_mockVideoPath, track, TimeSpan.Zero, settings);

            Assert.True(status.IsReady);
        }

        [Fact]
        public void CheckBufferStatus_DetectsPendingTranslationsAndTts()
        {
            var service = new DubbingPipelineService(new MockTranslationProvider(), new MockTtsEngine());
            var track = new SubtitleTrack();
            var items = new List<SubtitleItem>
            {
                // Câu ở phút thứ 1 (nằm trong cả cửa sổ dịch 5p và TTS 2p)
                new SubtitleItem { Index = 1, StartTime = TimeSpan.FromMinutes(1), EndTime = TimeSpan.FromMinutes(1.1), OriginalText = "Hello 1" },
                // Câu ở phút thứ 3 (nằm trong cửa sổ dịch 5p, ngoài cửa sổ TTS 2p)
                new SubtitleItem { Index = 2, StartTime = TimeSpan.FromMinutes(3), EndTime = TimeSpan.FromMinutes(3.1), OriginalText = "Hello 2" },
                // Câu ở phút thứ 7 (ngoài cả 2 cửa sổ)
                new SubtitleItem { Index = 3, StartTime = TimeSpan.FromMinutes(7), EndTime = TimeSpan.FromMinutes(7.1), OriginalText = "Hello 3" }
            };
            track.SetItems(items);
            var settings = new AppSettings { CustomCacheDirectory = _tempDir };

            var status = service.CheckBufferStatus(_mockVideoPath, track, TimeSpan.Zero, settings);

            Assert.False(status.IsReady);
            Assert.Equal(2, status.PendingTranslations); // Câu 1 và 2 (< 5 phút)
            Assert.Equal(1, status.PendingTts);          // Câu 1 (< 2 phút)
        }

        [Fact]
        public async Task EnsureBufferAsync_TranslatesBatch_AutoSynthesizesTts_AndSatisfiesBuffer()
        {
            var mockTranslator = new MockTranslationProvider();
            var mockTts = new MockTtsEngine();
            var service = new DubbingPipelineService(mockTranslator, mockTts);

            var track = new SubtitleTrack();
            var items = new List<SubtitleItem>
            {
                new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(30), EndTime = TimeSpan.FromSeconds(35), OriginalText = "Welcome to the show" },
                new SubtitleItem { Index = 2, StartTime = TimeSpan.FromMinutes(1.5), EndTime = TimeSpan.FromMinutes(1.6), OriginalText = "Second sentence" },
                new SubtitleItem { Index = 3, StartTime = TimeSpan.FromMinutes(4), EndTime = TimeSpan.FromMinutes(4.1), OriginalText = "Fourth minute sentence" }
            };
            track.SetItems(items);

            var settings = new AppSettings
            {
                CustomCacheDirectory = _tempDir,
                BatchSize = 10,
                RequestDelayMs = 0 // Để test chạy nhanh
            };

            bool bufferReady = await service.EnsureBufferAsync(_mockVideoPath, track, TimeSpan.Zero, settings);

            Assert.True(bufferReady);
            // Cả 3 câu trong 5 phút đều phải có bản dịch tiếng Việt
            Assert.All(track.Items, item => Assert.False(string.IsNullOrWhiteSpace(item.TranslatedText)));

            // Các câu trong 2 phút (Index 1 và 2) phải có file TTS hợp lệ
            Assert.NotNull(track.Items[0].AudioFilePath);
            Assert.True(File.Exists(track.Items[0].AudioFilePath));
            Assert.NotNull(track.Items[1].AudioFilePath);
            Assert.True(File.Exists(track.Items[1].AudioFilePath));

            // Kiểm tra trạng thái cuối cùng
            var statusAfter = service.CheckBufferStatus(_mockVideoPath, track, TimeSpan.Zero, settings);
            Assert.True(statusAfter.IsReady);
        }

        [Fact]
        public async Task EnsureBufferAsync_DoesNotRetranslateOrRegenerateExisting()
        {
            var mockTranslator = new MockTranslationProvider();
            var mockTts = new MockTtsEngine();
            var service = new DubbingPipelineService(mockTranslator, mockTts);

            // Câu 1 đã có bản dịch và có file audio sẵn
            string dummyAudio = Path.Combine(_tempDir, "existing_audio.wav");
            File.WriteAllText(dummyAudio, "EXISTING_AUDIO");

            var track = new SubtitleTrack();
            var items = new List<SubtitleItem>
            {
                new SubtitleItem
                {
                    Index = 1,
                    StartTime = TimeSpan.FromSeconds(20),
                    EndTime = TimeSpan.FromSeconds(25),
                    OriginalText = "Already translated",
                    TranslatedText = "Đã dịch rồi",
                    AudioFilePath = dummyAudio,
                    AudioStatus = AudioSynthesisStatus.Completed
                },
                new SubtitleItem
                {
                    Index = 2,
                    StartTime = TimeSpan.FromSeconds(50),
                    EndTime = TimeSpan.FromSeconds(55),
                    OriginalText = "Need translate",
                    TranslatedText = string.Empty
                }
            };
            track.SetItems(items);

            var settings = new AppSettings
            {
                CustomCacheDirectory = _tempDir,
                RequestDelayMs = 0
            };

            await service.EnsureBufferAsync(_mockVideoPath, track, TimeSpan.Zero, settings);

            // Chỉ câu 2 cần dịch và tạo TTS
            Assert.Equal("Đã dịch rồi", track.Items[0].TranslatedText);
            Assert.Equal(dummyAudio, track.Items[0].AudioFilePath);
            Assert.Equal("[Dịch] Need translate", track.Items[1].TranslatedText);
            Assert.True(File.Exists(track.Items[1].AudioFilePath));
        }

        [Fact]
        public async Task TranslateAndSynthesizeAllAsync_BatchesItems_AndAutoGeneratesTts()
        {
            var mockTranslator = new MockTranslationProvider();
            var mockTts = new MockTtsEngine();
            var service = new DubbingPipelineService(mockTranslator, mockTts);

            var track = new SubtitleTrack();
            var items = new List<SubtitleItem>();
            for (int i = 1; i <= 25; i++)
            {
                items.Add(new SubtitleItem
                {
                    Index = i,
                    StartTime = TimeSpan.FromSeconds(i * 10),
                    EndTime = TimeSpan.FromSeconds(i * 10 + 5),
                    OriginalText = $"Sentence {i}"
                });
            }
            track.SetItems(items);

            var settings = new AppSettings
            {
                CustomCacheDirectory = _tempDir,
                BatchSize = 10,
                RequestDelayMs = 0
            };

            int completed = await service.TranslateAndSynthesizeAllAsync(_mockVideoPath, track, settings);

            Assert.Equal(25, completed);
            // 25 items với BatchSize = 10 -> gọi provider 3 lần (10, 10, 5)
            Assert.Equal(3, mockTranslator.CallCount);
            // Cả 25 items đều được tự động tạo TTS
            Assert.Equal(25, mockTts.SynthesizeCount);
            Assert.All(track.Items, item => Assert.True(File.Exists(item.AudioFilePath)));
        }

        [Fact]
        public async Task RunRollingBufferStepAsync_ProcessesForwardItemsIncrementally()
        {
            var mockTranslator = new MockTranslationProvider();
            var mockTts = new MockTtsEngine();
            var service = new DubbingPipelineService(mockTranslator, mockTts);

            var track = new SubtitleTrack();
            var items = new List<SubtitleItem>
            {
                // Câu ở phút 1
                new SubtitleItem { Index = 1, StartTime = TimeSpan.FromMinutes(1), EndTime = TimeSpan.FromMinutes(1.1), OriginalText = "Sub 1" },
                // Câu ở phút 5 (trong cửa sổ 7 phút)
                new SubtitleItem { Index = 2, StartTime = TimeSpan.FromMinutes(5), EndTime = TimeSpan.FromMinutes(5.1), OriginalText = "Sub 2" },
                // Câu ở phút 15 (ngoài cửa sổ 7 phút)
                new SubtitleItem { Index = 3, StartTime = TimeSpan.FromMinutes(15), EndTime = TimeSpan.FromMinutes(15.1), OriginalText = "Sub 3" }
            };
            track.SetItems(items);

            var settings = new AppSettings
            {
                CustomCacheDirectory = _tempDir,
                BatchSize = 10,
                RequestDelayMs = 0
            };

            // Khi video đang ở phút 0: Rolling step sẽ dịch các câu trong 7 phút (câu 1 và câu 2)
            bool didWork = await service.RunRollingBufferStepAsync(_mockVideoPath, track, TimeSpan.Zero, settings);

            Assert.True(didWork);
            Assert.False(string.IsNullOrWhiteSpace(track.Items[0].TranslatedText));
            Assert.False(string.IsNullOrWhiteSpace(track.Items[1].TranslatedText));
            // Câu 3 (> 7 phút) chưa được dịch vì chưa đến lượt (cuốn chiếu)
            Assert.True(string.IsNullOrWhiteSpace(track.Items[2].TranslatedText));
        }

        [Fact]
        public async Task EnsureBufferAsync_RetriesMissingTranslationsAndTts_InsteadOfLeavingEmpty()
        {
            // Provider lần đầu tiên chỉ trả về câu 1, bỏ sót câu 2. Lần retry sau mới trả về câu 2.
            var flakyTranslator = new FlakyTranslationProvider();
            // Engine lần đầu tiên ném exception cho câu 1, lần retry sau mới tạo thành công
            var flakyTts = new FlakyTtsEngine();
            var service = new DubbingPipelineService(flakyTranslator, flakyTts);

            var track = new SubtitleTrack();
            var items = new List<SubtitleItem>
            {
                new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(10), EndTime = TimeSpan.FromSeconds(15), OriginalText = "First sentence" },
                new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(30), EndTime = TimeSpan.FromSeconds(35), OriginalText = "Second sentence" }
            };
            track.SetItems(items);

            var settings = new AppSettings
            {
                CustomCacheDirectory = _tempDir,
                BatchSize = 10,
                RequestDelayMs = 0
            };

            bool bufferReady = await service.EnsureBufferAsync(_mockVideoPath, track, TimeSpan.Zero, settings);

            Assert.True(bufferReady);
            // Cả 2 câu đều phải được dịch lại thành công, KHÔNG được để trống câu 2
            Assert.Equal("[Dịch] First sentence", track.Items[0].TranslatedText);
            Assert.Equal("[Dịch Lại] Second sentence", track.Items[1].TranslatedText);

            // Cả 2 câu đều phải có file TTS hợp lệ, KHÔNG được để trống do lỗi lần đầu
            Assert.NotNull(track.Items[0].AudioFilePath);
            Assert.True(File.Exists(track.Items[0].AudioFilePath));
            Assert.NotNull(track.Items[1].AudioFilePath);
            Assert.True(File.Exists(track.Items[1].AudioFilePath));
        }

        [Fact]
        public async Task RunSequentialBackgroundStepAsync_ProcessesInSequenceAndGeneratesTtsImmediately()
        {
            var translator = new MockTranslationProvider();
            var tts = new MockTtsEngine();
            var service = new DubbingPipelineService(translator, tts);

            var track = new SubtitleTrack();
            var items = new List<SubtitleItem>
            {
                new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(0), EndTime = TimeSpan.FromSeconds(5), OriginalText = "Hello world" },
                new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(10), EndTime = TimeSpan.FromSeconds(15), OriginalText = "How are you" },
                new SubtitleItem { Index = 3, StartTime = TimeSpan.FromSeconds(20), EndTime = TimeSpan.FromSeconds(25), OriginalText = "I am fine" }
            };
            track.SetItems(items);

            var settings = new AppSettings
            {
                CustomCacheDirectory = _tempDir,
                ApiKey = "mock-key",
                BatchSize = 2,
                RequestDelayMs = 0
            };

            // Bước 1: Xử lý lô 2 câu đầu (Index 1 và 2)
            bool didWork = await service.RunSequentialBackgroundStepAsync(_mockVideoPath, track, TimeSpan.Zero, settings);

            Assert.True(didWork);
            // 2 câu đầu phải được dịch và tạo TTS ngay lập tức
            Assert.Equal("[Dịch] Hello world", track.Items[0].TranslatedText);
            Assert.Equal(AudioSynthesisStatus.Completed, track.Items[0].AudioStatus);
            Assert.True(File.Exists(track.Items[0].AudioFilePath));

            Assert.Equal("[Dịch] How are you", track.Items[1].TranslatedText);
            Assert.Equal(AudioSynthesisStatus.Completed, track.Items[1].AudioStatus);
            Assert.True(File.Exists(track.Items[1].AudioFilePath));

            // Câu 3 chưa dịch ở bước 1
            Assert.True(string.IsNullOrWhiteSpace(track.Items[2].TranslatedText));

            // Bước 2: Xử lý câu 3
            bool didWork2 = await service.RunSequentialBackgroundStepAsync(_mockVideoPath, track, TimeSpan.Zero, settings);

            Assert.True(didWork2);
            Assert.Equal("[Dịch] I am fine", track.Items[2].TranslatedText);
            Assert.Equal(AudioSynthesisStatus.Completed, track.Items[2].AudioStatus);
            Assert.True(File.Exists(track.Items[2].AudioFilePath));

            // Bước 3: Tất cả đã hoàn tất, không còn việc gì cần làm
            bool didWork3 = await service.RunSequentialBackgroundStepAsync(_mockVideoPath, track, TimeSpan.Zero, settings);
            Assert.False(didWork3);
        }
    }

    public class FlakyTranslationProvider : ITranslationProvider
    {
        private int _callCount = 0;

        public Task<bool> TestConnectionAsync(string baseUrl, string apiKey, string model, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<List<string>> GetAvailableModelsAsync(string baseUrl, string apiKey, CancellationToken cancellationToken = default) => Task.FromResult(new List<string> { "model" });

        public Task<Dictionary<int, string>> TranslateBatchAdvancedAsync(
            string baseUrl,
            string apiKey,
            string model,
            string sourceLang,
            List<SubtitleItem> batch,
            string? promptTemplate = null,
            string? glossaryTerms = null,
            string? customSystemPrompt = null,
            string? targetLanguage = "Vietnamese",
            bool preserveProperNouns = false,
            CancellationToken ct = default)
        {
            return TranslateBatchAsync(baseUrl, apiKey, model, sourceLang, batch, null, null, ct);
        }

        public Task<Dictionary<int, string>> TranslateBatchAsync(
            string baseUrl,
            string apiKey,
            string model,
            string sourceLanguage,
            List<SubtitleItem> items,
            string? precedingContext,
            string? followingContext,
            CancellationToken cancellationToken = default)
        {
            _callCount++;
            var dict = new Dictionary<int, string>();

            foreach (var item in items)
            {
                // Lần gọi 1: cố tình bỏ sót câu có index = 2
                if (_callCount == 1 && item.Index == 2)
                {
                    continue;
                }

                dict[item.Index] = _callCount > 1 ? $"[Dịch Lại] {item.OriginalText}" : $"[Dịch] {item.OriginalText}";
            }

            return Task.FromResult(dict);
        }
    }

    public class FlakyTtsEngine : ITtsEngine
    {
        private readonly HashSet<int> _failedOnce = new();

        public string Name => "Flaky Piper";
        public bool IsAvailable => true;
        public string GetVoicePath(string voiceName) => "mock.onnx";
        public Task<bool> TestAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<string> SynthesizeAsync(string text, string outputPath, string voice, double speed = 1, CancellationToken cancellationToken = default)
        {
            int hash = text.GetHashCode();
            if (!_failedOnce.Contains(hash))
            {
                _failedOnce.Add(hash);
                // Giả lập lỗi lần đầu tiên
                throw new IOException("Simulated temporary TTS failure");
            }

            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(outputPath, "RIFF_WAV_FLAKY_RETRY_DATA");
            return Task.FromResult(outputPath);
        }
    }
}
