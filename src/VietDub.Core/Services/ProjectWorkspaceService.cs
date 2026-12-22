using System;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Common;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    /// <summary>
    /// Quản lý không gian làm việc dự án (Project Workspace).
    /// Cho phép đóng gói toàn bộ video metadata, phụ đề gốc, bản dịch, tệp âm thanh WAV,
    /// hồ sơ nhân vật, từ điển thuật ngữ và cài đặt vào một tệp dự án duy nhất (.vdp - VietDub Project).
    /// </summary>
    public static class ProjectWorkspaceService
    {
        public const string ProjectExtension = ".vdp";

        public static async Task<string> ExportProjectPackageAsync(
            string destinationVdpPath,
            string videoPath,
            SubtitleTrack track,
            AppSettings settings,
            GlossaryPackage? glossary = null,
            long currentPlaybackPositionMs = 0,
            CancellationToken ct = default)
        {
            if (string.IsNullOrWhiteSpace(destinationVdpPath))
            {
                throw new ArgumentException("Đường dẫn tệp dự án không hợp lệ.", nameof(destinationVdpPath));
            }

            string stagingDir = Path.Combine(Path.GetTempPath(), $"vdp_export_{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(stagingDir);

                // 1. Lưu project state JSON
                string projectDir = ProjectManager.GetProjectDirectory(videoPath, settings.CustomCacheDirectory);
                string sourceAudioDir = ProjectManager.GetAudioDirectory(projectDir);

                var state = new ProjectState
                {
                    SchemaVersion = 2,
                    VideoPath = videoPath,
                    VideoInfo = ProjectManager.GetVideoMetadata(videoPath),
                    SubtitlePath = settings.LastOpenedSubtitlePath ?? string.Empty,
                    OriginalSubtitlesHash = ProjectManager.ComputeSubtitlesHash(track),
                    Model = settings.SelectedModel,
                    Voice = settings.SelectedVoice,
                    SpeechRate = settings.SpeechRate,
                    SourceLanguage = settings.SourceLanguage,
                    CustomPromptTemplate = settings.PromptTemplate,
                    CustomGlossary = settings.GlossaryTerms,
                    PreserveProperNouns = settings.PreserveProperNouns,
                    Glossary = glossary ?? new GlossaryPackage(),
                    LastPlaybackPositionMs = currentPlaybackPositionMs,
                    LastModified = DateTime.UtcNow
                };

                string stagingAudioDir = Path.Combine(stagingDir, "audio");
                Directory.CreateDirectory(stagingAudioDir);

                foreach (var item in track.Items)
                {
                    string? localAudioFileName = null;
                    if (!string.IsNullOrEmpty(item.AudioFilePath) && File.Exists(item.AudioFilePath))
                    {
                        string fileName = Path.GetFileName(item.AudioFilePath);
                        string destWav = Path.Combine(stagingAudioDir, fileName);
                        File.Copy(item.AudioFilePath, destWav, overwrite: true);
                        localAudioFileName = fileName;
                    }

                    state.Items.Add(new SubtitleItemState
                    {
                        Index = item.Index,
                        StartTimeTicks = item.StartTime.Ticks,
                        EndTimeTicks = item.EndTime.Ticks,
                        OriginalText = item.OriginalText,
                        OriginalTextHash = ProjectManager.ComputeStringSha256(item.OriginalText),
                        TranslatedText = item.TranslatedText,
                        AudioFileName = localAudioFileName,
                        Voice = settings.SelectedVoice,
                        SpeechRate = item.SpeechRateUsed,
                        AudioStatus = item.AudioStatus
                    });
                }

                // Ghi project.json
                string stateJson = JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(Path.Combine(stagingDir, "project.json"), stateJson, Encoding.UTF8, ct);

                // Ghi subtitles_original.srt
                string originalSrt = SubtitleParser.ExportSrt(track.Items, useTranslatedText: false);
                await File.WriteAllTextAsync(Path.Combine(stagingDir, "subtitles_original.srt"), originalSrt, Encoding.UTF8, ct);

                // Ghi subtitles_vi.srt
                string translatedSrt = SubtitleParser.ExportSrt(track.Items, useTranslatedText: true);
                await File.WriteAllTextAsync(Path.Combine(stagingDir, "subtitles_vi.srt"), translatedSrt, Encoding.UTF8, ct);

                // Ghi glossary.json
                if (glossary != null)
                {
                    string glossaryJson = JsonSerializer.Serialize(glossary, new JsonSerializerOptions { WriteIndented = true });
                    await File.WriteAllTextAsync(Path.Combine(stagingDir, "glossary.json"), glossaryJson, Encoding.UTF8, ct);
                }

                // Đảm bảo thư mục đích tồn tại
                string? destDir = Path.GetDirectoryName(destinationVdpPath);
                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                {
                    Directory.CreateDirectory(destDir);
                }

                if (File.Exists(destinationVdpPath))
                {
                    File.Delete(destinationVdpPath);
                }

                // Nén thành tệp .vdp (ZIP)
                ZipFile.CreateFromDirectory(stagingDir, destinationVdpPath, CompressionLevel.Optimal, includeBaseDirectory: false);
                return destinationVdpPath;
            }
            finally
            {
                if (Directory.Exists(stagingDir))
                {
                    try { Directory.Delete(stagingDir, true); }
                    catch (Exception ex) { SafeDiagnosticLogger.Debug($"Lỗi dọn thư mục staging export: {stagingDir}", ex); }
                }
            }
        }

        public static async Task<ProjectState> ImportProjectPackageAsync(
            string vdpFilePath,
            SubtitleTrack targetTrack,
            string? extractBaseDir = null,
            CancellationToken ct = default)
        {
            if (!File.Exists(vdpFilePath))
            {
                throw new FileNotFoundException("Tệp dự án không tồn tại.", vdpFilePath);
            }

            string stagingDir = Path.Combine(Path.GetTempPath(), $"vdp_import_{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(stagingDir);

                // Giải nén an toàn chống Zip Slip và Zip Bomb
                const int maxEntries = 10000;
                const long maxTotalBytes = 2L * 1024 * 1024 * 1024; // 2 GB
                long totalExtractedBytes = 0;
                int entryCount = 0;

                string fullStagingDir = Path.GetFullPath(stagingDir);
                if (!fullStagingDir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                {
                    fullStagingDir += Path.DirectorySeparatorChar;
                }

                using (var archive = ZipFile.OpenRead(vdpFilePath))
                {
                    foreach (var entry in archive.Entries)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (++entryCount > maxEntries)
                        {
                            throw new InvalidDataException("Gói dự án chứa quá nhiều tệp tin (vượt ngưỡng an toàn).");
                        }

                        string destPath = Path.GetFullPath(Path.Combine(stagingDir, entry.FullName));
                        if (!destPath.StartsWith(fullStagingDir, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new SecurityException($"Phát hiện nguy cơ Zip Slip trong tệp dự án: {entry.FullName}");
                        }

                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(destPath);
                        }
                        else
                        {
                            totalExtractedBytes += entry.Length;
                            if (totalExtractedBytes > maxTotalBytes)
                            {
                                throw new InvalidDataException("Dung lượng giải nén gói dự án vượt quá giới hạn an toàn (2 GB).");
                            }

                            string? entryDir = Path.GetDirectoryName(destPath);
                            if (!string.IsNullOrEmpty(entryDir))
                            {
                                Directory.CreateDirectory(entryDir);
                            }
                            entry.ExtractToFile(destPath, overwrite: true);
                        }
                    }
                }

                string projectJsonPath = Path.Combine(stagingDir, "project.json");
                if (!File.Exists(projectJsonPath))
                {
                    throw new InvalidDataException("Tệp dự án không hợp lệ: Thiếu project.json.");
                }

                string json = await File.ReadAllTextAsync(projectJsonPath, Encoding.UTF8, ct);
                var state = JsonSerializer.Deserialize<ProjectState>(json);
                if (state == null)
                {
                    throw new InvalidDataException("Không thể đọc thông tin project.json.");
                }

                // Thư mục lưu audio thực tế trên máy
                string targetProjectDir = ProjectManager.GetProjectDirectory(state.VideoPath, extractBaseDir);
                string targetAudioDir = ProjectManager.GetAudioDirectory(targetProjectDir);
                Directory.CreateDirectory(targetAudioDir);

                string stagingAudioDir = Path.Combine(stagingDir, "audio");
                if (Directory.Exists(stagingAudioDir))
                {
                    foreach (var file in Directory.EnumerateFiles(stagingAudioDir, "*.wav"))
                    {
                        string destFile = Path.Combine(targetAudioDir, Path.GetFileName(file));
                        File.Copy(file, destFile, overwrite: true);
                    }
                }

                // Đọc glossary.json nếu có
                string glossaryPath = Path.Combine(stagingDir, "glossary.json");
                if (File.Exists(glossaryPath))
                {
                    string gJson = await File.ReadAllTextAsync(glossaryPath, Encoding.UTF8, ct);
                    state.Glossary = JsonSerializer.Deserialize<GlossaryPackage>(gJson);
                }

                // Nạp items vào track
                var items = new System.Collections.Generic.List<SubtitleItem>();
                foreach (var s in state.Items)
                {
                    string? wavFullPath = null;
                    if (!string.IsNullOrEmpty(s.AudioFileName))
                    {
                        string safeFileName = Path.GetFileName(s.AudioFileName);
                        string candidate = Path.Combine(targetAudioDir, safeFileName);
                        if (PathSecurityValidator.ValidateExistingFile(candidate, targetAudioDir, out string canonicalWav))
                        {
                            wavFullPath = canonicalWav;
                        }
                    }

                    items.Add(new SubtitleItem
                    {
                        Index = s.Index,
                        StartTime = TimeSpan.FromTicks(s.StartTimeTicks),
                        EndTime = TimeSpan.FromTicks(s.EndTimeTicks),
                        OriginalText = s.OriginalText,
                        TranslatedText = s.TranslatedText,
                        AudioFilePath = wavFullPath,
                        SpeechRateUsed = s.SpeechRate,
                        AudioStatus = wavFullPath != null ? AudioSynthesisStatus.Completed : s.AudioStatus
                    });
                }

                targetTrack.SetItems(items);
                return state;
            }
            finally
            {
                if (Directory.Exists(stagingDir))
                {
                    try { Directory.Delete(stagingDir, true); }
                    catch (Exception ex) { SafeDiagnosticLogger.Debug($"Lỗi dọn thư mục staging export: {stagingDir}", ex); }
                }
            }
        }
    }
}
