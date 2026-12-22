using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using VietDub.Core.Models;
using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    public class AdvancedFeatureTests
    {
        #region SubtitleTrack Shift, Scale, Merge, Split, Snapshot

        [Fact]
        public void SubtitleTrack_ShiftAll_PositiveAndNegativeOffset()
        {
            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(2), EndTime = TimeSpan.FromSeconds(4), OriginalText = "One" });
            track.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(5), EndTime = TimeSpan.FromSeconds(7), OriginalText = "Two" });

            // Shift forward +1000ms
            track.ShiftAll(TimeSpan.FromSeconds(1));
            Assert.Equal(TimeSpan.FromSeconds(3), track.Items[0].StartTime);
            Assert.Equal(TimeSpan.FromSeconds(5), track.Items[0].EndTime);
            Assert.Equal(TimeSpan.FromSeconds(6), track.Items[1].StartTime);
            Assert.Equal(TimeSpan.FromSeconds(8), track.Items[1].EndTime);

            // Shift backward -5000ms (clamped to Zero)
            track.ShiftAll(TimeSpan.FromSeconds(-5));
            Assert.Equal(TimeSpan.Zero, track.Items[0].StartTime);
            Assert.True(track.Items[0].EndTime > TimeSpan.Zero);
        }

        [Fact]
        public void SubtitleTrack_ScaleTimestamps_TimeStretching()
        {
            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(2), EndTime = TimeSpan.FromSeconds(4), OriginalText = "Hello" });

            // Tốc độ 2.0x (nhanh gấp đôi => thời lượng và mốc thời gian giảm còn 1 nửa)
            track.ScaleTimestamps(2.0);
            Assert.Equal(TimeSpan.FromSeconds(1), track.Items[0].StartTime);
            Assert.Equal(TimeSpan.FromSeconds(2), track.Items[0].EndTime);

            // Tốc độ 0.5x (chậm 1 nửa => thời lượng và mốc thời gian giãn gấp đôi)
            track.ScaleTimestamps(0.5);
            Assert.Equal(TimeSpan.FromSeconds(2), track.Items[0].StartTime);
            Assert.Equal(TimeSpan.FromSeconds(4), track.Items[0].EndTime);
        }

        [Fact]
        public void SubtitleTrack_MergeItems_ConsecutiveItemsMergedSuccessfully()
        {
            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3), OriginalText = "Good", TranslatedText = "Tốt" });
            track.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(3.5), EndTime = TimeSpan.FromSeconds(5), OriginalText = "morning", TranslatedText = "buổi sáng" });
            track.Add(new SubtitleItem { Index = 3, StartTime = TimeSpan.FromSeconds(6), EndTime = TimeSpan.FromSeconds(8), OriginalText = "everyone", TranslatedText = "mọi người" });

            var merged = track.MergeItems(new[] { 1, 2 });
            Assert.NotNull(merged);
            Assert.Equal(2, track.Count);
            Assert.Equal(TimeSpan.FromSeconds(1), track.Items[0].StartTime);
            Assert.Equal(TimeSpan.FromSeconds(5), track.Items[0].EndTime);
            Assert.Contains("Good", track.Items[0].OriginalText);
            Assert.Contains("morning", track.Items[0].OriginalText);
            Assert.Contains("Tốt", track.Items[0].TranslatedText);
            Assert.Contains("buổi sáng", track.Items[0].TranslatedText);
            Assert.Equal(1, track.Items[0].Index);
            Assert.Equal(2, track.Items[1].Index);
        }

        [Fact]
        public void SubtitleTrack_MergeItems_NonConsecutiveItemsFails()
        {
            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(2) });
            track.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(3), EndTime = TimeSpan.FromSeconds(4) });
            track.Add(new SubtitleItem { Index = 3, StartTime = TimeSpan.FromSeconds(5), EndTime = TimeSpan.FromSeconds(6) });

            // Gộp 1 và 3 (bỏ qua 2) phải trả về null
            var merged = track.MergeItems(new[] { 1, 3 });
            Assert.Null(merged);
            Assert.Equal(3, track.Count);
        }

        [Fact]
        public void SubtitleTrack_SplitItem_SplitsIntoTwoHalves()
        {
            var track = new SubtitleTrack();
            track.Add(new SubtitleItem 
            { 
                Index = 1, 
                StartTime = TimeSpan.FromSeconds(2), 
                EndTime = TimeSpan.FromSeconds(6), 
                OriginalText = "First sentence here. Second sentence follows.",
                TranslatedText = "Câu thứ nhất ở đây. Câu thứ hai tiếp theo."
            });

            var result = track.SplitItem(1);
            Assert.NotNull(result);
            Assert.Equal(2, track.Count);
            Assert.Equal(TimeSpan.FromSeconds(2), track.Items[0].StartTime);
            Assert.Equal(TimeSpan.FromSeconds(6), track.Items[1].EndTime);
            Assert.True(track.Items[0].EndTime == track.Items[1].StartTime);
            Assert.Equal(1, track.Items[0].Index);
            Assert.Equal(2, track.Items[1].Index);
        }

        [Fact]
        public void SubtitleTrack_Snapshot_UndoRedoIntegrity()
        {
            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, OriginalText = "Original", TranslatedText = "Gốc" });

            var snapshot = track.CreateSnapshot();

            // Modify track
            track.Items[0].TranslatedText = "Đã chỉnh sửa";
            track.Add(new SubtitleItem { Index = 2, OriginalText = "New", TranslatedText = "Mới" });
            Assert.Equal(2, track.Count);

            // Restore snapshot
            track.RestoreSnapshot(snapshot);
            Assert.Single(track.Items);
            Assert.Equal("Gốc", track.Items[0].TranslatedText);
        }

        #endregion

        #region SubtitleParser WebVTT, Bilingual, Sanitization

        [Fact]
        public void SubtitleParser_ExportBilingualSrt_IncludesBothTexts()
        {
            var items = new List<SubtitleItem>
            {
                new SubtitleItem
                {
                    Index = 1,
                    StartTime = TimeSpan.FromSeconds(1),
                    EndTime = TimeSpan.FromSeconds(3),
                    OriginalText = "Welcome to the show",
                    TranslatedText = "Chào mừng bạn đến với chương trình"
                }
            };

            string srt = SubtitleParser.ExportBilingualSrt(items);
            Assert.Contains("1", srt);
            Assert.Contains("00:00:01,000 --> 00:00:03,000", srt);
            Assert.Contains("Welcome to the show", srt);
            Assert.Contains("Chào mừng bạn đến với chương trình", srt);
        }

        [Fact]
        public void SubtitleParser_ExportWebVtt_ConformsToWebVttFormat()
        {
            var items = new List<SubtitleItem>
            {
                new SubtitleItem
                {
                    Index = 1,
                    StartTime = TimeSpan.FromSeconds(1.5),
                    EndTime = TimeSpan.FromSeconds(4.25),
                    OriginalText = "Test",
                    TranslatedText = "Kiểm tra"
                }
            };

            string vtt = SubtitleParser.ExportWebVtt(items, useTranslatedText: true);
            Assert.StartsWith("WEBVTT", vtt.Trim());
            Assert.Contains("00:00:01.500 --> 00:00:04.250", vtt);
            Assert.Contains("Kiểm tra", vtt);
        }

        [Fact]
        public void SubtitleParser_SanitizeFileName_RemovesIllegalChars()
        {
            string unsafeName = "Video: Special*Episode? <Season 1> | \"Final\" / \\ .mp4";
            string safeName = SubtitleParser.SanitizeFileName(unsafeName);

            Assert.DoesNotContain(":", safeName);
            Assert.DoesNotContain("*", safeName);
            Assert.DoesNotContain("?", safeName);
            Assert.DoesNotContain("<", safeName);
            Assert.DoesNotContain(">", safeName);
            Assert.DoesNotContain("|", safeName);
            Assert.DoesNotContain("\"", safeName);
            Assert.DoesNotContain("/", safeName);
            Assert.DoesNotContain("\\", safeName);
            Assert.Contains("Video", safeName);
            Assert.Contains("Special", safeName);
        }

        #endregion

        #region VietnamesePhoneticNormalizer

        [Fact]
        public void VietnamesePhoneticNormalizer_NormalizesUrlsAndEmails()
        {
            string input = "Truy cập https://example.com hoặc gửi email tới contact@vietdub.vn để biết thêm.";
            string output = VietnamesePhoneticNormalizer.NormalizeForTts(input);

            Assert.DoesNotContain("https://", output);
            Assert.Contains("đường dẫn oép", output);
            Assert.Contains("a còng", output);
            Assert.Contains("chấm vn", output);
        }

        [Fact]
        public void VietnamesePhoneticNormalizer_NormalizesDecimalsAndRomanNumerals()
        {
            string input = "Phiên bản 2.5 và chương III của tác phẩm.";
            string output = VietnamesePhoneticNormalizer.NormalizeForTts(input);

            Assert.Contains("2 phẩy 5", output);
            Assert.Contains("chương ba", output);
        }

        [Fact]
        public void VietnamesePhoneticNormalizer_SplitLongSentence_SplitsAtClauses()
        {
            string longText = "Đây là một câu rất dài được viết nhằm mục đích kiểm tra xem thuật toán có thể tự động tách câu dài thành các vế câu ngắn hơn hay không, nhờ đó giọng đọc Piper TTS có thể phát âm êm ái và không bị dồn dập.";
            var chunks = VietnamesePhoneticNormalizer.SplitLongSentence(longText, maxCharacters: 100);

            Assert.True(chunks.Count >= 2);
            foreach (var chunk in chunks)
            {
                Assert.True(chunk.Length <= 120);
            }
        }

        #endregion

        #region OpenAICompatibleProvider Dry-Run & Cost Estimation

        [Fact]
        public void OpenAICompatibleProvider_EstimateTokensAndCost_CalculatesReasonably()
        {
            var items = new List<SubtitleItem>
            {
                new SubtitleItem { Index = 1, OriginalText = "Hello world, this is a test subtitle line." },
                new SubtitleItem { Index = 2, OriginalText = "Another subtitle line for translation testing." }
            };

            var (tokens, cost) = OpenAICompatibleProvider.EstimateTokensAndCost(items, "gpt-4o-mini");
            Assert.True(tokens > 0);
            Assert.True(cost >= 0);
        }

        [Fact]
        public void OpenAICompatibleProvider_GeneratePromptPreview_InjectsGlossaryAndProperNouns()
        {
            var items = new List<SubtitleItem>
            {
                new SubtitleItem { Index = 1, OriginalText = "Tony Stark is Iron Man." }
            };

            var (sysPrompt, userPrompt) = OpenAICompatibleProvider.GeneratePromptPreview(
                sourceLanguage: "English",
                items: items,
                precedingContext: null,
                followingContext: null,
                customPromptTemplate: "movie",
                glossary: "Tony -> Tô-ni\nIron Man -> Người Sắt",
                preserveProperNouns: true);

            Assert.Contains("Tô-ni", sysPrompt);
            Assert.Contains("Người Sắt", sysPrompt);
            Assert.Contains("tên riêng", sysPrompt.ToLowerInvariant());
            Assert.Contains("giữ nguyên", sysPrompt.ToLowerInvariant());
            Assert.Contains("Tony Stark", userPrompt);
        }

        #endregion

        #region WavAudioHelper Timeline Concatenation

        [Fact]
        public void WavAudioHelper_ExportFullTimelineWav_StitchesAudioAtCorrectTimestamps()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vietdub_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);

            try
            {
                string wav1 = Path.Combine(tempDir, "sub_1.wav");
                string wav2 = Path.Combine(tempDir, "sub_2.wav");
                string outTimeline = Path.Combine(tempDir, "timeline.wav");

                // Generate short 16-bit PCM WAV (1 second each at 22050Hz)
                CreateDummyPcmWav(wav1, durationSeconds: 0.5, sampleRate: 22050);
                CreateDummyPcmWav(wav2, durationSeconds: 0.5, sampleRate: 22050);

                var track = new SubtitleTrack();
                track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(0.2), EndTime = TimeSpan.FromSeconds(0.8), AudioFilePath = wav1, AudioStatus = AudioSynthesisStatus.Completed });
                track.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(1.5), EndTime = TimeSpan.FromSeconds(2.0), AudioFilePath = wav2, AudioStatus = AudioSynthesisStatus.Completed });

                bool ok = WavAudioHelper.ExportFullTimelineWav(track, outTimeline, totalDuration: TimeSpan.FromSeconds(3.0));
                Assert.True(ok);
                Assert.True(File.Exists(outTimeline));

                var fileInfo = new FileInfo(outTimeline);
                Assert.True(fileInfo.Length > 44); // Larger than WAV header
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void CreateDummyPcmWav(string filePath, double durationSeconds, int sampleRate = 22050)
        {
            int numSamples = (int)(sampleRate * durationSeconds);
            int dataSize = numSamples * 2; // 16-bit mono = 2 bytes per sample

            using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write);
            using var bw = new BinaryWriter(fs);

            // RIFF header
            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + dataSize);
            bw.Write(Encoding.ASCII.GetBytes("WAVE"));

            // fmt chunk
            bw.Write(Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16); // subchunk 1 size (16 for PCM)
            bw.Write((short)1); // PCM format
            bw.Write((short)1); // mono
            bw.Write(sampleRate);
            bw.Write(sampleRate * 2); // byte rate (sampleRate * numChannels * bitsPerSample/8)
            bw.Write((short)2); // block align
            bw.Write((short)16); // bits per sample

            // data chunk
            bw.Write(Encoding.ASCII.GetBytes("data"));
            bw.Write(dataSize);

            // Simple tone or silence
            for (int i = 0; i < numSamples; i++)
            {
                short sample = (short)(Math.Sin(2 * Math.PI * 440 * i / sampleRate) * 10000);
                bw.Write(sample);
            }
        }

        #endregion
    }
}
