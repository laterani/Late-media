using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Exceptions;
using VietDub.Core.Models;
using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    /// <summary>
    /// Bộ kiểm thử bắt buộc: Unit Tests (21 hạng mục theo yêu cầu kiểm tra)
    /// </summary>
    public class MandatoryUnitTestSuite : IDisposable
    {
        private readonly string _tempDir;

        public MandatoryUnitTestSuite()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"vietdub_unit_tests_{Guid.NewGuid():N}");
            Directory.CreateDirectory(_tempDir);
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

        #region 1. SRT hợp lệ
        [Fact]
        public void UnitTest_01_ValidSrt_ParsesAllFieldsAndPreservesLineBreaks()
        {
            string srt = @"1
00:00:01,000 --> 00:00:04,500
Dòng một của phụ đề
Dòng hai cùng một câu thoại

2
00:00:05,200 --> 00:00:08,800
Câu phụ đề tiếp theo có dấu tiếng Việt: á à ả ã ạ.
";
            var result = SubtitleParser.ParseContentWithDetails(srt);

            Assert.Equal(2, result.Items.Count);
            Assert.False(result.HasIssues);

            var item1 = result.Items[0];
            Assert.Equal(1, item1.Index);
            Assert.Equal(TimeSpan.FromSeconds(1), item1.StartTime);
            Assert.Equal(TimeSpan.FromMilliseconds(4500), item1.EndTime);
            Assert.Contains("Dòng một của phụ đề", item1.OriginalText);
            Assert.Contains("Dòng hai cùng một câu thoại", item1.OriginalText);
            Assert.Contains("\n", item1.OriginalText); // Bảo toàn line break
        }
        #endregion

        #region 2. SRT lỗi
        [Fact]
        public void UnitTest_02_MalformedSrt_SkipsCorruptedBlocksAndCollectsWarnings()
        {
            // Khối 1: Hợp lệ
            // Khối 2: Lỗi cấu trúc (không có timestamp)
            // Khối 3: Hợp lệ
            string corruptedSrt = @"1
00:00:01,000 --> 00:00:03,000
Câu 1 hợp lệ

ĐÂY LÀ DÒNG LỖI HOÀN TOÀN KHÔNG CÓ TIMESTAMP
Nội dung dòng lỗi

3
00:00:05,000 --> 00:00:07,000
Câu 3 hợp lệ
";
            var result = SubtitleParser.ParseContentWithDetails(corruptedSrt);

            Assert.True(result.Items.Count >= 2);
            Assert.Contains(result.Items, i => i.OriginalText.Contains("Câu 1 hợp lệ"));
            Assert.Contains(result.Items, i => i.OriginalText.Contains("Câu 3 hợp lệ"));
            Assert.True(result.Warnings.Count > 0, "Hệ thống phải ghi nhận cảnh báo khi gặp block lỗi cú pháp");
        }
        #endregion

        #region 3. Timestamp không hợp lệ
        [Fact]
        public void UnitTest_03_InvalidTimestamp_EndBeforeStartOrNegative_AutoAdjusts()
        {
            // Timestamp kết thúc <= bắt đầu
            string srt = @"1
00:00:05,000 --> 00:00:02,000
Câu có end < start
";
            var result = SubtitleParser.ParseContentWithDetails(srt);

            Assert.Single(result.Items);
            var item = result.Items[0];
            Assert.True(item.EndTime > item.StartTime, "Hệ thống phải tự động hiệu chỉnh EndTime > StartTime");
            Assert.True(result.Warnings.Count > 0, "Phải ghi nhận cảnh báo EndTime <= StartTime");
        }
        #endregion

        #region 4. Timestamp overlap
        [Fact]
        public void UnitTest_04_TimestampOverlap_DetectsAndReportsWarning()
        {
            // Câu 1 kết thúc ở 00:00:05, nhưng Câu 2 bắt đầu ở 00:00:03 -> Trùng lấn 2 giây
            string srt = @"1
00:00:01,000 --> 00:00:05,000
Câu thứ nhất

2
00:00:03,000 --> 00:00:07,000
Câu thứ hai bị trùng lấn thời gian
";
            var result = SubtitleParser.ParseContentWithDetails(srt);

            Assert.Equal(2, result.Items.Count);
            Assert.True(result.OverlapCount > 0);
            Assert.Contains(result.Warnings, w => w.Contains("trùng lấn thời gian"));
        }
        #endregion

        #region 5. Encoding UTF-8/UTF-16
        [Fact]
        public void UnitTest_05_Encodings_Utf8_Utf16Le_Utf16Be_Win1252()
        {
            string content = "1\n00:00:01,000 --> 00:00:03,000\nThử nghiệm bảng mã: Tiếng Việt có dấu.\n";

            // 1. UTF-8 with BOM
            string pathUtf8Bom = Path.Combine(_tempDir, "utf8_bom.srt");
            File.WriteAllText(pathUtf8Bom, content, new UTF8Encoding(true));
            var encBom = SubtitleParser.DetectEncoding(pathUtf8Bom);
            Assert.Contains("UTF-8", encBom.encodingName);

            // 2. UTF-16 LE
            string pathUtf16Le = Path.Combine(_tempDir, "utf16_le.srt");
            File.WriteAllText(pathUtf16Le, content, Encoding.Unicode);
            var enc16Le = SubtitleParser.DetectEncoding(pathUtf16Le);
            Assert.Contains("UTF-16 LE", enc16Le.encodingName);

            // 3. UTF-16 BE
            string pathUtf16Be = Path.Combine(_tempDir, "utf16_be.srt");
            File.WriteAllText(pathUtf16Be, content, Encoding.BigEndianUnicode);
            var enc16Be = SubtitleParser.DetectEncoding(pathUtf16Be);
            Assert.Contains("UTF-16 BE", enc16Be.encodingName);

            // 4. Parse file UTF-16 LE
            var parsedResult = SubtitleParser.ParseFile(pathUtf16Le);
            Assert.Single(parsedResult);
            Assert.Contains("Tiếng Việt", parsedResult[0].OriginalText);
        }
        #endregion

        #region 6. Subtitle trùng ID
        [Fact]
        public void UnitTest_06_DuplicateSubtitleId_RenumberedAndWarned()
        {
            // Hai câu đều có index là 1
            string srt = @"1
00:00:01,000 --> 00:00:03,000
Câu 1 ban đầu

1
00:00:04,000 --> 00:00:06,000
Câu 2 nhưng bị trùng index 1
";
            var result = SubtitleParser.ParseContentWithDetails(srt);

            Assert.Equal(2, result.Items.Count);
            Assert.Equal(1, result.Items[0].Index);
            Assert.Equal(2, result.Items[1].Index); // Tự động đánh lại tuần tự thành 2
            Assert.True(result.DuplicateIndexCount > 0);
            Assert.Contains(result.Warnings, w => w.Contains("bị trùng"));
        }
        #endregion

        #region 7. Export/import không mất dữ liệu
        [Fact]
        public void UnitTest_07_ExportImportRoundtrip_PreservesDataIntegrity()
        {
            var originalTrack = new SubtitleTrack();
            originalTrack.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3.5), OriginalText = "Original sentence one", TranslatedText = "Câu dịch tiếng Việt một" });
            originalTrack.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(4), EndTime = TimeSpan.FromSeconds(7.2), OriginalText = "Original sentence two", TranslatedText = "Câu dịch tiếng Việt hai" });

            string srtPath = Path.Combine(_tempDir, "roundtrip.srt");
            SubtitleParser.SaveSrtFile(srtPath, originalTrack.Items, useTranslatedText: true);

            var reloadedResult = SubtitleParser.ParseFile(srtPath);
            Assert.Equal(originalTrack.Count, reloadedResult.Count);

            for (int i = 0; i < originalTrack.Count; i++)
            {
                var orig = originalTrack.Items[i];
                var reloaded = reloadedResult[i];
                Assert.Equal(orig.Index, reloaded.Index);
                Assert.Equal(orig.StartTime, reloaded.StartTime);
                Assert.Equal(orig.EndTime, reloaded.EndTime);
                Assert.Equal(orig.TranslatedText, reloaded.OriginalText); // Khi export translated, file đọc lại sẽ có text này
            }
        }
        #endregion

        #region 8. Cache key thay đổi khi video thay đổi
        [Fact]
        public void UnitTest_08_CacheKeyChanges_WhenVideoFileModified()
        {
            string videoPath = Path.Combine(_tempDir, "sample_video.mp4");
            File.WriteAllText(videoPath, "Initial video content chunk 12345");

            string hashInitial = ProjectManager.ComputeVideoHash(videoPath);

            // Thay đổi nội dung tệp video
            Thread.Sleep(20);
            File.AppendAllText(videoPath, " - Append additional video frames 67890");

            string hashModified = ProjectManager.ComputeVideoHash(videoPath);

            Assert.NotEqual(hashInitial, hashModified);
        }
        #endregion

        #region 9. Cache key thay đổi khi subtitle thay đổi
        [Fact]
        public void UnitTest_09_CacheKeyChanges_WhenSubtitleContentModified()
        {
            var track1 = new SubtitleTrack();
            track1.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3), OriginalText = "Hello" });
            string hash1 = ProjectManager.ComputeSubtitlesHash(track1);

            var track2 = new SubtitleTrack();
            track2.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3), OriginalText = "Hello World Updated" });
            string hash2 = ProjectManager.ComputeSubtitlesHash(track2);

            Assert.NotEqual(hash1, hash2);
        }
        #endregion

        #region 10. DPAPI protect/unprotect
        [Fact]
        public void UnitTest_10_Dpapi_ProtectAndUnprotect_Roundtrip()
        {
            string secretKey = "sk-secret-api-key-test-123456789";

            string cipher = SecureStorage.Protect(secretKey);
            Assert.NotEmpty(cipher);
            Assert.NotEqual(secretKey, cipher);

            bool ok = SecureStorage.TryUnprotect(cipher, out string plain, out string? error);
            Assert.True(ok);
            Assert.Null(error);
            Assert.Equal(secretKey, plain);
        }
        #endregion

        #region 11. Config bị hỏng
        [Fact]
        public void UnitTest_11_CorruptedConfig_GracefullyRecoversToDefaults()
        {
            string configPath = SecureStorage.GetConfigFilePath();
            string? backup = File.Exists(configPath) ? File.ReadAllText(configPath) : null;

            try
            {
                // Ghi dữ liệu rác làm hỏng file config
                File.WriteAllText(configPath, "{ CORRUPTED_GARBAGE_JSON !!@@##$$ }");

                // Hệ thống không được crash mà phải trả về default settings an toàn
                var loaded = SecureStorage.LoadSettings();
                Assert.NotNull(loaded);
                Assert.Equal("gpt-4o-mini", loaded.SelectedModel);
            }
            finally
            {
                if (backup != null)
                {
                    File.WriteAllText(configPath, backup);
                }
                else if (File.Exists(configPath))
                {
                    File.Delete(configPath);
                }
            }
        }
        #endregion

        #region 12. API response thiếu field
        [Fact]
        public void UnitTest_12_ApiResponse_MissingChoicesOrContent_ReturnsEmpty()
        {
            // Thiếu choices
            Assert.Empty(OpenAICompatibleProvider.ExtractContentFromResponse("{\"id\": \"test\"}"));

            // Choices là mảng rỗng
            Assert.Empty(OpenAICompatibleProvider.ExtractContentFromResponse("{\"choices\": []}"));

            // Choices thiếu message
            Assert.Empty(OpenAICompatibleProvider.ExtractContentFromResponse("{\"choices\": [{\"index\": 0}]}"));

            // Message thiếu content
            Assert.Empty(OpenAICompatibleProvider.ExtractContentFromResponse("{\"choices\": [{\"message\": {\"role\": \"assistant\"}}]}"));
        }
        #endregion

        #region 13. API trả JSON sai
        [Fact]
        public void UnitTest_13_ApiResponse_InvalidJson_FallsBackToLineParser()
        {
            // AI trả về định dạng văn bản thô dạng dòng: "1: Xin chào\n2: Tạm biệt" thay vì JSON
            string nonJson = @"Đây là bản dịch của bạn:
1: Xin chào buổi sáng.
2: Tạm biệt hẹn gặp lại.
";
            var allowedIds = new HashSet<int> { 1, 2 };
            var dict = OpenAICompatibleProvider.ParseFallbackLines(nonJson, allowedIds);

            Assert.True(dict.ContainsKey(1));
            Assert.True(dict.ContainsKey(2));
            Assert.Contains("Xin chào", dict[1]);
            Assert.Contains("Tạm biệt", dict[2]);
        }
        #endregion

        #region 14. AI trả ID lạ hoặc ID trùng
        [Fact]
        public void UnitTest_14_AiResponse_HallucinatedOrDuplicateIds_FilteredSafely()
        {
            string aiOutput = @"[
                {""id"": 1, ""text"": ""Câu ngắn""},
                {""id"": 1, ""text"": ""Câu một bản dịch đầy đủ hơn""},
                {""id"": 2, ""text"": ""Câu hai chuẩn""},
                {""id"": 999, ""text"": ""ID ảo AI tự bịa ra""}
            ]";

            var allowedIds = new HashSet<int> { 1, 2 };
            var duplicateIds = new List<int>();

            var parsed = OpenAICompatibleProvider.ParseTranslatedJson(aiOutput, allowedIds, duplicateIds);

            Assert.True(parsed.ContainsKey(1));
            Assert.True(parsed.ContainsKey(2));
            Assert.False(parsed.ContainsKey(999), "Phải loại bỏ ID ảo ngoài batch");
            Assert.Contains(1, duplicateIds);
            Assert.Equal("Câu một bản dịch đầy đủ hơn", parsed[1]);
        }
        #endregion

        #region 15. Retry 429/5xx
        [Fact]
        public async Task UnitTest_15_RetryLogic_RetriesOn429And5xx()
        {
            int attempts = 0;
            var mockHandler = new MockHttpMessageHandler(req =>
            {
                attempts++;
                if (attempts == 1)
                {
                    return new HttpResponseMessage((HttpStatusCode)429)
                    {
                        Content = new StringContent("{\"error\": {\"message\": \"Rate limit exceeded\"}}")
                    };
                }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"choices\": [{\"message\": {\"content\": \"[{\\\"id\\\": 1, \\\"text\\\": \\\"Thành công\\\"}]\"}}]}", Encoding.UTF8, "application/json")
                };
            });

            var httpClient = new HttpClient(mockHandler);
            var provider = new OpenAICompatibleProvider(httpClient);

            var items = new List<SubtitleItem> { new SubtitleItem { Index = 1, OriginalText = "Hello" } };
            var result = await provider.TranslateBatchAsync("https://api.openai.com/v1", "test-key", "gpt-4o-mini", "English", items, null, null);

            Assert.True(attempts >= 2, "Hệ thống phải retry khi gặp mã lỗi 429");
            Assert.True(result.ContainsKey(1));
            Assert.Equal("Thành công", result[1]);
        }
        #endregion

        #region 16. Không retry 401/403
        [Fact]
        public async Task UnitTest_16_NoRetryOn_401UnauthorizedAnd403Forbidden()
        {
            int callCount = 0;
            var mockHandler = new MockHttpMessageHandler(req =>
            {
                callCount++;
                return new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent("{\"error\": {\"message\": \"Invalid API key\"}}")
                };
            });

            var httpClient = new HttpClient(mockHandler);
            var provider = new OpenAICompatibleProvider(httpClient);

            var items = new List<SubtitleItem> { new SubtitleItem { Index = 1, OriginalText = "Hello" } };

            await Assert.ThrowsAsync<ApiAuthenticationException>(async () =>
            {
                await provider.TranslateBatchAsync("https://api.openai.com/v1", "bad-key", "gpt-4o-mini", "English", items, null, null);
            });

            Assert.Equal(1, callCount); // Không được phép retry
        }
        #endregion

        #region 17. TTS cancellation
        [Fact]
        public async Task UnitTest_17_Tts_Cancellation_TerminatesProcessAndCleansUpWav()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel(); // Đã hủy ngay từ đầu

            var engine = new PiperTtsEngine();
            string outWav = Path.Combine(_tempDir, "cancelled.wav");

            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            {
                await engine.SynthesizeAsync("Xin chào", outWav, "vi_VN-vais1000-medium", 1.0, cts.Token);
            });

            Assert.False(File.Exists(outWav), "Tệp WAV chưa hoàn thành phải được dọn dẹp khi bị hủy");
        }
        #endregion

        #region 18. TTS process failure
        [Fact]
        public async Task UnitTest_18_Tts_ProcessFailure_MarksFailedWithoutCrashing()
        {
            var mockSelective = new MockSelectiveTtsEngine();
            mockSelective.FailOnTexts.Add("Câu này sẽ lỗi");

            var batchService = new TtsBatchService(mockSelective);
            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, TranslatedText = "Câu này sẽ lỗi" });

            string videoPath = Path.Combine(_tempDir, "video.mp4");
            File.WriteAllText(videoPath, "VIDEO");

            var settings = new AppSettings { SelectedVoice = "mock" };

            // Gọi synthesize track
            var progress = new Progress<TtsProgress>();
            await batchService.GenerateAudioForTrackAsync(videoPath, track, settings, progress: progress);

            Assert.Equal(AudioSynthesisStatus.Failed, track.Items[0].AudioStatus);
        }
        #endregion

        #region 19. Wav header lỗi
        [Fact]
        public void UnitTest_19_WavHeader_CorruptedMagicBytes_ReturnsZeroDuration()
        {
            string corruptedWav = Path.Combine(_tempDir, "corrupted.wav");
            // Ghi 60 bytes không có header RIFF/WAVE
            File.WriteAllBytes(corruptedWav, new byte[60]);

            var duration = WavAudioHelper.GetWavDuration(corruptedWav);
            Assert.Equal(TimeSpan.Zero, duration);
        }
        #endregion

        #region 20. Audio duration bằng 0
        [Fact]
        public void UnitTest_20_AudioDuration_ZeroByteOrEmptyFile_ReturnsZeroDuration()
        {
            string emptyWav = Path.Combine(_tempDir, "empty.wav");
            File.WriteAllBytes(emptyWav, Array.Empty<byte>());

            var duration = WavAudioHelper.GetWavDuration(emptyWav);
            Assert.Equal(TimeSpan.Zero, duration);

            var (pcm, channels, sr, bps) = WavAudioHelper.ReadWavPcmData(emptyWav);
            Assert.Null(pcm);
        }
        #endregion

        #region 21. Smart speech rate
        [Fact]
        public void UnitTest_21_SmartSpeechRate_CalculatesExpectedAdjustment()
        {
            // Câu dài 12 từ trong slot ngắn 1.8 giây -> Cần tự động tăng tốc độ đọc
            string longText = "Hôm nay chúng ta sẽ cùng nhau khám phá một tính năng vô cùng đặc biệt.";
            TimeSpan tightSlot = TimeSpan.FromSeconds(1.8);

            double rate = WavAudioHelper.CalculateSmartSpeechRate(longText, tightSlot, baseRate: 1.0, maxAutoRate: 1.25);

            Assert.True(rate > 1.0, "Tốc độ phải được tăng lên khi slot ngắn");
            Assert.True(rate <= 1.25, "Tốc độ không được vượt quá maxAutoRate (1.25x)");
        }
        #endregion
    }
}
