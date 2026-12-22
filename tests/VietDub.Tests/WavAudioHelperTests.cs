using System;
using System.IO;
using System.Text;
using VietDub.Core.Models;
using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    public class WavAudioHelperTests
    {
        [Fact]
        public void EstimateSpeakingDuration_CalculatesReasonableTime()
        {
            string shortText = "Xin chào";
            string longText = "Hôm nay chúng ta sẽ cùng nhau tìm hiểu về các hiện tượng vật lý thú vị trong vũ trụ bao la.";

            double shortSec = WavAudioHelper.EstimateSpeakingDuration(shortText, 1.0);
            double longSec = WavAudioHelper.EstimateSpeakingDuration(longText, 1.0);

            Assert.True(shortSec > 0.5 && shortSec < 1.5);
            Assert.True(longSec > 4.5 && longSec < 8.0);

            // Tốc độ 1.5x phải nhanh hơn 1.0x
            double longSec15 = WavAudioHelper.EstimateSpeakingDuration(longText, 1.5);
            Assert.True(longSec15 < longSec);
        }

        [Fact]
        public void GetAvailableSlot_WhenNextItemIsNear_LimitsToDistance()
        {
            var item = new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(2),
                EndTime = TimeSpan.FromSeconds(4) // Duration = 2s
            };

            var nextItem = new SubtitleItem
            {
                Index = 2,
                StartTime = TimeSpan.FromSeconds(4.5), // Khoảng cách 2.5s
                EndTime = TimeSpan.FromSeconds(7)
            };

            var slot = WavAudioHelper.GetAvailableSlot(item, nextItem);
            Assert.Equal(TimeSpan.FromSeconds(2.5), slot);
        }

        [Fact]
        public void GetAvailableSlot_WhenNextItemIsFar_ExpandsSlotModerately()
        {
            var item = new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(2),
                EndTime = TimeSpan.FromSeconds(4) // Duration = 2s
            };

            var nextItem = new SubtitleItem
            {
                Index = 2,
                StartTime = TimeSpan.FromSeconds(30), // Câu sau ở rất xa
                EndTime = TimeSpan.FromSeconds(35)
            };

            var slot = WavAudioHelper.GetAvailableSlot(item, nextItem);
            // Không bị kéo dài đến 28s mà nới thêm 1.8s đệm tự nhiên
            Assert.Equal(TimeSpan.FromSeconds(3.8), slot);
        }

        [Fact]
        public void CalculateSmartSpeechRate_WhenSlotIsSpacious_KeepsBaseRate()
        {
            string text = "Xin chào"; // ~2 từ
            var slot = TimeSpan.FromSeconds(4.0); // Rất rộng rãi

            double rate = WavAudioHelper.CalculateSmartSpeechRate(text, slot, baseRate: 1.0, maxAutoRate: 1.25);
            Assert.Equal(1.0, rate);
        }

        [Fact]
        public void CalculateSmartSpeechRate_WhenSlotIsTight_IncreasesRateProperlyWithinSafetyLimit()
        {
            string longText = "Hôm nay chúng ta sẽ cùng nhau tìm hiểu về các hiện tượng vật lý thú vị trong vũ trụ bao la."; // ~19 từ
            var tightSlot = TimeSpan.FromSeconds(2.5); // Quá ngắn cho 19 từ

            double rate = WavAudioHelper.CalculateSmartSpeechRate(longText, tightSlot, baseRate: 1.0, maxAutoRate: 1.25);

            Assert.True(rate > 1.0);
            Assert.True(rate <= 1.25); // Không vượt quá trần êm tai 1.25x
        }

        [Fact]
        public void GetWavDuration_WithValidPcmWav_ReturnsExactDuration()
        {
            string tempWav = Path.Combine(Path.GetTempPath(), $"test_wav_{Guid.NewGuid():N}.wav");
            try
            {
                // Tạo một file WAV PCM hợp lệ chuẩn 16-bit 16000Hz mono, dài đúng 2 giây
                int sampleRate = 16000;
                short channels = 1;
                short bitsPerSample = 16;
                int byteRate = sampleRate * channels * (bitsPerSample / 8); // 32000 bytes/sec
                int durationSeconds = 2;
                int dataSize = byteRate * durationSeconds; // 64000 bytes

                using (var fs = new FileStream(tempWav, FileMode.Create, FileAccess.Write))
                using (var bw = new BinaryWriter(fs))
                {
                    bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                    bw.Write(36 + dataSize);
                    bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                    bw.Write(Encoding.ASCII.GetBytes("fmt "));
                    bw.Write(16); // Subchunk1Size
                    bw.Write((short)1); // AudioFormat = PCM
                    bw.Write(channels);
                    bw.Write(sampleRate);
                    bw.Write(byteRate);
                    bw.Write((short)(channels * (bitsPerSample / 8))); // BlockAlign
                    bw.Write(bitsPerSample);
                    bw.Write(Encoding.ASCII.GetBytes("data"));
                    bw.Write(dataSize);

                    byte[] dummyAudio = new byte[dataSize];
                    bw.Write(dummyAudio);
                }

                var duration = WavAudioHelper.GetWavDuration(tempWav);
                Assert.Equal(TimeSpan.FromSeconds(2.0), duration);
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
