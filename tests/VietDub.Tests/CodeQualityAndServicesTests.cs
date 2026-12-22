using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Common;
using VietDub.Core.Models;
using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    public class CodeQualityAndServicesTests
    {
        #region 1. PathSecurityValidator Tests

        [Fact]
        public void PathSecurityValidator_RejectsNullBytesAndEmptyPaths()
        {
            Assert.False(PathSecurityValidator.TryValidateAndCanonicalize(null, null, out _));
            Assert.False(PathSecurityValidator.TryValidateAndCanonicalize("", null, out _));
            Assert.False(PathSecurityValidator.TryValidateAndCanonicalize("   ", null, out _));
            Assert.False(PathSecurityValidator.TryValidateAndCanonicalize("test\0injection.txt", null, out _));
        }

        [Fact]
        public void PathSecurityValidator_EnforcesAllowedBaseDirectory_RejectsTraversal()
        {
            string baseDir = Path.Combine(Path.GetTempPath(), "VietDubAllowedRoot");
            Directory.CreateDirectory(baseDir);

            try
            {
                string safeFile = Path.Combine(baseDir, "file.txt");
                Assert.True(PathSecurityValidator.TryValidateAndCanonicalize(safeFile, baseDir, out string canonicalSafe));
                Assert.StartsWith(baseDir, canonicalSafe, StringComparison.OrdinalIgnoreCase);

                // Thử tấn công Directory Traversal vượt ra ngoài baseDir
                string maliciousPath = Path.Combine(baseDir, "..", "escaped.txt");
                Assert.False(PathSecurityValidator.TryValidateAndCanonicalize(maliciousPath, baseDir, out _));
            }
            finally
            {
                if (Directory.Exists(baseDir))
                {
                    try { Directory.Delete(baseDir, true); } catch { }
                }
            }
        }

        [Fact]
        public void PathSecurityValidator_SanitizeFileName_RemovesIllegalCharacters()
        {
            string unsafeName = @"my:video*title?with/illegal\chars|and<tags>.mp4";
            string sanitized = PathSecurityValidator.SanitizeFileName(unsafeName);

            Assert.DoesNotContain(":", sanitized);
            Assert.DoesNotContain("*", sanitized);
            Assert.DoesNotContain("?", sanitized);
            Assert.DoesNotContain("/", sanitized);
            Assert.DoesNotContain(@"\", sanitized);
            Assert.DoesNotContain("|", sanitized);
            Assert.DoesNotContain("<", sanitized);
            Assert.DoesNotContain(">", sanitized);
        }

        #endregion

        #region 2. AppConstants Tests

        [Fact]
        public void AppConstants_HasValidCentralizedValues()
        {
            Assert.False(string.IsNullOrWhiteSpace(AppConstants.CurrentAppVersion));
            Assert.Equal("1.0.0", AppConstants.CurrentAppVersion);
            Assert.Equal(2, AppConstants.ProjectSchemaVersion);
            Assert.Equal(".vdp", AppConstants.ProjectPackageExtension);
            Assert.True(AppConstants.MaxRecommendedSentenceLength > 0);
            Assert.True(AppConstants.DefaultHttpTimeoutSeconds > 0);
            Assert.True(AppConstants.DefaultMaxApiRetries >= 1);
            Assert.True(AppConstants.MaxSpeechSpeedSmoothingRatio >= 1.0);
        }

        #endregion

        #region 3. SafeDiagnosticLogger Tests

        [Fact]
        public void SafeDiagnosticLogger_LogsAllFourLevels_AndSanitizesSecrets()
        {
            // Kiểm tra sanitize tất cả các loại bí mật
            string rawMessage = "Bearer sk-proj-1234567890abcdef and AIzaSyD1234567890abcdef and gsk_1234567890abcdef";
            string sanitized = SafeDiagnosticLogger.Sanitize(rawMessage);

            Assert.DoesNotContain("sk-proj-1234567890abcdef", sanitized);
            Assert.DoesNotContain("AIzaSyD1234567890abcdef", sanitized);
            Assert.DoesNotContain("gsk_1234567890abcdef", sanitized);
            Assert.Contains("[REDACTED", sanitized);

            // Ghi log ở 4 cấp độ
            SafeDiagnosticLogger.Debug("Kiểm tra cấp độ Debug");
            SafeDiagnosticLogger.Information("Kiểm tra cấp độ Information");
            SafeDiagnosticLogger.Warning("Kiểm tra cấp độ Warning", new InvalidOperationException("Cảnh báo test"));
            SafeDiagnosticLogger.Error("Kiểm tra cấp độ Error", new Exception("Lỗi test"));

            var recentLogs = SafeDiagnosticLogger.GetRecentLogs();
            Assert.Contains(recentLogs, l => l.Contains("[Debug]"));
            Assert.Contains(recentLogs, l => l.Contains("[Information]"));
            Assert.Contains(recentLogs, l => l.Contains("[Warning]"));
            Assert.Contains(recentLogs, l => l.Contains("[Error]"));
        }

        #endregion

        #region 4. SubtitleEditingService Tests

        [Fact]
        public void SubtitleEditingService_ApplyTimeShift_ShiftsCorrectly()
        {
            var service = new SubtitleEditingService();
            var items = new List<SubtitleItem>
            {
                new() { Index = 1, StartTime = TimeSpan.FromSeconds(2), EndTime = TimeSpan.FromSeconds(4) }
            };

            service.ApplyTimeShift(items, TimeSpan.FromMilliseconds(500));
            Assert.Equal(TimeSpan.FromSeconds(2.5), items[0].StartTime);
            Assert.Equal(TimeSpan.FromSeconds(4.5), items[0].EndTime);

            // Thử lùi quá 0s -> tự kẹp tại 0s
            service.ApplyTimeShift(items, TimeSpan.FromSeconds(-5));
            Assert.Equal(TimeSpan.Zero, items[0].StartTime);
            Assert.True(items[0].EndTime > TimeSpan.Zero);
        }

        [Fact]
        public void SubtitleEditingService_MergeAndSplit_RoundTrip()
        {
            var service = new SubtitleEditingService();
            var items = new List<SubtitleItem>
            {
                new() { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3), OriginalText = "Hello", TranslatedText = "Xin chào" },
                new() { Index = 2, StartTime = TimeSpan.FromSeconds(3), EndTime = TimeSpan.FromSeconds(5), OriginalText = "world", TranslatedText = "thế giới" }
            };

            // 1. Gộp 2 câu
            var merged = service.MergeItems(items, items.Take(2).ToList());
            Assert.NotNull(merged);
            Assert.Single(items);
            Assert.Equal(TimeSpan.FromSeconds(1), items[0].StartTime);
            Assert.Equal(TimeSpan.FromSeconds(5), items[0].EndTime);
            Assert.Equal("Hello world", items[0].OriginalText);
            Assert.Equal("Xin chào thế giới", items[0].TranslatedText);

            // 2. Tách lại câu
            var splitResult = service.SplitItem(items, items[0]);
            Assert.NotNull(splitResult);
            Assert.Equal(2, items.Count);
            Assert.Equal(1, items[0].Index);
            Assert.Equal(2, items[1].Index);
            Assert.Equal(TimeSpan.FromSeconds(1), items[0].StartTime);
            Assert.Equal(TimeSpan.FromSeconds(3), items[0].EndTime);
            Assert.Equal(TimeSpan.FromSeconds(3), items[1].StartTime);
            Assert.Equal(TimeSpan.FromSeconds(5), items[1].EndTime);
        }

        [Fact]
        public void SubtitleEditingService_FindAndReplace_WorksAccurately()
        {
            var service = new SubtitleEditingService();
            var items = new List<SubtitleItem>
            {
                new() { Index = 1, OriginalText = "Good morning", TranslatedText = "Chào buổi sáng" },
                new() { Index = 2, OriginalText = "Good night", TranslatedText = "Chúc ngủ ngon" }
            };

            int foundIndex = service.FindNext(items, "night", startIndex: 0, matchCase: false, searchOriginal: true);
            Assert.Equal(1, foundIndex);

            int replacedCount = service.ReplaceAll(items, "Good", "Great", matchCase: true, inOriginal: true);
            Assert.Equal(2, replacedCount);
            Assert.Equal("Great morning", items[0].OriginalText);
            Assert.Equal("Great night", items[1].OriginalText);
        }

        #endregion

        #region 5. WorkflowStateManager Tests

        [Fact]
        public void WorkflowStateManager_CalculatesStepsAndGatingCorrectly()
        {
            var manager = new WorkflowStateManager();

            // Chưa có video
            Assert.Equal(WorkflowStep.OpenVideo, manager.DetermineCurrentStep(hasVideo: false, hasSubtitles: false, 0, 0, 0));

            // Có video, chưa có phụ đề
            Assert.Equal(WorkflowStep.LoadSubtitles, manager.DetermineCurrentStep(hasVideo: true, hasSubtitles: false, 0, 0, 0));

            // Có phụ đề (10 câu), chưa dịch đủ (5/10)
            Assert.Equal(WorkflowStep.Translate, manager.DetermineCurrentStep(hasVideo: true, hasSubtitles: true, 10, 5, 0));

            // Đã dịch đủ 10/10, chưa tạo TTS đủ (6/10)
            Assert.Equal(WorkflowStep.SynthesizeTts, manager.DetermineCurrentStep(hasVideo: true, hasSubtitles: true, 10, 10, 6));

            // Đã dịch 10/10 và TTS 10/10 -> Sẵn sàng xem & xuất
            Assert.Equal(WorkflowStep.PreviewAndExport, manager.DetermineCurrentStep(hasVideo: true, hasSubtitles: true, 10, 10, 10));

            // Gating checks
            Assert.False(manager.CanStartTranslation(false, 0));
            Assert.True(manager.CanStartTranslation(true, 10));

            Assert.False(manager.CanStartTts(0));
            Assert.True(manager.CanStartTts(5));
        }

        #endregion

        #region 6. MediaExportService Tests

        [Fact]
        public void MediaExportService_ExportsSrtAndWebVtt_Atomically()
        {
            var service = new MediaExportService();
            string tempDir = Path.Combine(Path.GetTempPath(), $"VietDubExportTest_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);

            try
            {
                var items = new List<SubtitleItem>
                {
                    new()
                    {
                        Index = 1,
                        StartTime = TimeSpan.FromSeconds(1),
                        EndTime = TimeSpan.FromSeconds(3),
                        OriginalText = "Hello",
                        TranslatedText = "Xin chào"
                    }
                };

                string srtPath = Path.Combine(tempDir, "export_vi.srt");
                string bilingPath = Path.Combine(tempDir, "export_bilingual.srt");
                string vttPath = Path.Combine(tempDir, "export.vtt");

                Assert.True(service.ExportVietnameseSrt(srtPath, items));
                Assert.True(File.Exists(srtPath));
                Assert.Contains("Xin chào", File.ReadAllText(srtPath));

                Assert.True(service.ExportBilingualSrt(bilingPath, items));
                Assert.True(File.Exists(bilingPath));
                string bilingText = File.ReadAllText(bilingPath);
                Assert.Contains("Hello", bilingText);
                Assert.Contains("Xin chào", bilingText);

                Assert.True(service.ExportWebVtt(vttPath, items));
                Assert.True(File.Exists(vttPath));
                Assert.StartsWith("WEBVTT", File.ReadAllText(vttPath).Trim());
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    try { Directory.Delete(tempDir, true); } catch { }
                }
            }
        }

        #endregion
    }
}
