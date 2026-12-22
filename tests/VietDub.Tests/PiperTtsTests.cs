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
    public class MockSelectiveTtsEngine : ITtsEngine
    {
        public string Name => "Mock Selective TTS Engine";
        public bool IsAvailable => true;
        public int CallCount { get; private set; }
        public HashSet<string> FailOnTexts { get; } = new();

        public string GetVoicePath(string voiceName) => "mock_voice.onnx";

        public Task<string> SynthesizeAsync(string text, string outputPath, string voice, double speed = 1, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            if (FailOnTexts.Contains(text))
            {
                throw new InvalidOperationException($"Mô phỏng lỗi TTS cho câu: {text}");
            }

            var dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(outputPath, "RIFF_WAV_MOCK_DATA");
            return Task.FromResult(outputPath);
        }

        public Task<bool> TestAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    public class PiperTtsTests
    {
        [Fact]
        public void ComputeAudioHash_ReturnsConsistentHash()
        {
            string hash1 = PiperTtsEngine.ComputeAudioHash("Xin chào", "vi_VN-vais1000-medium", 1.0);
            string hash2 = PiperTtsEngine.ComputeAudioHash("Xin chào", "vi_VN-vais1000-medium", 1.0);
            string hashDiff = PiperTtsEngine.ComputeAudioHash("Xin chào bạn", "vi_VN-vais1000-medium", 1.0);

            Assert.NotEmpty(hash1);
            Assert.Equal(hash1, hash2);
            Assert.NotEqual(hash1, hashDiff);
        }

        [Fact]
        public void AudioSynthesisStatus_EnumValuesAndAliases_AreCorrect()
        {
            Assert.Equal(0, (int)AudioSynthesisStatus.Pending);
            Assert.Equal(0, (int)AudioSynthesisStatus.NotStarted);
            Assert.Equal(1, (int)AudioSynthesisStatus.Processing);
            Assert.Equal(1, (int)AudioSynthesisStatus.Generating);
            Assert.Equal(2, (int)AudioSynthesisStatus.Completed);
            Assert.Equal(3, (int)AudioSynthesisStatus.Failed);
            Assert.Equal(4, (int)AudioSynthesisStatus.Cancelled);
        }

        [Fact]
        public void GetVoicePath_RejectsPathTraversal()
        {
            var engine = new PiperTtsEngine();
            Assert.Throws<UnauthorizedAccessException>(() =>
            {
                engine.GetVoicePath("../../../Windows/System32/malicious.onnx");
            });

            Assert.Throws<UnauthorizedAccessException>(() =>
            {
                engine.GetVoicePath("..\\voices\\..\\secret.onnx");
            });
        }

        [Fact]
        public void GetVoicePath_ThrowsFileNotFound_ForMissingVoice()
        {
            var engine = new PiperTtsEngine();
            var ex = Assert.Throws<FileNotFoundException>(() =>
            {
                engine.GetVoicePath("non_existent_voice_9999");
            });

            Assert.Contains("voices", ex.Message);
            Assert.Contains("HƯỚNG DẪN THIẾT LẬP", ex.Message);
        }

        [Fact]
        public void PiperTtsEngine_GetSetupInstructions_ContainsClearSteps()
        {
            string instructions = PiperTtsEngine.GetSetupInstructions();
            Assert.NotEmpty(instructions);
            Assert.Contains("piper.exe", instructions);
            Assert.Contains("voices", instructions);
            Assert.Contains("onnx", instructions);
        }

        [Fact]
        public async Task TtsBatchService_SentenceFailure_DoesNotStopEntireBatch()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vietdub_tts_fail_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string mockVideo = Path.Combine(tempDir, "sample.mp4");
            File.WriteAllText(mockVideo, "VIDEO");

            try
            {
                var mockEngine = new MockSelectiveTtsEngine();
                mockEngine.FailOnTexts.Add("Câu số 2 sẽ bị lỗi");

                var service = new TtsBatchService(mockEngine);
                var track = new SubtitleTrack();
                track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(0), EndTime = TimeSpan.FromSeconds(3), TranslatedText = "Câu số 1 thành công" });
                track.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(4), EndTime = TimeSpan.FromSeconds(7), TranslatedText = "Câu số 2 sẽ bị lỗi" });
                track.Add(new SubtitleItem { Index = 3, StartTime = TimeSpan.FromSeconds(8), EndTime = TimeSpan.FromSeconds(11), TranslatedText = "Câu số 3 thành công" });

                var settings = new AppSettings { CustomCacheDirectory = tempDir };
                int completed = await service.GenerateAudioForTrackAsync(mockVideo, track, settings);

                // Câu 1 và 3 thành công, câu 2 thất bại mà không làm dừng batch
                Assert.Equal(2, completed);
                Assert.Equal(AudioSynthesisStatus.Completed, track.Items[0].AudioStatus);
                Assert.Equal(AudioSynthesisStatus.Failed, track.Items[1].AudioStatus);
                Assert.Equal(AudioSynthesisStatus.Completed, track.Items[2].AudioStatus);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Fact]
        public async Task TtsBatchService_RetryFailedItemsAsync_OnlyRetriesFailedAndCancelled()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vietdub_tts_retry_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string mockVideo = Path.Combine(tempDir, "sample.mp4");
            File.WriteAllText(mockVideo, "VIDEO");

            try
            {
                var mockEngine = new MockSelectiveTtsEngine();
                var service = new TtsBatchService(mockEngine);
                var track = new SubtitleTrack();

                track.Add(new SubtitleItem
                {
                    Index = 1,
                    StartTime = TimeSpan.FromSeconds(0),
                    EndTime = TimeSpan.FromSeconds(3),
                    TranslatedText = "Câu số 1 đã có audio",
                    AudioStatus = AudioSynthesisStatus.Completed,
                    AudioFilePath = Path.Combine(tempDir, "1_dummy.wav")
                });
                File.WriteAllText(track.Items[0].AudioFilePath!, "AUDIO");

                track.Add(new SubtitleItem
                {
                    Index = 2,
                    StartTime = TimeSpan.FromSeconds(4),
                    EndTime = TimeSpan.FromSeconds(7),
                    TranslatedText = "Câu số 2 từng bị lỗi",
                    AudioStatus = AudioSynthesisStatus.Failed
                });

                track.Add(new SubtitleItem
                {
                    Index = 3,
                    StartTime = TimeSpan.FromSeconds(8),
                    EndTime = TimeSpan.FromSeconds(11),
                    TranslatedText = "Câu số 3 từng bị hủy",
                    AudioStatus = AudioSynthesisStatus.Cancelled
                });

                var settings = new AppSettings { CustomCacheDirectory = tempDir };

                int recovered = await service.RetryFailedItemsAsync(mockVideo, track, settings);

                // Chỉ câu 2 và 3 được tổng hợp lại, câu 1 không bị gọi lại
                Assert.Equal(2, recovered);
                Assert.Equal(2, mockEngine.CallCount);
                Assert.Equal(AudioSynthesisStatus.Completed, track.Items[0].AudioStatus);
                Assert.Equal(AudioSynthesisStatus.Completed, track.Items[1].AudioStatus);
                Assert.Equal(AudioSynthesisStatus.Completed, track.Items[2].AudioStatus);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Fact]
        public async Task TtsBatchService_Cancellation_SetsStatusToCancelled()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vietdub_tts_cancel_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string mockVideo = Path.Combine(tempDir, "sample.mp4");
            File.WriteAllText(mockVideo, "VIDEO");

            try
            {
                var mockEngine = new MockSelectiveTtsEngine();
                var service = new TtsBatchService(mockEngine);
                var track = new SubtitleTrack();
                track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(0), EndTime = TimeSpan.FromSeconds(3), TranslatedText = "Câu số 1" });
                track.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(4), EndTime = TimeSpan.FromSeconds(7), TranslatedText = "Câu số 2" });

                using var cts = new CancellationTokenSource();
                cts.Cancel(); // Hủy ngay từ đầu

                var settings = new AppSettings { CustomCacheDirectory = tempDir };
                await Assert.ThrowsAsync<OperationCanceledException>(async () =>
                {
                    await service.GenerateAudioForTrackAsync(mockVideo, track, settings, cancellationToken: cts.Token);
                });

                // Các câu phải chuyển sang Cancelled
                Assert.Equal(AudioSynthesisStatus.Cancelled, track.Items[0].AudioStatus);
                Assert.Equal(AudioSynthesisStatus.Cancelled, track.Items[1].AudioStatus);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Fact]
        public async Task PiperEngine_CanSynthesizeVietnameseAudio()
        {
            var engine = new PiperTtsEngine();
            if (engine.IsAvailable)
            {
                string tempWav = Path.Combine(Path.GetTempPath(), $"test_vietdub_{System.Guid.NewGuid():N}.wav");
                try
                {
                    string result = await engine.SynthesizeAsync("Xin chào Việt Nam", tempWav, "vi_VN-vais1000-medium", 1.0);
                    Assert.True(File.Exists(result));
                    Assert.True(new FileInfo(result).Length > 0);
                }
                finally
                {
                    if (File.Exists(tempWav))
                    {
                        File.Delete(tempWav);
                    }
                }
            }
        }
    }
}
