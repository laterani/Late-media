using System.IO;
using System.Threading.Tasks;
using VietDub.Core.Models;
using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    public class SampleDataIntegrationTests
    {
        [Fact]
        public void SampleVideoSubtitle_CanBeParsedDirectly()
        {
            string srtPath = Path.GetFullPath(@"..\..\..\..\..\samples\sample_video.srt");
            if (File.Exists(srtPath))
            {
                var items = SubtitleParser.ParseFile(srtPath);
                Assert.Equal(6, items.Count);
                Assert.Contains("Welcome to Trình Phát Late!", items[0].OriginalText);
                Assert.Contains("Enjoy your watching experience with Trình Phát Late!", items[5].OriginalText);
            }
        }

        [Fact]
        public async Task SampleVideo_CanGenerateAndCacheAllVietnameseAudio()
        {
            string srtViPath = Path.GetFullPath(@"..\..\..\..\..\samples\sample_video.vi.srt");
            string videoPath = Path.GetFullPath(@"..\..\..\..\..\samples\sample_video.mp4");

            if (File.Exists(srtViPath) && File.Exists(videoPath))
            {
                var items = SubtitleParser.ParseFile(srtViPath);
                var track = new SubtitleTrack();
                track.SetItems(items);

                var settings = new AppSettings();
                var ttsEngine = new PiperTtsEngine();
                if (ttsEngine.IsAvailable)
                {
                    var batchService = new TtsBatchService(ttsEngine);
                    int generated = await batchService.GenerateAudioForTrackAsync(videoPath, track, settings);

                    Assert.True(generated >= 0);
                    Assert.All(track.Items, item =>
                    {
                        Assert.Equal(AudioSynthesisStatus.Completed, item.AudioStatus);
                        Assert.False(string.IsNullOrEmpty(item.AudioFilePath));
                        Assert.True(File.Exists(item.AudioFilePath));
                    });
                }
            }
        }
    }
}
