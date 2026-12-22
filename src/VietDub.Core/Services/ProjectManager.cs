using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    public class VideoMetadata
    {
        public string FilePath { get; set; } = string.Empty;
        public long FileSize { get; set; }
        public DateTime LastWriteTimeUtc { get; set; }
        public string Fingerprint { get; set; } = string.Empty;
    }

    public class ProjectState
    {
        public int SchemaVersion { get; set; } = 2;
        public string VideoPath { get; set; } = string.Empty;
        public VideoMetadata VideoInfo { get; set; } = new();
        public string SubtitlePath { get; set; } = string.Empty;
        public string OriginalSubtitlesHash { get; set; } = string.Empty;
        public string Model { get; set; } = string.Empty;
        public string Voice { get; set; } = string.Empty;
        public double SpeechRate { get; set; } = 1.0;
        public string TranslationPromptVersion { get; set; } = "1.0";
        public string SourceLanguage { get; set; } = "Auto";
        public string? CustomApiBaseUrl { get; set; }
        public string? CustomPromptTemplate { get; set; }
        public string? CustomGlossary { get; set; }
        public bool? PreserveProperNouns { get; set; }
        public GlossaryPackage? Glossary { get; set; }
        public long LastPlaybackPositionMs { get; set; } = 0;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime LastModified { get; set; } = DateTime.UtcNow;
        public List<SubtitleItemState> Items { get; set; } = new();
    }

    public class SubtitleItemState
    {
        public int Index { get; set; }
        public long StartTimeTicks { get; set; }
        public long EndTimeTicks { get; set; }
        public string OriginalText { get; set; } = string.Empty;
        public string OriginalTextHash { get; set; } = string.Empty;
        public string TranslatedText { get; set; } = string.Empty;
        public string? AudioFileName { get; set; }
        public string? Voice { get; set; }
        public double SpeechRate { get; set; } = 1.0;
        public AudioSynthesisStatus AudioStatus { get; set; } = AudioSynthesisStatus.Pending;
    }

    public class LoadProjectResult
    {
        public bool Success { get; set; }
        public bool VideoModified { get; set; }
        public bool SubtitlesModified { get; set; }
        public bool VoiceMismatch { get; set; }
        public int RestoredTranslations { get; set; }
        public int RestoredAudios { get; set; }
        public int InvalidatedItems { get; set; }
        public string WarningMessage { get; set; } = string.Empty;

        public static implicit operator bool(LoadProjectResult? result) => result != null && result.Success;
    }

    public class ProjectCacheInfo
    {
        public string DirectoryPath { get; set; } = string.Empty;
        public string FolderName { get; set; } = string.Empty;
        public string VideoFileName { get; set; } = string.Empty;
        public string OriginalVideoPath { get; set; } = string.Empty;
        public long TotalSizeBytes { get; set; }
        public DateTime LastModified { get; set; }
        public int SubtitleCount { get; set; }
        public int AudioFileCount { get; set; }
        public string DisplaySize => FormatBytes(TotalSizeBytes);

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{(bytes / 1024.0):F1} KB";
            if (bytes < 1024 * 1024 * 1024) return $"{(bytes / (1024.0 * 1024.0)):F1} MB";
            return $"{(bytes / (1024.0 * 1024.0 * 1024.0)):F2} GB";
        }
    }

    public class ProjectManager
    {
        public static string ComputeStringSha256(string input)
        {
            using var sha256 = SHA256.Create();
            var bytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(input));
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }

        public static VideoMetadata GetVideoMetadata(string videoPath)
        {
            var meta = new VideoMetadata
            {
                FilePath = !string.IsNullOrEmpty(videoPath) ? Path.GetFullPath(videoPath) : string.Empty
            };

            if (string.IsNullOrEmpty(videoPath) || !File.Exists(videoPath))
            {
                meta.Fingerprint = ComputeStringSha256(videoPath?.ToLowerInvariant() ?? string.Empty);
                return meta;
            }

            var fi = new FileInfo(videoPath);
            meta.FileSize = fi.Length;
            meta.LastWriteTimeUtc = fi.LastWriteTimeUtc;

            using var sha256 = SHA256.Create();
            if (meta.FileSize <= 10 * 1024 * 1024) // <= 10MB
            {
                using var fs = new FileStream(videoPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                byte[] hash = sha256.ComputeHash(fs);
                meta.Fingerprint = BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
            else // > 10MB: fast partial hash (64KB header + 64KB middle + 64KB footer)
            {
                using var fs = new FileStream(videoPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                int chunkSize = 64 * 1024;
                byte[] buffer = new byte[chunkSize * 3];

                int read1 = fs.Read(buffer, 0, chunkSize);

                long midPos = Math.Max(0, (meta.FileSize - chunkSize) / 2);
                fs.Seek(midPos, SeekOrigin.Begin);
                int read2 = fs.Read(buffer, chunkSize, chunkSize);

                long footerPos = Math.Max(0, meta.FileSize - chunkSize);
                fs.Seek(footerPos, SeekOrigin.Begin);
                int read3 = fs.Read(buffer, chunkSize * 2, chunkSize);

                byte[] metaBytes = Encoding.UTF8.GetBytes($"{meta.FileSize}_{meta.LastWriteTimeUtc.Ticks}");
                sha256.TransformBlock(buffer, 0, read1 + read2 + read3, null, 0);
                sha256.TransformFinalBlock(metaBytes, 0, metaBytes.Length);

                meta.Fingerprint = BitConverter.ToString(sha256.Hash!).Replace("-", "").ToLowerInvariant();
            }

            return meta;
        }

        /// <summary>
        /// Tạo cache key dựa trên: full path chuẩn hóa, kích thước file, thời gian sửa đổi (last write time),
        /// và chữ ký nội dung video (fast partial hash).
        /// </summary>
        public static string ComputeVideoHash(string videoPath)
        {
            var meta = GetVideoMetadata(videoPath);
            using var sha256 = SHA256.Create();
            string combined = $"{meta.FilePath.ToLowerInvariant()}_{meta.FileSize}_{meta.LastWriteTimeUtc.Ticks}_{meta.Fingerprint}";
            byte[] bytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(combined));
            return BitConverter.ToString(bytes).Replace("-", "").Substring(0, 16).ToLowerInvariant();
        }

        public static string GetProjectDirectory(string videoPath, string? customCacheDir = null)
        {
            var baseDir = !string.IsNullOrEmpty(customCacheDir) && Directory.Exists(customCacheDir)
                ? customCacheDir
                : SecureStorage.GetDefaultCacheDirectory();

            var hash = ComputeVideoHash(videoPath);
            var safeName = Path.GetFileNameWithoutExtension(videoPath);
            if (string.IsNullOrWhiteSpace(safeName))
            {
                safeName = "video";
            }

            // Xóa ký tự không hợp lệ trong tên folder
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                safeName = safeName.Replace(c, '_');
            }

            var dirName = $"{safeName}_{hash}";
            var projectDir = Path.Combine(baseDir, dirName);
            if (!Directory.Exists(projectDir))
            {
                Directory.CreateDirectory(projectDir);
            }
            return projectDir;
        }

        public static string GetAudioDirectory(string projectDir)
        {
            var audioDir = Path.Combine(projectDir, "audio");
            if (!Directory.Exists(audioDir))
            {
                Directory.CreateDirectory(audioDir);
            }
            return audioDir;
        }

        public static string ComputeSubtitlesHash(SubtitleTrack track)
        {
            if (track == null || track.Count == 0) return string.Empty;
            using var sha256 = SHA256.Create();
            var sb = new StringBuilder();
            foreach (var item in track.Items)
            {
                sb.Append(item.Index).Append('|')
                  .Append(item.StartTime.Ticks).Append('|')
                  .Append(item.EndTime.Ticks).Append('|')
                  .Append(item.OriginalText.Trim()).Append('\n');
            }
            byte[] bytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }

        public static string ComputeTextHash(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            using var md5 = MD5.Create();
            byte[] bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(text.Trim()));
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>
        /// Xác minh tính an toàn của tên file âm thanh trong file state JSON để chống Path Traversal và file hỏng.
        /// </summary>
        public static bool IsSafeAudioFileName(string? fileName, string audioDir, out string fullAudioPath)
        {
            fullAudioPath = string.Empty;
            if (string.IsNullOrWhiteSpace(fileName)) return false;

            // Chống path traversal: không cho phép dấu gạch chéo, ký tự đặc biệt hoặc ..
            if (fileName.IndexOfAny(new[] { '/', '\\' }) >= 0) return false;
            if (fileName.Contains("..", StringComparison.Ordinal)) return false;
            if (Path.GetFileName(fileName) != fileName) return false;

            // Bắt buộc định dạng file .wav
            if (!fileName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) return false;

            string combined = Path.Combine(audioDir, fileName);
            string canonicalAudioDir = Path.GetFullPath(audioDir);
            if (!canonicalAudioDir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
            {
                canonicalAudioDir += Path.DirectorySeparatorChar;
            }

            string canonicalPath = Path.GetFullPath(combined);
            if (!canonicalPath.StartsWith(canonicalAudioDir, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!File.Exists(canonicalPath)) return false;

            var fi = new FileInfo(canonicalPath);
            if (fi.Length <= 44) return false; // File WAV rỗng hoặc hỏng header

            // Kiểm tra Magic Bytes WAV Header (RIFF....WAVE)
            try
            {
                using var fs = new FileStream(canonicalPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (fs.Length < 12) return false;
                var header = new byte[12];
                if (fs.Read(header, 0, 12) != 12) return false;
                if (header[0] != 0x52 || header[1] != 0x49 || header[2] != 0x46 || header[3] != 0x46) return false; // "RIFF"
                if (header[8] != 0x57 || header[9] != 0x41 || header[10] != 0x56 || header[11] != 0x45) return false; // "WAVE"
            }
            catch
            {
                return false;
            }

            fullAudioPath = canonicalPath;
            return true;
        }

        /// <summary>
        /// Lưu trạng thái dự án nguyên tử (atomic write) bao gồm schema version, video info, voice, model, speed, hash phụ đề.
        /// </summary>
        public static void SaveProjectState(
            string videoPath,
            SubtitleTrack track,
            string? customCacheDir = null,
            AppSettings? settings = null,
            string? subtitlePath = null)
        {
            if (string.IsNullOrEmpty(videoPath) || track == null) return;

            var projectDir = GetProjectDirectory(videoPath, customCacheDir);
            var videoMeta = GetVideoMetadata(videoPath);

            var state = new ProjectState
            {
                SchemaVersion = 2,
                VideoPath = videoPath,
                VideoInfo = videoMeta,
                SubtitlePath = subtitlePath ?? string.Empty,
                OriginalSubtitlesHash = ComputeSubtitlesHash(track),
                Model = settings?.SelectedModel ?? string.Empty,
                Voice = settings?.SelectedVoice ?? string.Empty,
                SpeechRate = settings?.SpeechRate ?? 1.0,
                SourceLanguage = settings?.SourceLanguage ?? "Auto",
                TranslationPromptVersion = "1.0",
                LastModified = DateTime.UtcNow
            };

            foreach (var item in track.Items)
            {
                state.Items.Add(new SubtitleItemState
                {
                    Index = item.Index,
                    StartTimeTicks = item.StartTime.Ticks,
                    EndTimeTicks = item.EndTime.Ticks,
                    OriginalText = item.OriginalText,
                    OriginalTextHash = ComputeTextHash(item.OriginalText),
                    TranslatedText = item.TranslatedText,
                    AudioFileName = !string.IsNullOrEmpty(item.AudioFilePath) ? Path.GetFileName(item.AudioFilePath) : null,
                    Voice = settings?.SelectedVoice ?? state.Voice,
                    SpeechRate = settings?.SpeechRate ?? state.SpeechRate,
                    AudioStatus = item.AudioStatus
                });
            }

            var statePath = Path.Combine(projectDir, "project_state.json");
            var json = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
            SecureStorage.WriteFileAtomic(statePath, json, Encoding.UTF8);

            // Đồng thời xuất và lưu file SRT tiếng Việt trong thư mục dự án một cách atomic
            var srtPath = Path.Combine(projectDir, "subtitles_vi.srt");
            SubtitleParser.SaveSrtFile(srtPath, track.Items, useTranslatedText: true);
        }

        /// <summary>
        /// Tải trạng thái dự án, xác thực toàn diện Video, Phụ đề, Voice, Speech Rate, Index, Timestamp và Audio File an toàn.
        /// </summary>
        public static LoadProjectResult LoadProjectState(
            string videoPath,
            SubtitleTrack track,
            string? customCacheDir = null,
            AppSettings? settings = null,
            string? subtitlePath = null)
        {
            var result = new LoadProjectResult();
            if (string.IsNullOrEmpty(videoPath) || track == null) return result;

            var projectDir = GetProjectDirectory(videoPath, customCacheDir);
            var statePath = Path.Combine(projectDir, "project_state.json");
            if (!File.Exists(statePath)) return result;

            try
            {
                var json = File.ReadAllText(statePath, Encoding.UTF8);
                var state = JsonSerializer.Deserialize<ProjectState>(json);
                if (state == null) return result;

                // 1. Kiểm tra tính toàn vẹn của Video (Video change detection)
                if (File.Exists(videoPath))
                {
                    var currentVideoMeta = GetVideoMetadata(videoPath);
                    if (state.VideoInfo != null && state.VideoInfo.FileSize > 0)
                    {
                        if (state.VideoInfo.FileSize != currentVideoMeta.FileSize ||
                            (!string.IsNullOrEmpty(state.VideoInfo.Fingerprint) &&
                             !string.IsNullOrEmpty(currentVideoMeta.Fingerprint) &&
                             !string.Equals(state.VideoInfo.Fingerprint, currentVideoMeta.Fingerprint, StringComparison.OrdinalIgnoreCase)))
                        {
                            result.VideoModified = true;
                            result.WarningMessage = $"Tệp video '{Path.GetFileName(videoPath)}' đã bị thay đổi kích thước hoặc nội dung kể từ lần lưu trước. Đang làm mới bộ nhớ đệm.";
                        }
                    }
                }

                // 2. Kiểm tra Voice Mismatch (nếu người dùng đổi giọng đọc khác trong cài đặt)
                bool isVoiceDifferent = false;
                if (settings != null && !string.IsNullOrWhiteSpace(settings.SelectedVoice) &&
                    !string.IsNullOrWhiteSpace(state.Voice) &&
                    !string.Equals(state.Voice, settings.SelectedVoice, StringComparison.OrdinalIgnoreCase))
                {
                    isVoiceDifferent = true;
                    result.VoiceMismatch = true;
                }

                // 3. Kiểm tra Subtitle Hash toàn cục
                string currentSubHash = ComputeSubtitlesHash(track);
                if (!string.IsNullOrEmpty(state.OriginalSubtitlesHash) &&
                    !string.IsNullOrEmpty(currentSubHash) &&
                    !string.Equals(state.OriginalSubtitlesHash, currentSubHash, StringComparison.OrdinalIgnoreCase))
                {
                    result.SubtitlesModified = true;
                }

                var audioDir = GetAudioDirectory(projectDir);
                var stateDict = new Dictionary<int, SubtitleItemState>();
                foreach (var s in state.Items)
                {
                    if (s.Index > 0)
                    {
                        stateDict[s.Index] = s;
                    }
                }

                foreach (var item in track.Items)
                {
                    if (!stateDict.TryGetValue(item.Index, out var s))
                    {
                        continue;
                    }

                    // Validate Index và Timestamp hợp lệ
                    if (s.Index <= 0) continue;
                    if (s.StartTimeTicks > 0 && s.EndTimeTicks > 0 && s.StartTimeTicks >= s.EndTimeTicks)
                    {
                        continue; // Timestamp không hợp lệ
                    }

                    // Kiểm tra xem câu gốc có bị chỉnh sửa không
                    bool originalTextChanged = false;
                    if (!string.IsNullOrWhiteSpace(s.OriginalText) && !string.IsNullOrWhiteSpace(item.OriginalText))
                    {
                        if (!string.Equals(s.OriginalText.Trim(), item.OriginalText.Trim(), StringComparison.Ordinal))
                        {
                            originalTextChanged = true;
                        }
                    }

                    // Nếu câu gốc bị thay đổi: Invalidate cả bản dịch lẫn âm thanh
                    if (originalTextChanged)
                    {
                        result.InvalidatedItems++;
                        item.TranslatedText = string.Empty;
                        item.AudioFilePath = null;
                        item.AudioStatus = AudioSynthesisStatus.Pending;
                        continue;
                    }

                    // Khôi phục bản dịch nếu có
                    if (string.IsNullOrWhiteSpace(item.TranslatedText) && !string.IsNullOrWhiteSpace(s.TranslatedText))
                    {
                        item.TranslatedText = s.TranslatedText;
                        result.RestoredTranslations++;
                    }

                    // Nếu thời điểm phụ đề bị dịch chuyển lệch quá nhiều (> 250ms), invalidate audio
                    if (s.StartTimeTicks > 0 && Math.Abs(s.StartTimeTicks - item.StartTime.Ticks) > TimeSpan.FromMilliseconds(250).Ticks)
                    {
                        result.InvalidatedItems++;
                        item.AudioFilePath = null;
                        item.AudioStatus = AudioSynthesisStatus.Pending;
                        continue;
                    }

                    // Nếu Voice đã đổi khác giọng hiện tại, không dùng lại file audio cũ
                    if (isVoiceDifferent || (s.Voice != null && settings != null && !string.Equals(s.Voice, settings.SelectedVoice, StringComparison.OrdinalIgnoreCase)))
                    {
                        result.InvalidatedItems++;
                        item.AudioFilePath = null;
                        item.AudioStatus = AudioSynthesisStatus.Pending;
                        continue;
                    }

                    // Kiểm tra và khôi phục Audio File an toàn
                    if (!string.IsNullOrEmpty(s.AudioFileName) && IsSafeAudioFileName(s.AudioFileName, audioDir, out string fullAudioPath))
                    {
                        item.AudioFilePath = fullAudioPath;
                        item.AudioStatus = AudioSynthesisStatus.Completed;
                        result.RestoredAudios++;
                    }
                }

                result.Success = true;
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.WarningMessage = $"Không thể đọc tệp trạng thái dự án: {ex.Message}";
                return result;
            }
        }

        public static void ClearProjectCache(string videoPath, string? customCacheDir = null)
        {
            if (string.IsNullOrEmpty(videoPath)) return;
            var projectDir = GetProjectDirectory(videoPath, customCacheDir);
            if (Directory.Exists(projectDir))
            {
                Directory.Delete(projectDir, true);
            }
        }

        public static long GetDirectorySize(string dirPath)
        {
            if (!Directory.Exists(dirPath)) return 0;
            long size = 0;
            try
            {
                var dir = new DirectoryInfo(dirPath);
                foreach (var file in dir.EnumerateFiles("*", SearchOption.AllDirectories))
                {
                    try { size += file.Length; }
                    catch (Exception ex) { SafeDiagnosticLogger.Debug($"Lỗi đọc kích thước tệp: {file.FullName}", ex); }
                }
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Debug($"Lỗi quét thư mục để tính dung lượng: {dirPath}", ex);
            }
            return size;
        }

        public static List<ProjectCacheInfo> GetAllProjectCaches(string? customCacheDir = null)
        {
            var list = new List<ProjectCacheInfo>();
            string baseDir = !string.IsNullOrEmpty(customCacheDir) && Directory.Exists(customCacheDir)
                ? customCacheDir
                : SecureStorage.GetDefaultCacheDirectory();

            if (!Directory.Exists(baseDir)) return list;

            foreach (var subDir in Directory.GetDirectories(baseDir))
            {
                try
                {
                    var dirInfo = new DirectoryInfo(subDir);
                    var stateFile = Path.Combine(subDir, "project_state.json");
                    string videoPath = string.Empty;
                    int subCount = 0;
                    int audioCount = 0;
                    DateTime lastMod = dirInfo.LastWriteTimeUtc;

                    if (File.Exists(stateFile))
                    {
                        try
                        {
                            var json = File.ReadAllText(stateFile);
                            using var doc = JsonDocument.Parse(json);
                            if (doc.RootElement.TryGetProperty("VideoPath", out var vpProp))
                            {
                                videoPath = vpProp.GetString() ?? string.Empty;
                            }
                            if (doc.RootElement.TryGetProperty("Items", out var itemsProp) && itemsProp.ValueKind == JsonValueKind.Array)
                            {
                                subCount = itemsProp.GetArrayLength();
                            }
                            if (doc.RootElement.TryGetProperty("LastModified", out var lmProp) && lmProp.TryGetDateTime(out var dt))
                            {
                                lastMod = dt;
                            }
                        }
                        catch (Exception ex)
                        {
                            SafeDiagnosticLogger.Debug($"Lỗi phân tích stateFile cache: {stateFile}", ex);
                        }
                    }

                    var audioDir = Path.Combine(subDir, "audio");
                    if (Directory.Exists(audioDir))
                    {
                        try
                        {
                            audioCount = Directory.GetFiles(audioDir, "*.wav").Length;
                        }
                        catch (Exception ex)
                        {
                            SafeDiagnosticLogger.Debug($"Lỗi đếm số tệp wav trong {audioDir}", ex);
                        }
                    }

                    long totalBytes = GetDirectorySize(subDir);
                    string videoName = !string.IsNullOrEmpty(videoPath)
                        ? Path.GetFileName(videoPath)
                        : dirInfo.Name;

                    list.Add(new ProjectCacheInfo
                    {
                        DirectoryPath = subDir,
                        FolderName = dirInfo.Name,
                        VideoFileName = videoName,
                        OriginalVideoPath = videoPath,
                        TotalSizeBytes = totalBytes,
                        LastModified = lastMod.ToLocalTime(),
                        SubtitleCount = subCount,
                        AudioFileCount = audioCount
                    });
                }
                catch (Exception ex)
                {
                    SafeDiagnosticLogger.Debug($"Lỗi nạp thông tin cache của thư mục {subDir}", ex);
                }
            }

            return list;
        }

        public static long GetTotalCacheSizeBytes(string? customCacheDir = null)
        {
            var caches = GetAllProjectCaches(customCacheDir);
            long total = 0;
            foreach (var c in caches)
            {
                total += c.TotalSizeBytes;
            }
            return total;
        }

        public static int CleanupOldCaches(TimeSpan maxAge, long maxTotalSizeBytes = 5L * 1024 * 1024 * 1024, string? customCacheDir = null)
        {
            var caches = GetAllProjectCaches(customCacheDir);
            int deletedCount = 0;
            DateTime cutoff = DateTime.Now - maxAge;

            var remaining = new List<ProjectCacheInfo>();
            foreach (var c in caches)
            {
                if (c.LastModified < cutoff)
                {
                    if (DeleteProjectCacheByDir(c.DirectoryPath))
                    {
                        deletedCount++;
                    }
                }
                else
                {
                    remaining.Add(c);
                }
            }

            long currentTotal = 0;
            foreach (var r in remaining) currentTotal += r.TotalSizeBytes;

            if (currentTotal > maxTotalSizeBytes)
            {
                remaining.Sort((a, b) => a.LastModified.CompareTo(b.LastModified)); // cũ nhất lên đầu
                foreach (var r in remaining)
                {
                    if (currentTotal <= maxTotalSizeBytes) break;
                    if (DeleteProjectCacheByDir(r.DirectoryPath))
                    {
                        deletedCount++;
                        currentTotal -= r.TotalSizeBytes;
                    }
                }
            }

            return deletedCount;
        }

        public static bool DeleteProjectCacheByDir(string projectDir)
        {
            try
            {
                if (Directory.Exists(projectDir))
                {
                    Directory.Delete(projectDir, true);
                    return true;
                }
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Warning($"Lỗi xóa thư mục cache dự án {projectDir}", ex);
            }
            return false;
        }
    }
}
