using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using VietDub.Core.Models;
using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    public class MockAudioPlayer : IAudioPlayer
    {
        public event EventHandler? MediaEnded;
        public event EventHandler<Exception>? MediaFailed;

        public double Volume { get; set; } = 1.0;
        public double SpeedRatio { get; set; } = 1.0;
        public TimeSpan Position { get; set; } = TimeSpan.Zero;
        public bool IsPlaying { get; set; } = false;

        public string? OpenedFilePath { get; private set; }
        public int PlayCount { get; private set; }
        public int PauseCount { get; private set; }
        public int StopCount { get; private set; }
        public int CloseCount { get; private set; }
        public bool IsDisposed { get; private set; }

        public void Open(string filePath)
        {
            OpenedFilePath = filePath;
        }

        public void Play()
        {
            PlayCount++;
            IsPlaying = true;
        }

        public void Pause()
        {
            PauseCount++;
            IsPlaying = false;
        }

        public void Stop()
        {
            StopCount++;
            IsPlaying = false;
        }

        public void Close()
        {
            CloseCount++;
            IsPlaying = false;
        }

        public void TriggerMediaEnded()
        {
            IsPlaying = false;
            MediaEnded?.Invoke(this, EventArgs.Empty);
        }

        public void TriggerMediaFailed(Exception ex)
        {
            IsPlaying = false;
            MediaFailed?.Invoke(this, ex);
        }

        public void Dispose()
        {
            IsDisposed = true;
            Stop();
            Close();
        }
    }

    public class AudioSyncEngineTests : IDisposable
    {
        private readonly List<string> _tempFiles = new();

        private string CreateTempWav(double durationSeconds)
        {
            string path = Path.Combine(Path.GetTempPath(), $"vietdub_sync_test_{Guid.NewGuid():N}.wav");
            int sampleRate = 16000;
            short channels = 1;
            short bitsPerSample = 16;
            short blockAlign = (short)(channels * (bitsPerSample / 8));
            int byteRate = sampleRate * blockAlign;
            int dataSize = (int)(durationSeconds * byteRate);

            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataSize);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));

                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write(channels);
                bw.Write(sampleRate);
                bw.Write(byteRate);
                bw.Write(blockAlign);
                bw.Write(bitsPerSample);

                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataSize);
                bw.Write(new byte[dataSize]);
            }

            _tempFiles.Add(path);
            return path;
        }

        public void Dispose()
        {
            foreach (var file in _tempFiles)
            {
                try
                {
                    if (File.Exists(file)) File.Delete(file);
                }
                catch { }
            }
        }

        [Fact]
        public void ProcessClock_SubtitlePlaysOnce_NeverRepeatsDueToFrequentClockTicks()
        {
            var mock = new MockAudioPlayer();
            var engine = new AudioSyncEngine(mock);
            string wavPath = CreateTempWav(2.0);

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(1),
                EndTime = TimeSpan.FromSeconds(3),
                AudioFilePath = wavPath
            });

            // Mô phỏng 10 nhịp clock TimeChanged liên tiếp mỗi 100ms trong khoảng thời gian phụ đề
            for (int i = 0; i < 10; i++)
            {
                var time = TimeSpan.FromSeconds(1.0 + (i * 0.1));
                engine.ProcessClock(time, track, 80);
            }

            // Chỉ được mở và gọi Play đúng 1 lần duy nhất!
            Assert.Equal(1, mock.PlayCount);
            Assert.Equal(wavPath, mock.OpenedFilePath);
            Assert.Equal(1, engine.LastPlayedIndex);
        }

        [Fact]
        public void RapidSeeking_StopsCurrentAudio_AndResetsStateCleanly()
        {
            var mock = new MockAudioPlayer();
            var engine = new AudioSyncEngine(mock)
            {
                EnableAudioDucking = true,
                DuckingVolumePercent = 20
            };

            int videoVolume = 80;
            engine.SetVideoVolumeCallback = vol => videoVolume = vol;

            string wav1 = CreateTempWav(3.0);
            string wav2 = CreateTempWav(3.0);

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(2), EndTime = TimeSpan.FromSeconds(5), AudioFilePath = wav1 });
            track.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(10), EndTime = TimeSpan.FromSeconds(13), AudioFilePath = wav2 });

            // Bắt đầu phát câu #1
            engine.ProcessClock(TimeSpan.FromSeconds(2.5), track, 80);
            Assert.Equal(1, mock.PlayCount);
            Assert.True(engine.IsDucking);
            Assert.Equal(16, videoVolume); // 80 * 20% = 16

            // Tua liên tục nhiều lần (rapid seeking)
            engine.OnSeek(TimeSpan.FromSeconds(6.0), track);
            Assert.False(engine.IsDucking);
            Assert.Equal(80, videoVolume); // Âm lượng gốc phải phục hồi ngay lập tức

            engine.OnSeek(TimeSpan.FromSeconds(8.0), track);
            Assert.Equal(-1, engine.LastPlayedIndex);

            // Tua đến ngay đầu câu #2
            engine.OnSeek(TimeSpan.FromSeconds(10.0), track);
            // Vì tua sát mốc bắt đầu (<= StartTime + 500ms), _lastPlayedIndex phải đặt lại để cho phép phát câu #2
            Assert.Equal(-1, engine.LastPlayedIndex);

            // Nhịp phát clock tiếp theo chạm mốc câu #2
            engine.ProcessClock(TimeSpan.FromSeconds(10.1), track, 80);
            Assert.Equal(2, mock.PlayCount);
            Assert.Equal(wav2, mock.OpenedFilePath);
            Assert.True(engine.IsDucking);
            Assert.Equal(16, videoVolume);
        }

        [Fact]
        public void PauseAndResume_TogglesPlayerCorrectly()
        {
            var mock = new MockAudioPlayer();
            var engine = new AudioSyncEngine(mock);
            string wav = CreateTempWav(4.0);

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(5), AudioFilePath = wav });

            engine.ProcessClock(TimeSpan.FromSeconds(2.0), track, 80);
            Assert.True(mock.IsPlaying);

            // Tạm dừng
            engine.OnPause();
            Assert.True(engine.IsAudioPaused);
            Assert.Equal(1, mock.PauseCount);

            // Tiếp tục phát
            engine.OnResume();
            Assert.False(engine.IsAudioPaused);
            Assert.True(mock.IsPlaying);
            Assert.Equal(2, mock.PlayCount);
        }

        [Fact]
        public void SubtitleOverlap_StopPreviousAndPlayNew_SwitchesImmediately()
        {
            var mock = new MockAudioPlayer();
            var engine = new AudioSyncEngine(mock)
            {
                OverlapPolicy = SubtitleOverlapPolicy.StopPreviousAndPlayNew
            };

            string wav1 = CreateTempWav(5.0);
            string wav2 = CreateTempWav(3.0);

            var track = new SubtitleTrack();
            // Câu 1 kéo dài đến 6s, nhưng Câu 2 bắt đầu lúc 4s (chồng lấn 2 giây)
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(6), AudioFilePath = wav1 });
            track.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(4), EndTime = TimeSpan.FromSeconds(7), AudioFilePath = wav2 });

            // Phát câu #1
            engine.ProcessClock(TimeSpan.FromSeconds(1.5), track, 80);
            Assert.Equal(1, mock.PlayCount);
            Assert.Equal(wav1, mock.OpenedFilePath);

            // Khi timeline chạm mốc 4.0s (bắt đầu câu #2): Phải lập tức ngắt câu #1 và mở câu #2
            engine.ProcessClock(TimeSpan.FromSeconds(4.0), track, 80);
            Assert.Equal(2, mock.PlayCount);
            Assert.Equal(wav2, mock.OpenedFilePath);
            Assert.Equal(2, engine.LastPlayedIndex);
        }

        [Fact]
        public void SubtitleOverlap_SkipNewIfPlaying_PreservesCurrentSentence()
        {
            var mock = new MockAudioPlayer();
            var engine = new AudioSyncEngine(mock)
            {
                OverlapPolicy = SubtitleOverlapPolicy.SkipNewIfPlaying
            };

            string wav1 = CreateTempWav(5.0);
            string wav2 = CreateTempWav(3.0);

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(6), AudioFilePath = wav1 });
            track.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(4), EndTime = TimeSpan.FromSeconds(7), AudioFilePath = wav2 });

            engine.ProcessClock(TimeSpan.FromSeconds(1.5), track, 80);
            Assert.Equal(1, mock.PlayCount);
            Assert.Equal(wav1, mock.OpenedFilePath);

            string? statusMessage = null;
            engine.StatusCallback = (msg, item) => statusMessage = msg;

            // Khi timeline chạm mốc 4.0s, câu 1 vẫn đang đọc dở -> Bỏ qua câu 2 theo chính sách SkipNewIfPlaying
            engine.ProcessClock(TimeSpan.FromSeconds(4.0), track, 80);
            Assert.Equal(1, mock.PlayCount); // Không phát thêm
            Assert.Equal(wav1, mock.OpenedFilePath);
            Assert.Contains("Bỏ qua", statusMessage);
        }

        [Fact]
        public void MissingOrCorruptedAudio_SkipsCleanlyAndReportsStatus_NeverLoops()
        {
            var mock = new MockAudioPlayer();
            var engine = new AudioSyncEngine(mock);

            var track = new SubtitleTrack();
            // Câu 1 không có audio file
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3), AudioFilePath = null });
            // Câu 2 trỏ tới file không tồn tại
            track.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(4), EndTime = TimeSpan.FromSeconds(6), AudioFilePath = "C:\\invalid_not_exist.wav" });

            int statusReportCount = 0;
            engine.StatusCallback = (msg, item) => statusReportCount++;

            // Tick liên tục 5 lần cho câu 1
            for (int i = 0; i < 5; i++)
            {
                engine.ProcessClock(TimeSpan.FromSeconds(1.5), track, 80);
            }
            // Chỉ báo trạng thái 1 lần cho câu 1, không lặp lại mỗi tick
            Assert.Equal(1, statusReportCount);
            Assert.Equal(0, mock.PlayCount);
            Assert.Equal(1, engine.LastPlayedIndex);

            // Chuyển sang câu 2
            engine.ProcessClock(TimeSpan.FromSeconds(4.5), track, 80);
            Assert.Equal(2, statusReportCount);
            Assert.Equal(0, mock.PlayCount);
            Assert.Equal(2, engine.LastPlayedIndex);
        }

        [Fact]
        public void AudioLongerThanSubtitle_ClampsSpeedRatioCorrectly()
        {
            var mock = new MockAudioPlayer();
            var engine = new AudioSyncEngine(mock);

            // WAV dài 4.0s nhưng subtitle slot chỉ có 2.0s
            string wav = CreateTempWav(4.0);

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3), AudioFilePath = wav });
            track.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(3), EndTime = TimeSpan.FromSeconds(5), AudioFilePath = wav });

            engine.ProcessClock(TimeSpan.FromSeconds(1.2), track, 80);
            Assert.Equal(1, mock.PlayCount);

            // SpeedRatio phải được tinh chỉnh tăng tốc nhưng được kẹp trần an toàn (<= 1.18x)
            Assert.InRange(mock.SpeedRatio, 1.05, 1.18);
        }

        [Fact]
        public void PlaybackRateChange_DynamicallyScalesPlayerSpeedRatio()
        {
            var mock = new MockAudioPlayer();
            var engine = new AudioSyncEngine(mock);
            string wav = CreateTempWav(2.0);

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3), AudioFilePath = wav });

            engine.ProcessClock(TimeSpan.FromSeconds(1.5), track, 80);
            Assert.Equal(1.0, mock.SpeedRatio);

            // Người dùng tăng tốc độ phát video lên 1.5x
            engine.SetPlaybackRate(1.5);
            Assert.Equal(1.5, engine.PlaybackRate);
            Assert.Equal(1.5, mock.SpeedRatio);

            // Người dùng đổi tốc độ video về 0.75x
            engine.SetPlaybackRate(0.75);
            Assert.Equal(0.75, mock.SpeedRatio);
        }

        [Fact]
        public void AudioEnded_RestoresDuckedVolume()
        {
            var mock = new MockAudioPlayer();
            var engine = new AudioSyncEngine(mock)
            {
                EnableAudioDucking = true,
                DuckingVolumePercent = 25
            };

            int videoVolume = 80;
            engine.SetVideoVolumeCallback = vol => videoVolume = vol;
            string wav = CreateTempWav(2.0);

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3), AudioFilePath = wav });

            engine.ProcessClock(TimeSpan.FromSeconds(1.5), track, 80);
            Assert.True(engine.IsDucking);
            Assert.Equal(20, videoVolume); // 80 * 25% = 20

            // Giả lập player kết thúc phát audio
            mock.TriggerMediaEnded();

            Assert.False(engine.IsDucking);
            Assert.False(engine.IsPlayingAudio);
            Assert.Equal(80, videoVolume); // Đã phục hồi về 80
        }

        [Fact]
        public void AudioFailed_RestoresDuckedVolumeAndReportsError_NeverSticksDucking()
        {
            var mock = new MockAudioPlayer();
            var engine = new AudioSyncEngine(mock)
            {
                EnableAudioDucking = true,
                DuckingVolumePercent = 20
            };

            int videoVolume = 100;
            engine.SetVideoVolumeCallback = vol => videoVolume = vol;
            string wav = CreateTempWav(2.0);

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3), AudioFilePath = wav });

            engine.ProcessClock(TimeSpan.FromSeconds(1.5), track, 100);
            Assert.True(engine.IsDucking);
            Assert.Equal(20, videoVolume);

            string? errorMsg = null;
            engine.StatusCallback = (msg, item) => errorMsg = msg;

            // Giả lập MediaPlayer bị crash hoặc lỗi phát
            mock.TriggerMediaFailed(new InvalidOperationException("Codec audio không hợp lệ"));

            Assert.False(engine.IsDucking);
            Assert.Equal(100, videoVolume); // Đã phục hồi về 100, không bị kẹt ducking!
            Assert.NotNull(errorMsg);
            Assert.Contains("Codec audio", errorMsg);
        }

        [Fact]
        public void DisablingDubbing_ImmediatelyStopsAudioAndRestoresVolume()
        {
            var mock = new MockAudioPlayer();
            var engine = new AudioSyncEngine(mock)
            {
                EnableAudioDucking = true,
                DuckingVolumePercent = 20
            };

            int videoVolume = 70;
            engine.SetVideoVolumeCallback = vol => videoVolume = vol;
            string wav = CreateTempWav(2.0);

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3), AudioFilePath = wav });

            engine.ProcessClock(TimeSpan.FromSeconds(1.5), track, 70);
            Assert.True(engine.IsDucking);
            Assert.True(mock.IsPlaying);

            // Người dùng bỏ tích "Bật thuyết minh"
            engine.IsEnabled = false;

            Assert.False(mock.IsPlaying);
            Assert.False(engine.IsDucking);
            Assert.Equal(70, videoVolume);
            Assert.Equal(-1, engine.LastPlayedIndex);
        }

        [Fact]
        public void VideoEnded_OnStop_CleansUpAllAudioAndDucking()
        {
            var mock = new MockAudioPlayer();
            var engine = new AudioSyncEngine(mock)
            {
                EnableAudioDucking = true,
                DuckingVolumePercent = 20
            };

            int videoVolume = 80;
            engine.SetVideoVolumeCallback = vol => videoVolume = vol;
            string wav = CreateTempWav(2.0);

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3), AudioFilePath = wav });

            engine.ProcessClock(TimeSpan.FromSeconds(1.5), track, 80);
            Assert.True(engine.IsDucking);

            // Video kết thúc
            engine.OnStop();

            Assert.False(mock.IsPlaying);
            Assert.False(engine.IsDucking);
            Assert.Equal(80, videoVolume);
            Assert.Equal(-1, engine.LastPlayedIndex);
        }

        [Fact]
        public void Dispose_ReleasesPlayerAndUnsubscribesEvents()
        {
            var mock = new MockAudioPlayer();
            var engine = new AudioSyncEngine(mock);

            engine.Dispose();

            Assert.True(mock.IsDisposed);

            // Sau khi Dispose, ProcessClock không làm gì
            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(3), AudioFilePath = "dummy.wav" });

            engine.ProcessClock(TimeSpan.FromSeconds(1.5), track, 80);
            Assert.Equal(0, mock.PlayCount);
        }
    }
}
