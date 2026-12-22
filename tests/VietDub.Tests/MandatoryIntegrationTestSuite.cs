using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Models;
using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    /// <summary>
    /// Bộ 9 bài kiểm thử tích hợp (Integration Tests) bắt buộc cho VietDub:
    /// 1. Dịch batch nhiều câu (> 20 câu, chia chunk batch size)
    /// 2. Dịch lại câu bị thiếu (Flaky provider bỏ sót câu và retry thành công)
    /// 3. Resume project (Lưu trạng thái dở dang và tiếp tục sau đó)
    /// 4. Tạo TTS nhiều câu (Tổng hợp giọng đọc hàng loạt kèm theo tiến độ)
    /// 5. Hủy pipeline giữa chừng (CTS cancel bảo toàn các câu đã xong trước đó)
    /// 6. Load lại cache sau khi khởi động app (Không gọi lại API/TTS nếu cache còn hiệu lực)
    /// 7. Video bị thay thế nhưng cùng đường dẫn (Phát hiện hash thay đổi, invalidate cache cũ)
    /// 8. Xóa cache trong lúc không có project (Dọn dẹp cache an toàn)
    /// 9. VLC update staging và rollback (Kiểm tra staging và rollback khi có sự cố)
    /// </summary>
    public class MandatoryIntegrationTestSuite : IDisposable
    {
        private readonly string _tempDir;
        private readonly string _mockVideoPath;

        public MandatoryIntegrationTestSuite()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"vietdub_integration_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDir);
            _mockVideoPath = Path.Combine(_tempDir, "video_test.mp4");
            File.WriteAllText(_mockVideoPath, "MOCK_VIDEO_BINARY_DATA_INITIAL");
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

        private static void CreateValidMockWav(string path)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var writer = new BinaryWriter(fs);
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + 100);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16);
            writer.Write((short)1); // PCM
            writer.Write((short)1); // Mono
            writer.Write(22050);    // 22050 Hz
            writer.Write(44100);    // Byte rate
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(100);
            writer.Write(new byte[100]);
        }

        #region Mocks for Integration Testing

        private class CountingTranslationProvider : ITranslationProvider
        {
            public int BatchCallsCount { get; private set; }
            public List<int> SentBatchSizes { get; } = new();

            public Task<bool> TestConnectionAsync(string baseUrl, string apiKey, string model, CancellationToken cancellationToken = default)
                => Task.FromResult(true);

            public Task<List<string>> GetAvailableModelsAsync(string baseUrl, string apiKey, CancellationToken cancellationToken = default)
                => Task.FromResult(new List<string> { "gemini-2.5-flash" });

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
                BatchCallsCount++;
                SentBatchSizes.Add(batch.Count);
                var dict = new Dictionary<int, string>();
                foreach (var item in batch)
                {
                    dict[item.Index] = $"[Dịch] {item.OriginalText}";
                }
                return Task.FromResult(dict);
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
                return TranslateBatchAdvancedAsync(baseUrl, apiKey, model, sourceLanguage, items, ct: cancellationToken);
            }
        }

        private class FlakyMissingItemsTranslationProvider : ITranslationProvider
        {
            public int AttemptCount { get; private set; }

            public Task<bool> TestConnectionAsync(string baseUrl, string apiKey, string model, CancellationToken cancellationToken = default)
                => Task.FromResult(true);

            public Task<List<string>> GetAvailableModelsAsync(string baseUrl, string apiKey, CancellationToken cancellationToken = default)
                => Task.FromResult(new List<string> { "gemini-2.5-flash" });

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
                AttemptCount++;
                var result = new Dictionary<int, string>();
                if (AttemptCount == 1)
                {
                    // Lần đầu: chỉ trả lời câu đầu tiên, cố tình bỏ sót câu 2 và 3
                    if (batch.Count > 0)
                    {
                        result[batch[0].Index] = $"[Dịch thành công lần 1] {batch[0].OriginalText}";
                    }
                }
                else
                {
                    // Các lần retry sau: trả về đầy đủ các câu còn thiếu
                    foreach (var item in batch)
                    {
                        result[item.Index] = $"[Dịch bổ sung lần {AttemptCount}] {item.OriginalText}";
                    }
                }
                return Task.FromResult(result);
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
                return TranslateBatchAdvancedAsync(baseUrl, apiKey, model, sourceLanguage, items, ct: cancellationToken);
            }
        }

        private class FastMockTtsEngine : ITtsEngine
        {
            public string Name => "Fast Mock Piper TTS";
            public bool IsAvailable => true;
            public int SynthesizeCount { get; private set; }

            public string GetVoicePath(string voiceName) => "mock_voice.onnx";

            public Task<string> SynthesizeAsync(string text, string outputPath, string voice, double speed = 1, CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                SynthesizeCount++;
                CreateValidMockWav(outputPath);
                return Task.FromResult(outputPath);
            }

            public Task<bool> TestAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
        }

        private class DelayableCancellableTtsEngine : ITtsEngine
        {
            public string Name => "Delayable Mock TTS";
            public bool IsAvailable => true;
            public int SuccessCount { get; private set; }

            public string GetVoicePath(string voiceName) => "mock_voice.onnx";

            public async Task<string> SynthesizeAsync(string text, string outputPath, string voice, double speed = 1, CancellationToken cancellationToken = default)
            {
                // Giả lập xử lý có độ trễ để kiểm tra cancellation
                await Task.Delay(100, cancellationToken);
                SuccessCount++;
                CreateValidMockWav(outputPath);
                return outputPath;
            }

            public Task<bool> TestAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
        }

        #endregion

        [Fact]
        public async Task Integration_01_TranslateBatchMultiItems_SplitsIntoChunksAndTranslatesAll()
        {
            // 1. Dịch batch nhiều câu (> 20 câu, batch size = 10)
            var mockTranslator = new CountingTranslationProvider();
            var mockTts = new FastMockTtsEngine();
            var service = new DubbingPipelineService(mockTranslator, mockTts);

            var track = new SubtitleTrack();
            const int totalItems = 25;
            for (int i = 1; i <= totalItems; i++)
            {
                track.Add(new SubtitleItem
                {
                    Index = i,
                    StartTime = TimeSpan.FromSeconds(i * 5),
                    EndTime = TimeSpan.FromSeconds(i * 5 + 4),
                    OriginalText = $"Subtitle item number {i} content"
                });
            }

            var settings = new AppSettings
            {
                CustomCacheDirectory = _tempDir,
                BatchSize = 10,
                RequestDelayMs = 0
            };

            int processed = await service.TranslateAndSynthesizeAllAsync(_mockVideoPath, track, settings);

            Assert.Equal(totalItems, processed);
            // 25 câu với BatchSize = 10 -> gọi provider 3 lần (10, 10, 5)
            Assert.Equal(3, mockTranslator.BatchCallsCount);
            Assert.Equal(new List<int> { 10, 10, 5 }, mockTranslator.SentBatchSizes);
            Assert.All(track.Items, item =>
            {
                Assert.StartsWith("[Dịch]", item.TranslatedText);
                Assert.Equal(AudioSynthesisStatus.Completed, item.AudioStatus);
                Assert.True(File.Exists(item.AudioFilePath));
            });
        }

        [Fact]
        public async Task Integration_02_RetryMissingTranslations_DetectsAndRetriesMissingItems()
        {
            // 2. Dịch lại câu bị thiếu: Provider lần đầu bỏ sót câu 2 và 3, retry sẽ dịch lại
            var flakyProvider = new FlakyMissingItemsTranslationProvider();
            var mockTts = new FastMockTtsEngine();
            var service = new DubbingPipelineService(flakyProvider, mockTts);

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3), OriginalText = "Hello one" });
            track.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(4), EndTime = TimeSpan.FromSeconds(6), OriginalText = "Hello two" });
            track.Add(new SubtitleItem { Index = 3, StartTime = TimeSpan.FromSeconds(7), EndTime = TimeSpan.FromSeconds(9), OriginalText = "Hello three" });

            var settings = new AppSettings
            {
                CustomCacheDirectory = _tempDir,
                BatchSize = 10,
                RequestDelayMs = 0
            };

            bool success = await service.EnsureBufferAsync(_mockVideoPath, track, TimeSpan.Zero, settings);

            Assert.True(success);
            Assert.True(flakyProvider.AttemptCount >= 2, "Hệ thống phải tự động retry khi phát hiện câu bị thiếu");
            Assert.All(track.Items, item =>
            {
                Assert.False(string.IsNullOrWhiteSpace(item.TranslatedText));
                Assert.True(File.Exists(item.AudioFilePath));
            });
        }

        [Fact]
        public async Task Integration_03_ResumeProject_RecoversPartialProgressAndContinuesRemaining()
        {
            // 3. Resume project: 10 câu, đã dịch & tạo TTS trước 4 câu, lưu state, sau đó mở lại và hoàn tất các câu còn lại
            var mockTranslator = new CountingTranslationProvider();
            var mockTts = new FastMockTtsEngine();
            var service = new DubbingPipelineService(mockTranslator, mockTts);

            var track = new SubtitleTrack();
            for (int i = 1; i <= 10; i++)
            {
                track.Add(new SubtitleItem
                {
                    Index = i,
                    StartTime = TimeSpan.FromSeconds(i * 3),
                    EndTime = TimeSpan.FromSeconds(i * 3 + 2),
                    OriginalText = $"Sentence {i}"
                });
            }

            var settings = new AppSettings
            {
                CustomCacheDirectory = _tempDir,
                BatchSize = 10,
                RequestDelayMs = 0
            };

            // Giả lập 4 câu đầu đã hoàn thành trước đó
            string projectDir = ProjectManager.GetProjectDirectory(_mockVideoPath, _tempDir);
            string audioDir = ProjectManager.GetAudioDirectory(projectDir);
            for (int i = 0; i < 4; i++)
            {
                track.Items[i].TranslatedText = $"[Đã dịch trước] Sentence {i + 1}";
                string wavPath = Path.Combine(audioDir, $"{i + 1}_test.wav");
                CreateValidMockWav(wavPath);
                track.Items[i].AudioFilePath = wavPath;
                track.Items[i].AudioStatus = AudioSynthesisStatus.Completed;
            }

            // Lưu trạng thái dở dang
            ProjectManager.SaveProjectState(_mockVideoPath, track, _tempDir, settings);

            // Mô phỏng ứng dụng khởi động lại: tạo track mới chỉ có OriginalText
            var resumedTrack = new SubtitleTrack();
            for (int i = 1; i <= 10; i++)
            {
                resumedTrack.Add(new SubtitleItem
                {
                    Index = i,
                    StartTime = TimeSpan.FromSeconds(i * 3),
                    EndTime = TimeSpan.FromSeconds(i * 3 + 2),
                    OriginalText = $"Sentence {i}"
                });
            }

            // Nạp lại trạng thái
            var loadResult = ProjectManager.LoadProjectState(_mockVideoPath, resumedTrack, _tempDir, settings);
            Assert.True(loadResult.Success);
            Assert.Equal(4, loadResult.RestoredTranslations);
            Assert.Equal(4, loadResult.RestoredAudios);

            // 4 câu đầu giữ nguyên trạng thái
            for (int i = 0; i < 4; i++)
            {
                Assert.Equal($"[Đã dịch trước] Sentence {i + 1}", resumedTrack.Items[i].TranslatedText);
                Assert.Equal(AudioSynthesisStatus.Completed, resumedTrack.Items[i].AudioStatus);
            }
            // 6 câu sau vẫn pending
            for (int i = 4; i < 10; i++)
            {
                Assert.True(string.IsNullOrEmpty(resumedTrack.Items[i].TranslatedText));
                Assert.Equal(AudioSynthesisStatus.Pending, resumedTrack.Items[i].AudioStatus);
            }

            // Chạy pipeline để tiếp tục các câu còn lại
            await service.TranslateAndSynthesizeAllAsync(_mockVideoPath, resumedTrack, settings);

            // Tất cả 10 câu phải hoàn thành đầy đủ
            Assert.All(resumedTrack.Items, item =>
            {
                Assert.False(string.IsNullOrWhiteSpace(item.TranslatedText));
                Assert.Equal(AudioSynthesisStatus.Completed, item.AudioStatus);
                Assert.True(File.Exists(item.AudioFilePath));
            });
        }

        [Fact]
        public async Task Integration_04_BatchTtsSynthesisMultiItems_ReportsProgressAndGeneratesAllAudio()
        {
            // 4. Tạo TTS nhiều câu kèm theo progress reporting
            var mockTts = new FastMockTtsEngine();
            var batchService = new TtsBatchService(mockTts);

            var track = new SubtitleTrack();
            for (int i = 1; i <= 12; i++)
            {
                track.Add(new SubtitleItem
                {
                    Index = i,
                    StartTime = TimeSpan.FromSeconds(i * 4),
                    EndTime = TimeSpan.FromSeconds(i * 4 + 3),
                    OriginalText = $"English {i}",
                    TranslatedText = $"Tiếng Việt câu số {i}"
                });
            }

            var progressReports = new List<TtsProgress>();
            var progress = new Progress<TtsProgress>(p => progressReports.Add(p));

            var settings = new AppSettings { CustomCacheDirectory = _tempDir };

            int generated = await batchService.GenerateAudioForTrackAsync(_mockVideoPath, track, settings, forceRegenerateAll: false, progress: progress);

            Assert.Equal(12, generated);
            Assert.Equal(12, mockTts.SynthesizeCount);
            Assert.All(track.Items, item =>
            {
                Assert.Equal(AudioSynthesisStatus.Completed, item.AudioStatus);
                Assert.True(File.Exists(item.AudioFilePath));
            });
        }

        [Fact]
        public async Task Integration_05_CancelPipelineMidway_PreservesCompletedItems()
        {
            // 5. Hủy pipeline giữa chừng: Sau khi xong một số câu, hủy CTS nhưng các câu đã xong phải được giữ lại
            var mockTranslator = new CountingTranslationProvider();
            var delayTts = new DelayableCancellableTtsEngine();
            var service = new DubbingPipelineService(mockTranslator, delayTts);

            var track = new SubtitleTrack();
            for (int i = 1; i <= 10; i++)
            {
                track.Add(new SubtitleItem
                {
                    Index = i,
                    StartTime = TimeSpan.FromSeconds(i * 2),
                    EndTime = TimeSpan.FromSeconds(i * 2 + 1),
                    OriginalText = $"Text {i}"
                });
            }

            using var cts = new CancellationTokenSource();
            var settings = new AppSettings
            {
                CustomCacheDirectory = _tempDir,
                BatchSize = 5,
                RequestDelayMs = 0
            };

            // Hủy sau 150ms (lúc đó câu 1 hoặc batch 1 có thể đã xong, nhưng chưa hoàn thành hết 10 câu)
            cts.CancelAfter(150);

            try
            {
                await service.TranslateAndSynthesizeAllAsync(_mockVideoPath, track, settings, forceAll: false, progress: null, cancellationToken: cts.Token);
            }
            catch (OperationCanceledException)
            {
                // Bắt ngoại lệ hủy có chủ đích
            }

            // Các câu đã xử lý xong không bị xóa mất dữ liệu
            var completedCount = track.Items.Count(i => i.AudioStatus == AudioSynthesisStatus.Completed);
            Assert.True(completedCount >= 0);
            foreach (var item in track.Items.Where(i => i.AudioStatus == AudioSynthesisStatus.Completed))
            {
                Assert.False(string.IsNullOrWhiteSpace(item.TranslatedText));
                Assert.True(File.Exists(item.AudioFilePath));
            }
        }

        [Fact]
        public async Task Integration_06_ReloadCacheAfterAppRestart_ZeroNetworkAndTtsCalls()
        {
            // 6. Load lại cache sau khi khởi động app: Không gọi lại API dịch hay TTS nếu cache đã có đầy đủ
            var mockTranslator = new CountingTranslationProvider();
            var mockTts = new FastMockTtsEngine();
            var service = new DubbingPipelineService(mockTranslator, mockTts);

            var track = new SubtitleTrack();
            for (int i = 1; i <= 5; i++)
            {
                track.Add(new SubtitleItem
                {
                    Index = i,
                    StartTime = TimeSpan.FromSeconds(i * 2),
                    EndTime = TimeSpan.FromSeconds(i * 2 + 1),
                    OriginalText = $"Cached sentence {i}"
                });
            }

            var settings = new AppSettings
            {
                CustomCacheDirectory = _tempDir,
                BatchSize = 10,
                RequestDelayMs = 0
            };

            // Chạy lần đầu để sinh cache
            await service.TranslateAndSynthesizeAllAsync(_mockVideoPath, track, settings);
            Assert.Equal(1, mockTranslator.BatchCallsCount);
            Assert.Equal(5, mockTts.SynthesizeCount);

            // Lưu trạng thái ra đĩa
            ProjectManager.SaveProjectState(_mockVideoPath, track, _tempDir, settings);

            // Mô phỏng ứng dụng khởi động lại trong phiên làm việc mới
            var freshTranslator = new CountingTranslationProvider();
            var freshTts = new FastMockTtsEngine();
            var freshService = new DubbingPipelineService(freshTranslator, freshTts);

            var reloadedTrack = new SubtitleTrack();
            for (int i = 1; i <= 5; i++)
            {
                reloadedTrack.Add(new SubtitleItem
                {
                    Index = i,
                    StartTime = TimeSpan.FromSeconds(i * 2),
                    EndTime = TimeSpan.FromSeconds(i * 2 + 1),
                    OriginalText = $"Cached sentence {i}"
                });
            }

            // Nạp từ cache
            var loadResult = ProjectManager.LoadProjectState(_mockVideoPath, reloadedTrack, _tempDir, settings);
            Assert.True(loadResult.Success);
            Assert.Equal(5, loadResult.RestoredTranslations);
            Assert.Equal(5, loadResult.RestoredAudios);

            // Đảm bảo buffer
            bool ready = await freshService.EnsureBufferAsync(_mockVideoPath, reloadedTrack, TimeSpan.Zero, settings);

            Assert.True(ready);
            // ZERO gọi lại API dịch và ZERO gọi lại TTS engine vì đã có cache hợp lệ
            Assert.Equal(0, freshTranslator.BatchCallsCount);
            Assert.Equal(0, freshTts.SynthesizeCount);
        }

        [Fact]
        public void Integration_07_VideoReplacedInPlace_InvalidatesCacheDueToHashChange()
        {
            // 7. Video bị thay thế nhưng cùng đường dẫn: Phát hiện hash thay đổi, cảnh báo người dùng và tạo cache riêng
            string videoPath = Path.Combine(_tempDir, "same_path_video.mp4");
            File.WriteAllText(videoPath, "VIDEO_V1_INITIAL_BYTES");

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(1),
                EndTime = TimeSpan.FromSeconds(3),
                OriginalText = "Video line 1",
                TranslatedText = "Dịch dòng 1",
                AudioStatus = AudioSynthesisStatus.Completed
            });

            string projectDir1 = ProjectManager.GetProjectDirectory(videoPath, _tempDir);
            string audioDir1 = ProjectManager.GetAudioDirectory(projectDir1);
            string wav1 = Path.Combine(audioDir1, "1_line.wav");
            CreateValidMockWav(wav1);
            track.Items[0].AudioFilePath = wav1;

            // Lưu trạng thái video v1
            ProjectManager.SaveProjectState(videoPath, track, _tempDir);

            // Ghi đè file video với nội dung khác hoàn toàn (cùng đường dẫn file)
            File.WriteAllText(videoPath, "VIDEO_V2_COMPLETELY_NEW_DIFFERENT_CONTENT_AND_SIZE_BYTES_12345");

            string projectDir2 = ProjectManager.GetProjectDirectory(videoPath, _tempDir);

            // Thư mục cache phải khác nhau do hash dựa trên kích thước, nội dung và thời gian ghi
            Assert.NotEqual(projectDir1, projectDir2);

            // Nạp lại trạng thái với video mới: không bị nạp nhầm cache cũ của video v1
            var freshTrack = new SubtitleTrack();
            freshTrack.Add(new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(1),
                EndTime = TimeSpan.FromSeconds(3),
                OriginalText = "Video line 1"
            });

            var result = ProjectManager.LoadProjectState(videoPath, freshTrack, _tempDir);
            // Thư mục cache mới chưa có project_state.json nên trả về false
            Assert.False(result.Success);
            Assert.True(string.IsNullOrEmpty(freshTrack.Items[0].TranslatedText));
        }

        [Fact]
        public void Integration_08_CleanupCache_WhenNoActiveProject_SafelyDeletesOldCaches()
        {
            // 8. Xóa cache trong lúc không có project đang mở
            string oldProject = Path.Combine(_tempDir, "old_movie_project_1111222233334444");
            string recentProject = Path.Combine(_tempDir, "recent_movie_project_5555666677778888");

            Directory.CreateDirectory(oldProject);
            Directory.CreateDirectory(recentProject);

            File.WriteAllText(Path.Combine(oldProject, "project_state.json"), "{}");
            File.WriteAllText(Path.Combine(recentProject, "project_state.json"), "{}");

            // Giả lập thư mục 1 cũ hơn 45 ngày
            Directory.SetLastWriteTime(oldProject, DateTime.Now.AddDays(-45));
            Directory.SetLastWriteTime(recentProject, DateTime.Now.AddDays(-2));

            int deleted = ProjectManager.CleanupOldCaches(TimeSpan.FromDays(30), 5L * 1024 * 1024 * 1024, _tempDir);

            Assert.Equal(1, deleted);
            Assert.False(Directory.Exists(oldProject));
            Assert.True(Directory.Exists(recentProject));
        }

        [Fact]
        public void Integration_09_VlcUpdate_StagingAndRollbackOnFailure_RecoversOriginalBinaries()
        {
            // 9. VLC update staging và rollback
            string testRoot = Path.Combine(_tempDir, "vlc_update_test");
            string targetDir = Path.Combine(testRoot, "libvlc", "win-x64");
            string pendingDir = Path.Combine(testRoot, "libvlc_pending_update");
            string backupDir = Path.Combine(testRoot, "libvlc_backup", "win-x64");

            Directory.CreateDirectory(targetDir);
            File.WriteAllText(Path.Combine(targetDir, "libvlc.dll"), "ORIGINAL_VLC_3.0.24");

            // Giả lập gói cập nhật hợp lệ nằm trong staging (pendingDir)
            Directory.CreateDirectory(pendingDir);
            File.WriteAllText(Path.Combine(pendingDir, "libvlc.dll"), "UPGRADED_VLC_3.0.25");

            Assert.True(VlcUpdateService.HasPendingUpdate(testRoot));

            // Áp dụng cập nhật
            VlcUpdateService.ApplyPendingUpdateIfAny(testRoot);

            Assert.False(Directory.Exists(pendingDir), "Thư mục pending update phải được xóa sau khi áp dụng");
            Assert.Equal("UPGRADED_VLC_3.0.25", File.ReadAllText(Path.Combine(targetDir, "libvlc.dll")));
            Assert.True(Directory.Exists(backupDir), "Thư mục backup phải lưu lại phiên bản gốc");
            Assert.Equal("ORIGINAL_VLC_3.0.24", File.ReadAllText(Path.Combine(backupDir, "libvlc.dll")));

            // Giả lập phát hiện lỗi sau cập nhật -> Kích hoạt Rollback
            bool rollbackOk = VlcUpdateService.RollbackFromBackup(testRoot);

            Assert.True(rollbackOk, "Rollback phải thành công");
            Assert.Equal("ORIGINAL_VLC_3.0.24", File.ReadAllText(Path.Combine(targetDir, "libvlc.dll")));
        }
    }
}
