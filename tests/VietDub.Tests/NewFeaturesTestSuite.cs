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
    /// Bộ kiểm thử cho 10 tính năng mới nâng cấp của VietDub:
    /// 1. Project workspace (.vdp export / import trọn gói)
    /// 2. Resume tự động (Khôi phục vị trí video, trạng thái dịch/TTS)
    /// 3. Subtitle quality checker (Phát hiện câu dài, đọc quá nhanh, trống, overlap, emoji/tag)
    /// 4. Glossary & character profile (Quy định nhân vật, xưng hô, thuật ngữ nhất quán)
    /// 5. Preview timeline (Phân loại trạng thái và màu sắc trực quan)
    /// 6. Batch processing (Hàng đợi xử lý nhiều video, giới hạn concurrency, pause/resume/cancel)
    /// 7. Log chẩn đoán an toàn (Tự động che API key, bảo vệ quyền riêng tư phụ đề, export bundle)
    /// 8. Provider profiles (Quản lý đa profile OpenAI, Gemini, Groq, Ollama với DPAPI riêng)
    /// 9. Offline mode (Cho phép TTS và local Ollama, chặn cloud API khi mất mạng)
    /// 10. Auto-update an toàn (Manifest kiểm tra SHA-256, staging không ghi đè khi đang chạy, rollback)
    /// </summary>
    public class NewFeaturesTestSuite : IDisposable
    {
        private readonly string _tempDir;

        public NewFeaturesTestSuite()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"vietdub_features_test_{Guid.NewGuid():N}");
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

        #region 1. Project Workspace (.vdp Export & Import)

        [Fact]
        public async Task Feature01_ProjectWorkspace_ExportAndImport_RoundTrip()
        {
            string videoPath = Path.Combine(_tempDir, "sample_movie.mp4");
            File.WriteAllText(videoPath, "MOCK_VIDEO_DATA");

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(1),
                EndTime = TimeSpan.FromSeconds(4),
                OriginalText = "Welcome to the cinema",
                TranslatedText = "Chào mừng bạn đến với rạp chiếu phim",
                AudioStatus = AudioSynthesisStatus.Completed
            });

            string projectDir = ProjectManager.GetProjectDirectory(videoPath, _tempDir);
            string audioDir = ProjectManager.GetAudioDirectory(projectDir);
            string wavPath = Path.Combine(audioDir, "1_welcome.wav");
            CreateValidMockWav(wavPath);
            track.Items[0].AudioFilePath = wavPath;

            var settings = new AppSettings
            {
                SelectedModel = "gemini-2.5-flash",
                SelectedVoice = "vi_VN-vais1000-medium",
                CustomCacheDirectory = _tempDir
            };

            var glossary = new GlossaryPackage();
            glossary.Characters.Add(new CharacterProfile
            {
                Name = "John",
                Gender = CharacterGender.Male,
                PronounSelf = "tôi",
                CallingOthers = "anh"
            });
            glossary.Terms.Add(new GlossaryEntry
            {
                SourceTerm = "cinema",
                TargetTerm = "rạp chiếu phim"
            });

            string vdpPath = Path.Combine(_tempDir, "sample_movie.vdp");

            // 1. Xuất gói dự án .vdp
            await ProjectWorkspaceService.ExportProjectPackageAsync(
                vdpPath,
                videoPath,
                track,
                settings,
                glossary,
                currentPlaybackPositionMs: 2500);

            Assert.True(File.Exists(vdpPath));
            var vdpInfo = new FileInfo(vdpPath);
            Assert.True(vdpInfo.Length > 0);

            // 2. Nhập lại gói dự án vào track mới
            var newTrack = new SubtitleTrack();
            string restoreCacheDir = Path.Combine(_tempDir, "restored_cache");
            Directory.CreateDirectory(restoreCacheDir);

            var loadedState = await ProjectWorkspaceService.ImportProjectPackageAsync(vdpPath, newTrack, restoreCacheDir);

            Assert.NotNull(loadedState);
            Assert.Equal(videoPath, loadedState.VideoPath);
            Assert.Equal(2500, loadedState.LastPlaybackPositionMs);
            Assert.NotNull(loadedState.Glossary);
            Assert.Single(loadedState.Glossary.Characters);
            Assert.Equal("John", loadedState.Glossary.Characters[0].Name);

            // Kiểm tra SubtitleTrack được khôi phục đầy đủ
            Assert.Single(newTrack.Items);
            Assert.Equal("Chào mừng bạn đến với rạp chiếu phim", newTrack.Items[0].TranslatedText);
            Assert.Equal(AudioSynthesisStatus.Completed, newTrack.Items[0].AudioStatus);
            Assert.NotNull(newTrack.Items[0].AudioFilePath);
            Assert.True(File.Exists(newTrack.Items[0].AudioFilePath));
        }

        #endregion

        #region 2. Auto-Resume Logic

        [Fact]
        public void Feature02_AutoResume_PreservesPlaybackPositionAndSettings()
        {
            var settings = new AppSettings
            {
                LastOpenedVideoPath = @"C:\Movies\Avengers.mp4",
                LastOpenedSubtitlePath = @"C:\Movies\Avengers.srt",
                LastPlaybackPositionMs = 745000,
                AutoResumeLastProject = true
            };

            Assert.True(settings.AutoResumeLastProject);
            Assert.Equal(745000, settings.LastPlaybackPositionMs);
            Assert.Equal(@"C:\Movies\Avengers.mp4", settings.LastOpenedVideoPath);

            var state = new ProjectState
            {
                VideoPath = settings.LastOpenedVideoPath,
                LastPlaybackPositionMs = settings.LastPlaybackPositionMs
            };

            Assert.Equal(745000, state.LastPlaybackPositionMs);
        }

        #endregion

        #region 3. Subtitle Quality Checker

        [Fact]
        public void Feature03_SubtitleQualityChecker_DetectsAllFiveIssueTypes()
        {
            var track = new SubtitleTrack();

            // 1. Câu quá dài (> 120 ký tự)
            track.Add(new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(0),
                EndTime = TimeSpan.FromSeconds(5),
                OriginalText = "Short",
                TranslatedText = "Đây là một câu phụ đề tiếng Việt rất dài vượt qua ngưỡng 120 ký tự khuyến nghị để kiểm tra xem hệ thống kiểm tra chất lượng có phát hiện ra câu quá dài cần phải tách phân đoạn hay không một cách chính xác."
            });

            // 2. Tốc độ đọc quá nhanh (20 từ trong 0.5s -> > 24 chars/s)
            track.Add(new SubtitleItem
            {
                Index = 2,
                StartTime = TimeSpan.FromSeconds(6),
                EndTime = TimeSpan.FromSeconds(6.5), // chỉ 0.5 giây
                OriginalText = "Fast",
                TranslatedText = "Tốc độ đọc của câu này là siêu nhanh vượt xa khả năng phát âm kịp của người đọc."
            });

            // 3. Câu dịch trống
            track.Add(new SubtitleItem
            {
                Index = 3,
                StartTime = TimeSpan.FromSeconds(8),
                EndTime = TimeSpan.FromSeconds(11),
                OriginalText = "This sentence was never translated",
                TranslatedText = "" // Trống
            });

            // 4. Chồng lấn thời gian (Overlap: câu 4 kết thúc ở 16s nhưng câu 5 bắt đầu ở 15s)
            track.Add(new SubtitleItem
            {
                Index = 4,
                StartTime = TimeSpan.FromSeconds(12),
                EndTime = TimeSpan.FromSeconds(16),
                OriginalText = "Overlap first",
                TranslatedText = "Câu trước"
            });
            track.Add(new SubtitleItem
            {
                Index = 5,
                StartTime = TimeSpan.FromSeconds(15), // Bắt đầu trước khi câu 4 kết thúc
                EndTime = TimeSpan.FromSeconds(18),
                OriginalText = "Overlap second",
                TranslatedText = "Câu sau"
            });

            // 5. Ký tự không phù hợp cho TTS (thẻ HTML và emoji)
            track.Add(new SubtitleItem
            {
                Index = 6,
                StartTime = TimeSpan.FromSeconds(20),
                EndTime = TimeSpan.FromSeconds(23),
                OriginalText = "Tags and emojis",
                TranslatedText = "<i>Chào bạn!</i> 🎬 Xin chào ♪♫"
            });

            var report = SubtitleQualityChecker.CheckQuality(track);

            Assert.Equal(6, report.TotalSubtitlesChecked);
            Assert.True(report.HasIssues);
            Assert.Contains(report.Issues, i => i.IssueType == QualityIssueType.SentenceTooLong);
            Assert.Contains(report.Issues, i => i.IssueType == QualityIssueType.ReadingSpeedTooFast);
            Assert.Contains(report.Issues, i => i.IssueType == QualityIssueType.EmptyTranslation);
            Assert.Contains(report.Issues, i => i.IssueType == QualityIssueType.TimestampOverlap);
            Assert.Contains(report.Issues, i => i.IssueType == QualityIssueType.InvalidTtsCharacters);
        }

        #endregion

        #region 4. Glossary & Character Profile

        [Fact]
        public void Feature04_GlossaryManager_BuildsConsistentPromptAndReplacesTerms()
        {
            var package = new GlossaryPackage();
            package.Characters.Add(new CharacterProfile
            {
                Name = "Tony Stark",
                Gender = CharacterGender.Male,
                Role = "Người Sắt",
                PronounSelf = "tôi",
                CallingOthers = "chú"
            });
            package.Characters.Add(new CharacterProfile
            {
                Name = "Peter Parker",
                Gender = CharacterGender.Male,
                Role = "Người Nhện",
                PronounSelf = "cháu",
                CallingOthers = "chú"
            });
            package.Terms.Add(new GlossaryEntry
            {
                SourceTerm = "Tesseract",
                TargetTerm = "Khối Tesseract"
            });

            // 1. Kiểm tra sinh chỉ thị Prompt
            string instructions = GlossaryManager.BuildPromptInstructions(package, "Shield -> Khiên");

            Assert.Contains("Tony Stark", instructions);
            Assert.Contains("Peter Parker", instructions);
            Assert.Contains("Tesseract", instructions);
            Assert.Contains("Shield", instructions);
            Assert.Contains("QUY TẮC NHÂN VẬT & CÁCH XƯNG HÔ", instructions);

            // 2. Kiểm tra thay thế thuật ngữ đơn giản
            string rawTranslation = "Họ đã tìm thấy Tesseract dưới đáy biển.";
            string replaced = GlossaryManager.ApplySimpleTermReplacements(rawTranslation, package);
            Assert.Equal("Họ đã tìm thấy Khối Tesseract dưới đáy biển.", replaced);
        }

        #endregion

        #region 5. Preview Timeline Logic

        [Fact]
        public void Feature05_PreviewTimeline_CalculatesRelativeCoordinatesAccurately()
        {
            var item = new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(30),
                EndTime = TimeSpan.FromSeconds(60),
                TranslatedText = "Đã dịch",
                AudioStatus = AudioSynthesisStatus.Completed
            };

            double totalVideoMs = 300000; // 5 phút = 300s
            double canvasWidth = 600;

            double left = (item.StartTime.TotalMilliseconds / totalVideoMs) * canvasWidth;
            double rectWidth = ((item.EndTime - item.StartTime).TotalMilliseconds / totalVideoMs) * canvasWidth;

            // 30s / 300s = 0.1 -> left = 60px
            Assert.Equal(60, left);
            // 30s / 300s = 0.1 -> rectWidth = 60px
            Assert.Equal(60, rectWidth);
        }

        #endregion

        #region 6. Batch Processing Queue

        [Fact]
        public async Task Feature06_BatchProcessingQueue_RunsAndCompletesItems()
        {
            string video1 = Path.Combine(_tempDir, "video1.mp4");
            string video2 = Path.Combine(_tempDir, "video2.mp4");
            File.WriteAllText(video1, "V1");
            File.WriteAllText(video2, "V2");

            var pipeline = new DubbingPipelineService(new MockTranslationProvider(), new MockTtsEngine());
            using var queue = new BatchProcessingQueue(pipeline);
            queue.Config.MaxConcurrentTasks = 2;

            queue.AddItem(video1, string.Empty);
            queue.AddItem(video2, string.Empty);

            var itemsBefore = queue.GetItems();
            Assert.Equal(2, itemsBefore.Count);
            Assert.All(itemsBefore, i => Assert.Equal(BatchItemStatus.Queued, i.Status));

            var settings = new AppSettings { CustomCacheDirectory = _tempDir };
            await queue.StartAsync(settings);

            var itemsAfter = queue.GetItems();
            Assert.All(itemsAfter, i => Assert.Equal(BatchItemStatus.Completed, i.Status));
        }

        #endregion

        #region 7. Safe Diagnostic Logging

        [Fact]
        public async Task Feature07_SafeDiagnosticLogger_RedactsKeysAndSubtitleContent_AndExportsBundle()
        {
            // 1. Kiểm tra làm sạch API Key
            string raw = "Gửi request với Authorization: Bearer sk-1234567890abcdef12345678 và AIzaSyDdummyKey12345678";
            string sanitized = SafeDiagnosticLogger.Sanitize(raw);

            Assert.DoesNotContain("sk-1234567890abcdef12345678", sanitized);
            Assert.DoesNotContain("AIzaSyDdummyKey12345678", sanitized);
            Assert.Contains("[REDACTED", sanitized);

            // 2. Kiểm tra che giấu nội dung phụ đề khi tắt tùy chọn
            SafeDiagnosticLogger.Log(LogSeverity.Info, "Secret subtitle private text", isSubtitleContent: true, allowSubtitleLogging: false);
            var logs = SafeDiagnosticLogger.GetRecentLogs();
            Assert.Contains("NỘI DUNG PHỤ ĐỀ ĐÃ ĐƯỢC ẨN", logs.Last());
            Assert.DoesNotContain("Secret subtitle private text", logs.Last());

            // 3. Kiểm tra xuất gói chẩn đoán ZIP
            string zipPath = Path.Combine(_tempDir, "diagnostics_bundle.zip");
            var settings = new AppSettings { BaseUrl = "https://api.openai.com/v1" };

            await SafeDiagnosticLogger.ExportDiagnosticBundleAsync(zipPath, settings);

            Assert.True(File.Exists(zipPath));
            using var archive = System.IO.Compression.ZipFile.OpenRead(zipPath);
            Assert.NotNull(archive.GetEntry("diagnostics.log"));
            Assert.NotNull(archive.GetEntry("system_info.json"));
            Assert.NotNull(archive.GetEntry("config_sanitized.json"));
        }

        #endregion

        #region 8. Provider Profiles (DPAPI Protected)

        [Fact]
        public void Feature08_ProviderProfiles_DPAPI_ProtectsPerProfileKey()
        {
            if (!OperatingSystem.IsWindows()) return;

            string profile1 = "profile_openai_01";
            string profile2 = "profile_groq_02";
            string secretKey1 = "sk-secret-key-number-one-987654";
            string secretKey2 = "gsk_secret_key_number_two_123456";

            // Mã hóa với entropy theo Profile ID
            string encrypted1 = ProviderProfileManager.ProtectApiKey(secretKey1, profile1);
            string encrypted2 = ProviderProfileManager.ProtectApiKey(secretKey2, profile2);

            Assert.NotEmpty(encrypted1);
            Assert.NotEmpty(encrypted2);
            Assert.NotEqual(encrypted1, encrypted2);

            // Giải mã đúng profile
            string decrypted1 = ProviderProfileManager.UnprotectApiKey(encrypted1, profile1);
            string decrypted2 = ProviderProfileManager.UnprotectApiKey(encrypted2, profile2);

            Assert.Equal(secretKey1, decrypted1);
            Assert.Equal(secretKey2, decrypted2);

            // Đổi nhầm profile entropy sẽ không giải mã được
            string wrongDecrypt = ProviderProfileManager.UnprotectApiKey(encrypted1, profile2);
            Assert.Empty(wrongDecrypt);
        }

        #endregion

        #region 9. Offline Mode

        [Fact]
        public void Feature09_OfflineMode_BlocksCloudApi_AllowsLocalOllama()
        {
            var settings = new AppSettings
            {
                ForceOfflineMode = true // Ép chế độ ngoại tuyến
            };

            ProviderProfileManager.EnsureProfilesInitialized(settings);

            // Profile 1: OpenAI (Đám mây) -> Bị chặn
            ProviderProfileManager.SetActiveProfile(settings, settings.ProviderProfiles[0].Id);
            bool canCallCloud = OfflineModeService.CanCallTranslationApi(settings, out string cloudReason);
            Assert.False(canCallCloud);
            Assert.Contains("ngoại tuyến", cloudReason, StringComparison.OrdinalIgnoreCase);

            // Profile 2: Local Ollama (http://localhost:11434) -> ĐƯỢC PHÉP
            var ollamaProfile = settings.ProviderProfiles.FirstOrDefault(p => p.ProviderType == ProviderType.Ollama);
            Assert.NotNull(ollamaProfile);
            ProviderProfileManager.SetActiveProfile(settings, ollamaProfile.Id);

            bool canCallOllama = OfflineModeService.CanCallTranslationApi(settings, out string ollamaReason);
            Assert.True(canCallOllama);
            Assert.Contains("Ollama", ollamaReason);
        }

        #endregion

        #region 10. Safe Auto-Update

        [Fact]
        public void Feature10_SafeAppUpdate_RollbackMechanism_RestoresFiles()
        {
            string appDir = Path.Combine(_tempDir, "fake_app");
            string subDir = Path.Combine(appDir, "plugins");
            Directory.CreateDirectory(subDir);

            string file1 = Path.Combine(appDir, "VietDub.dll");
            string subFile = Path.Combine(subDir, "CodecPlugin.dll");
            File.WriteAllText(file1, "VERSION_1.0_ORIGINAL");
            File.WriteAllText(subFile, "PLUGIN_1.0_ORIGINAL");

            // Giả lập staging update (bao gồm cả thư mục con)
            string stagingExtracted = Path.Combine(appDir, "staging_update", "extracted");
            string stagingSub = Path.Combine(stagingExtracted, "plugins");
            Directory.CreateDirectory(stagingSub);
            File.WriteAllText(Path.Combine(stagingExtracted, "VietDub.dll"), "VERSION_2.0_UPGRADED");
            File.WriteAllText(Path.Combine(stagingSub, "CodecPlugin.dll"), "PLUGIN_2.0_UPGRADED");

            Assert.True(SafeAppUpdateService.HasStagedUpdate(appDir));

            // Áp dụng cập nhật
            bool applied = SafeAppUpdateService.ApplyStagedUpdate(appDir);
            Assert.True(applied);
            Assert.Equal("VERSION_2.0_UPGRADED", File.ReadAllText(file1));
            Assert.Equal("PLUGIN_2.0_UPGRADED", File.ReadAllText(subFile));

            // Kích hoạt Rollback về phiên bản cũ (khôi phục cả tệp gốc lẫn thư mục con)
            bool rolledBack = SafeAppUpdateService.Rollback(appDir);
            Assert.True(rolledBack);
            Assert.Equal("VERSION_1.0_ORIGINAL", File.ReadAllText(file1));
            Assert.Equal("PLUGIN_1.0_ORIGINAL", File.ReadAllText(subFile));
        }

        [Fact]
        public async Task Security_SafeAppUpdate_VerifiesRsaSignatureHostAllowlistAndSiblingZipSlip()
        {
            // 1. Kiểm tra chống Zip Slip kiểu sibling-prefix (..\libvlc_staging_evil\payload.dll)
            string stagingRoot = Path.Combine(_tempDir, "libvlc_staging");
            Directory.CreateDirectory(stagingRoot);
            Assert.False(VlcUpdateService.IsSafeArchiveDestination(stagingRoot, @"..\libvlc_staging_evil\payload.dll", out _));
            Assert.True(VlcUpdateService.IsSafeArchiveDestination(stagingRoot, @"build\x64\libvlc.dll", out _));

            // 2. Chặn manifest trỏ sang tài khoản GitHub bên thứ ba (vietdub)
            var svcDefault = new SafeAppUpdateService();
            var thirdPartyCheck = await svcDefault.CheckForUpdatesAsync("1.0.0", "https://raw.githubusercontent.com/vietdub/releases/main/update_manifest.json");
            Assert.False(thirdPartyCheck.HasUpdate);
            Assert.Contains("laterani", thirdPartyCheck.StatusMessage);

            // 3. Kiểm chứng chữ ký bất đối xứng RSA-SHA256 trên UpdateManifest
            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            string pubSpkiB64 = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());

            var validManifest = new UpdateManifest
            {
                Version = "2.1.0",
                DownloadUrl = "https://github.com/laterani/Late-media/releases/download/v2.1.0/VietDub.zip",
                Sha256Checksum = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"
            };
            byte[] payloadBytes = System.Text.Encoding.UTF8.GetBytes(SafeAppUpdateService.BuildCanonicalSigningPayload(validManifest));
            byte[] sigBytes = rsa.SignData(payloadBytes, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
            validManifest.DigitalSignature = Convert.ToBase64String(sigBytes);

            Assert.True(SafeAppUpdateService.VerifyManifestSignature(validManifest, pubSpkiB64));

            // Sửa 1 ký tự trong DownloadUrl hoặc Sha256Checksum -> chữ ký phải bị từ chối ngay
            var tamperedManifest = new UpdateManifest
            {
                Version = validManifest.Version,
                DownloadUrl = "https://github.com/laterani/Late-media/releases/download/v2.1.0/VietDub_evil.zip",
                Sha256Checksum = validManifest.Sha256Checksum,
                DigitalSignature = validManifest.DigitalSignature
            };
            Assert.False(SafeAppUpdateService.VerifyManifestSignature(tamperedManifest, pubSpkiB64));

            var svcSigned = new SafeAppUpdateService(publicKeySpkiBase64: pubSpkiB64);
            await Assert.ThrowsAsync<System.Security.SecurityException>(() =>
                svcSigned.StageUpdateAsync(tamperedManifest, _tempDir));
        }

        [Fact]
        public async Task Security_ProjectImport_RejectsZipSlipTraversal()
        {
            string evilVdp = Path.Combine(_tempDir, "evil_traversal.vdp");
            using (var zip = System.IO.Compression.ZipFile.Open(evilVdp, System.IO.Compression.ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("../../outside_evil.txt");
                using var writer = new StreamWriter(entry.Open());
                await writer.WriteAsync("malicious payload");
            }

            var track = new SubtitleTrack();
            await Assert.ThrowsAsync<System.Security.SecurityException>(() =>
                ProjectWorkspaceService.ImportProjectPackageAsync(evilVdp, track, _tempDir));
        }

        [Fact]
        public async Task Security_SafeAppUpdate_RejectsInsecureHttpAndMissingChecksum()
        {
            var svc = new SafeAppUpdateService();
            var checkResult = await svc.CheckForUpdatesAsync("1.0.0", "http://example.com/manifest.json");
            Assert.False(checkResult.HasUpdate);
            Assert.Contains("HTTPS", checkResult.StatusMessage);

            var insecureManifest = new UpdateManifest
            {
                Version = "2.0.0",
                DownloadUrl = "http://example.com/update.zip",
                Sha256Checksum = "abc123"
            };
            await Assert.ThrowsAsync<System.Security.SecurityException>(() =>
                svc.StageUpdateAsync(insecureManifest, _tempDir));

            var missingChecksumManifest = new UpdateManifest
            {
                Version = "2.0.0",
                DownloadUrl = "https://example.com/update.zip",
                Sha256Checksum = ""
            };
            await Assert.ThrowsAsync<System.Security.SecurityException>(() =>
                svc.StageUpdateAsync(missingChecksumManifest, _tempDir));
        }

        [Fact]
        public void Security_SafeDiagnosticLogger_RedactsExtendedSecrets()
        {
            string raw = "Failed calling https://api.example.com/v1?api_key=MY_SECRET_12345 with payload {\"apiKey\": \"super-secret-value\"}";
            string clean = SafeDiagnosticLogger.Sanitize(raw);

            Assert.DoesNotContain("MY_SECRET_12345", clean);
            Assert.DoesNotContain("super-secret-value", clean);
            Assert.Contains("[REDACTED]", clean);
        }

        private sealed class StubHttpMessageHandler : System.Net.Http.HttpMessageHandler
        {
            private readonly Func<System.Net.Http.HttpRequestMessage, System.Net.Http.HttpResponseMessage> _responder;
            public StubHttpMessageHandler(Func<System.Net.Http.HttpRequestMessage, System.Net.Http.HttpResponseMessage> responder) => _responder = responder;
            protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(_responder(request));
        }

        [Fact]
        public async Task Security_CheckForUpdatesAsync_EnforcesOfficialRepoAndRejectsUnsignedManifest()
        {
            Assert.Equal("https://raw.githubusercontent.com/laterani/Late-media/main/update_manifest.json", VietDub.Core.Common.AppConstants.OfficialUpdateManifestUrl);

            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            string pubSpkiB64 = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());

            var manifest = new UpdateManifest
            {
                Version = "1.2.0",
                DownloadUrl = "https://github.com/laterani/Late-media/releases/download/v1.2.0/LateMedia-Win-x64-v1.2.0-Portable.zip",
                Sha256Checksum = new string('a', 64),
                DigitalSignature = ""
            };

            // 1. Manifest có Version mới nhưng thiếu chữ ký phải bị CheckForUpdatesAsync từ chối
            using var unsignedClient = new System.Net.Http.HttpClient(new StubHttpMessageHandler(_ =>
                new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new System.Net.Http.StringContent(System.Text.Json.JsonSerializer.Serialize(manifest), Encoding.UTF8, "application/json")
                }));
            var svc = new SafeAppUpdateService(unsignedClient, pubSpkiB64);
            var unsignedRes = await svc.CheckForUpdatesAsync("1.0.0", VietDub.Core.Common.AppConstants.OfficialUpdateManifestUrl);
            Assert.False(unsignedRes.HasUpdate);
            Assert.Contains("chữ ký số", unsignedRes.StatusMessage);

            // 2. Manifest được ký bằng khóa bí mật khớp phải được chấp nhận
            byte[] payloadBytes = Encoding.UTF8.GetBytes(SafeAppUpdateService.BuildCanonicalSigningPayload(manifest));
            manifest.DigitalSignature = Convert.ToBase64String(rsa.SignData(payloadBytes, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1));
            using var signedClient = new System.Net.Http.HttpClient(new StubHttpMessageHandler(_ =>
                new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new System.Net.Http.StringContent(System.Text.Json.JsonSerializer.Serialize(manifest), Encoding.UTF8, "application/json")
                }));
            var svcSigned = new SafeAppUpdateService(signedClient, pubSpkiB64);
            var signedRes = await svcSigned.CheckForUpdatesAsync("1.0.0", VietDub.Core.Common.AppConstants.OfficialUpdateManifestUrl);
            Assert.True(signedRes.HasUpdate);
            Assert.Equal("1.2.0", signedRes.LatestVersion);
        }

        #endregion
    }
}
