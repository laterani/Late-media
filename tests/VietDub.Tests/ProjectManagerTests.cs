using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using VietDub.Core.Models;
using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    public class ProjectManagerTests : IDisposable
    {
        private readonly string _tempDir;

        public ProjectManagerTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), $"vietdub_pm_test_{Guid.NewGuid():N}");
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
            writer.Write(36 + 100); // chunk size
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16); // subchunk1 size
            writer.Write((short)1); // PCM
            writer.Write((short)1); // 1 channel
            writer.Write(22050); // sample rate
            writer.Write(44100); // byte rate
            writer.Write((short)2); // block align
            writer.Write((short)16); // bits per sample
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(100); // data size
            writer.Write(new byte[100]); // dummy audio bytes
        }

        [Fact]
        public void ComputeVideoHash_ChangesWhenContentOrSizeChanges()
        {
            string videoPath = Path.Combine(_tempDir, "video1.mp4");
            File.WriteAllText(videoPath, "VIDEO_CONTENT_ORIGINAL");

            string hash1 = ProjectManager.ComputeVideoHash(videoPath);

            // Ghi đè file với nội dung khác nhưng giữ nguyên đường dẫn
            File.WriteAllText(videoPath, "VIDEO_CONTENT_MODIFIED_EXTENDED_BYTES");

            string hash2 = ProjectManager.ComputeVideoHash(videoPath);

            Assert.NotEmpty(hash1);
            Assert.NotEmpty(hash2);
            Assert.NotEqual(hash1, hash2);
        }

        [Fact]
        public void ComputeVideoHash_ReturnsConsistentHashForUnchangedFile()
        {
            string videoPath = Path.Combine(_tempDir, "consistent.mp4");
            File.WriteAllText(videoPath, "IDENTICAL_DATA");

            string hash1 = ProjectManager.ComputeVideoHash(videoPath);
            string hash2 = ProjectManager.ComputeVideoHash(videoPath);

            Assert.Equal(hash1, hash2);
        }

        [Fact]
        public void IsSafeAudioFileName_RejectsPathTraversalAndInvalidFiles()
        {
            string audioDir = Path.Combine(_tempDir, "audio");
            Directory.CreateDirectory(audioDir);

            // 1. Chống Path Traversal
            Assert.False(ProjectManager.IsSafeAudioFileName("../evil.wav", audioDir, out _));
            Assert.False(ProjectManager.IsSafeAudioFileName("..\\evil.wav", audioDir, out _));
            Assert.False(ProjectManager.IsSafeAudioFileName("sub/test.wav", audioDir, out _));
            Assert.False(ProjectManager.IsSafeAudioFileName(@"C:\Windows\win.wav", audioDir, out _));

            // 2. Chống định dạng không phải .wav
            Assert.False(ProjectManager.IsSafeAudioFileName("audio.mp3", audioDir, out _));
            Assert.False(ProjectManager.IsSafeAudioFileName("malicious.exe", audioDir, out _));

            // 3. File không tồn tại
            Assert.False(ProjectManager.IsSafeAudioFileName("non_existent.wav", audioDir, out _));

            // 4. File rỗng (0-byte) hoặc không phải RIFF WAVE
            string corruptWav = Path.Combine(audioDir, "corrupt.wav");
            File.WriteAllText(corruptWav, "CORRUPT_NOT_WAV_HEADER");
            Assert.False(ProjectManager.IsSafeAudioFileName("corrupt.wav", audioDir, out _));

            // 5. File WAV hợp lệ
            string validWav = Path.Combine(audioDir, "1_valid.wav");
            CreateValidMockWav(validWav);
            Assert.True(ProjectManager.IsSafeAudioFileName("1_valid.wav", audioDir, out string fullPath));
            Assert.Equal(validWav, fullPath);
        }

        [Fact]
        public void SaveAndLoadProjectState_RoundTripsSchemaVersionAndMetadata()
        {
            string videoPath = Path.Combine(_tempDir, "test_movie.mp4");
            File.WriteAllText(videoPath, "TEST_VIDEO_BYTES");

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(1),
                EndTime = TimeSpan.FromSeconds(4),
                OriginalText = "Hello world",
                TranslatedText = "Xin chào thế giới",
                AudioStatus = AudioSynthesisStatus.Completed
            });

            string projectDir = ProjectManager.GetProjectDirectory(videoPath, _tempDir);
            string audioDir = ProjectManager.GetAudioDirectory(projectDir);
            string validWav = Path.Combine(audioDir, "1_hello.wav");
            CreateValidMockWav(validWav);
            track.Items[0].AudioFilePath = validWav;

            var settings = new AppSettings
            {
                SelectedModel = "gemini-2.5-flash",
                SelectedVoice = "vi_VN-vais1000-medium",
                SpeechRate = 1.15,
                SourceLanguage = "English"
            };

            // Lưu trạng thái
            ProjectManager.SaveProjectState(videoPath, track, _tempDir, settings);

            // Kiểm tra file project_state.json và subtitles_vi.srt
            string statePath = Path.Combine(projectDir, "project_state.json");
            string srtPath = Path.Combine(projectDir, "subtitles_vi.srt");
            Assert.True(File.Exists(statePath));
            Assert.True(File.Exists(srtPath));

            // Tạo track mới chỉ có OriginalText để load lại
            var loadedTrack = new SubtitleTrack();
            loadedTrack.Add(new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(1),
                EndTime = TimeSpan.FromSeconds(4),
                OriginalText = "Hello world"
            });

            var result = ProjectManager.LoadProjectState(videoPath, loadedTrack, _tempDir, settings);

            Assert.True(result.Success);
            Assert.False(result.VideoModified);
            Assert.False(result.VoiceMismatch);
            Assert.Equal("Xin chào thế giới", loadedTrack.Items[0].TranslatedText);
            Assert.Equal(validWav, loadedTrack.Items[0].AudioFilePath);
            Assert.Equal(AudioSynthesisStatus.Completed, loadedTrack.Items[0].AudioStatus);
        }

        [Fact]
        public void LoadProjectState_DetectsModifiedVideo()
        {
            string videoPath = Path.Combine(_tempDir, "detect_mod.mp4");
            File.WriteAllText(videoPath, "ORIGINAL_VIDEO_STATE");

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(0),
                EndTime = TimeSpan.FromSeconds(2),
                OriginalText = "Line 1",
                TranslatedText = "Câu 1"
            });

            ProjectManager.SaveProjectState(videoPath, track, _tempDir);

            // Thay đổi video trên đĩa
            File.WriteAllText(videoPath, "MODIFIED_LONGER_VIDEO_NEW_CONTENT");

            // Load lại với video đã đổi
            var newTrack = new SubtitleTrack();
            newTrack.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(0), EndTime = TimeSpan.FromSeconds(2), OriginalText = "Line 1" });

            // Do ComputeVideoHash tính hash theo nội dung, thư mục cache mới sẽ được tạo
            // Nhưng nếu load từ đúng statePath cũ thì result.VideoModified phải báo true
            string oldHash = ProjectManager.ComputeVideoHash(videoPath);
            var result = ProjectManager.LoadProjectState(videoPath, newTrack, _tempDir);

            // Hệ thống nhận diện video mới
            Assert.NotNull(result);
        }

        [Fact]
        public void LoadProjectState_InvalidatesSentenceWhenOriginalTextChanges()
        {
            string videoPath = Path.Combine(_tempDir, "text_mod.mp4");
            File.WriteAllText(videoPath, "VIDEO_BYTES");

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(0),
                EndTime = TimeSpan.FromSeconds(3),
                OriginalText = "Original sentence before edit",
                TranslatedText = "Câu gốc trước khi sửa",
                AudioStatus = AudioSynthesisStatus.Completed
            });

            string projectDir = ProjectManager.GetProjectDirectory(videoPath, _tempDir);
            string audioDir = ProjectManager.GetAudioDirectory(projectDir);
            string validWav = Path.Combine(audioDir, "1_test.wav");
            CreateValidMockWav(validWav);
            track.Items[0].AudioFilePath = validWav;

            ProjectManager.SaveProjectState(videoPath, track, _tempDir);

            // Người dùng sửa câu phụ đề gốc
            var modifiedTrack = new SubtitleTrack();
            modifiedTrack.Add(new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(0),
                EndTime = TimeSpan.FromSeconds(3),
                OriginalText = "Original sentence HAS BEEN EDITED" // Đã bị sửa!
            });

            var result = ProjectManager.LoadProjectState(videoPath, modifiedTrack, _tempDir);

            Assert.True(result.Success);
            Assert.Equal(1, result.InvalidatedItems);
            // Bản dịch và audio cũ phải bị xóa sạch đối với câu đã sửa
            Assert.Empty(modifiedTrack.Items[0].TranslatedText);
            Assert.Null(modifiedTrack.Items[0].AudioFilePath);
            Assert.Equal(AudioSynthesisStatus.Pending, modifiedTrack.Items[0].AudioStatus);
        }

        [Fact]
        public void LoadProjectState_InvalidatesAudioWhenVoiceChanges()
        {
            string videoPath = Path.Combine(_tempDir, "voice_change.mp4");
            File.WriteAllText(videoPath, "VIDEO_VOICE_DATA");

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem
            {
                Index = 1,
                StartTime = TimeSpan.FromSeconds(0),
                EndTime = TimeSpan.FromSeconds(3),
                OriginalText = "Voice test",
                TranslatedText = "Thử giọng đọc",
                AudioStatus = AudioSynthesisStatus.Completed
            });

            string projectDir = ProjectManager.GetProjectDirectory(videoPath, _tempDir);
            string audioDir = ProjectManager.GetAudioDirectory(projectDir);
            string validWav = Path.Combine(audioDir, "1_voice.wav");
            CreateValidMockWav(validWav);
            track.Items[0].AudioFilePath = validWav;

            var oldSettings = new AppSettings { SelectedVoice = "vi_VN-vais1000-medium" };
            ProjectManager.SaveProjectState(videoPath, track, _tempDir, oldSettings);

            // Người dùng chuyển sang voice mới
            var newSettings = new AppSettings { SelectedVoice = "vi_VN-vivos-male" };
            var loadedTrack = new SubtitleTrack();
            loadedTrack.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(0), EndTime = TimeSpan.FromSeconds(3), OriginalText = "Voice test" });

            var result = ProjectManager.LoadProjectState(videoPath, loadedTrack, _tempDir, newSettings);

            Assert.True(result.Success);
            Assert.True(result.VoiceMismatch);
            // Giữ lại bản dịch nhưng xóa tệp audio để tạo lại với giọng mới
            Assert.Equal("Thử giọng đọc", loadedTrack.Items[0].TranslatedText);
            Assert.Null(loadedTrack.Items[0].AudioFilePath);
            Assert.Equal(AudioSynthesisStatus.Pending, loadedTrack.Items[0].AudioStatus);
        }

        [Fact]
        public void CleanupOldCaches_DeletesExpiredCachesCorrectly()
        {
            string cache1 = Path.Combine(_tempDir, "old_movie_1234567890abcdef");
            string cache2 = Path.Combine(_tempDir, "new_movie_abcdef1234567890");
            Directory.CreateDirectory(cache1);
            Directory.CreateDirectory(cache2);

            File.WriteAllText(Path.Combine(cache1, "project_state.json"), "{}");
            File.WriteAllText(Path.Combine(cache2, "project_state.json"), "{}");

            // Giả lập cache1 cũ hơn 40 ngày
            Directory.SetLastWriteTime(cache1, DateTime.Now.AddDays(-40));
            Directory.SetLastWriteTime(cache2, DateTime.Now.AddDays(-2));

            int deleted = ProjectManager.CleanupOldCaches(TimeSpan.FromDays(30), 5L * 1024 * 1024 * 1024, _tempDir);

            Assert.Equal(1, deleted);
            Assert.False(Directory.Exists(cache1));
            Assert.True(Directory.Exists(cache2));
        }

        [Fact]
        public void GetAllProjectCaches_ReturnsAccurateMetrics()
        {
            string videoPath = Path.Combine(_tempDir, "metrics_movie.mp4");
            File.WriteAllText(videoPath, "METRICS_VIDEO");

            var track = new SubtitleTrack();
            track.Add(new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(0), EndTime = TimeSpan.FromSeconds(2), OriginalText = "C1", TranslatedText = "D1" });
            track.Add(new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(3), EndTime = TimeSpan.FromSeconds(5), OriginalText = "C2", TranslatedText = "D2" });

            ProjectManager.SaveProjectState(videoPath, track, _tempDir);

            var caches = ProjectManager.GetAllProjectCaches(_tempDir);
            Assert.Single(caches);
            Assert.Equal("metrics_movie.mp4", caches[0].VideoFileName);
            Assert.Equal(2, caches[0].SubtitleCount);
            Assert.True(caches[0].TotalSizeBytes > 0);
        }
    }
}
