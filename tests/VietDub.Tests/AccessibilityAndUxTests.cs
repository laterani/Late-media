using VietDub.Core.Models;
using Xunit;

namespace VietDub.Tests
{
    public class AccessibilityAndUxTests
    {
        [Theory]
        [InlineData(AudioSynthesisStatus.Pending, "Chưa tạo")]
        [InlineData(AudioSynthesisStatus.Processing, "⚙️ Đang tạo...")]
        [InlineData(AudioSynthesisStatus.Completed, "✓ Sẵn sàng")]
        [InlineData(AudioSynthesisStatus.Failed, "✗ Lỗi tạo")]
        [InlineData(AudioSynthesisStatus.Cancelled, "⊘ Đã hủy")]
        public void GetStatusDisplayName_ReturnsClearVietnameseText_NotJustEmoji(AudioSynthesisStatus status, string expectedText)
        {
            // Act
            string displayName = SubtitleItem.GetStatusDisplayName(status);

            // Assert - satisfies WCAG and accessibility requirement: text communicates state, not just emojis
            Assert.Equal(expectedText, displayName);
            Assert.False(string.IsNullOrWhiteSpace(displayName));
        }

        [Fact]
        public void SubtitleItem_VietnameseDubbingText_FallbackHandling()
        {
            var item = new SubtitleItem
            {
                Index = 1,
                OriginalText = "Hello world",
                TranslatedText = "Xin chào thế giới"
            };

            Assert.Equal("Xin chào thế giới", item.GetVietnameseDubbingText());

            item.TranslatedText = "";
            Assert.Null(item.GetVietnameseDubbingText());

            // If source is already Vietnamese, it should return original text
            item.OriginalText = "Đây là phụ đề tiếng Việt";
            Assert.Equal("Đây là phụ đề tiếng Việt", item.GetVietnameseDubbingText("Vietnamese"));
        }

        [Fact]
        public void AppSettings_ThemeAndWorkflowResumeFields_DefaultAndPersistence()
        {
            var settings = new AppSettings();

            // Default theme should be Dark
            Assert.Equal("Dark", settings.AppTheme);
            Assert.Null(settings.LastOpenedVideoPath);
            Assert.Null(settings.LastOpenedSubtitlePath);
            Assert.Equal(0, settings.LastPlaybackPositionMs);

            // Update fields
            settings.AppTheme = "Light";
            settings.LastOpenedVideoPath = @"C:\Videos\demo.mp4";
            settings.LastOpenedSubtitlePath = @"C:\Videos\demo.vi.srt";
            settings.LastPlaybackPositionMs = 125000;

            // Serialize and Deserialize to verify JSON persistence
            string json = System.Text.Json.JsonSerializer.Serialize(settings);
            var deserialized = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json);

            Assert.NotNull(deserialized);
            Assert.Equal("Light", deserialized.AppTheme);
            Assert.Equal(@"C:\Videos\demo.mp4", deserialized.LastOpenedVideoPath);
            Assert.Equal(@"C:\Videos\demo.vi.srt", deserialized.LastOpenedSubtitlePath);
            Assert.Equal(125000, deserialized.LastPlaybackPositionMs);
        }

        [Fact]
        public void WorkflowStatistics_CorrectlyComputesStepProgress()
        {
            var track = new SubtitleTrack();
            track.Add(new SubtitleItem
            {
                Index = 1,
                OriginalText = "Hello",
                TranslatedText = "Xin chào",
                AudioStatus = AudioSynthesisStatus.Completed
            });
            track.Add(new SubtitleItem
            {
                Index = 2,
                OriginalText = "World",
                TranslatedText = "Thế giới",
                AudioStatus = AudioSynthesisStatus.Failed
            });
            track.Add(new SubtitleItem
            {
                Index = 3,
                OriginalText = "Testing",
                TranslatedText = "",
                AudioStatus = AudioSynthesisStatus.Pending
            });

            int total = track.Count;
            int translated = track.Items.Count(i => !string.IsNullOrWhiteSpace(i.TranslatedText));
            int missingTrans = total - translated;
            int audioReady = track.Items.Count(i => i.AudioStatus == AudioSynthesisStatus.Completed);
            int failed = track.Items.Count(i => i.AudioStatus == AudioSynthesisStatus.Failed);

            Assert.Equal(3, total);
            Assert.Equal(2, translated);
            Assert.Equal(1, missingTrans);
            Assert.Equal(1, audioReady);
            Assert.Equal(1, failed);
        }
    }
}
