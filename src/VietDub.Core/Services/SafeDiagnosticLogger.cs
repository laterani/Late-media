using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Common;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    public enum LogSeverity
    {
        Debug,
        Information,
        Info = Information,
        Warning,
        Error
    }

    /// <summary>
    /// Hệ thống ghi log kỹ thuật và chẩn đoán an toàn (Safe Diagnostic Logger):
    /// - Hỗ trợ phân cấp độ chuẩn: Debug, Information, Warning, Error.
    /// - Tự động che toàn bộ khóa API (OpenAI, Gemini, Groq, Anthropic), Bearer token, mật khẩu trước khi ghi/xuất log.
    /// - Tôn trọng quyền riêng tư: Tuyệt đối không ghi nội dung phụ đề/bản dịch trừ khi người dùng bật tùy chọn.
    /// - Cung cấp tính năng xuất gói chẩn đoán an toàn (Export Diagnostic Bundle) dạng tệp ZIP.
    /// </summary>
    public static class SafeDiagnosticLogger
    {
        private static readonly ConcurrentQueue<string> RecentLogs = new();
        private const int MaxInMemoryLogs = 2000;
        private static readonly object FileLock = new();

        private static readonly Regex BearerTokenRegex = new(@"Bearer\s+([A-Za-z0-9_\-\.]{8,})", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex OpenAIKeyRegex = new(@"\b(sk-[A-Za-z0-9_\-]{8,})\b", RegexOptions.Compiled);
        private static readonly Regex GeminiKeyRegex = new(@"\b(AIza[A-Za-z0-9_\-]{8,})\b", RegexOptions.Compiled);
        private static readonly Regex GroqKeyRegex = new(@"\b(gsk_[A-Za-z0-9_\-]{8,})\b", RegexOptions.Compiled);
        private static readonly Regex PasswordRegex = new(@"""(?:password|apiKey|api_key|secret|token)""\s*:\s*""[^""]+""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex QueryApiKeyRegex = new(@"([?&](?:api_key|key|token)=)([^&\s""']+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// Khử bỏ và che giấu toàn bộ thông tin nhạy cảm (Khóa API, Token, Password) khỏi văn bản log.
        /// </summary>
        public static string Sanitize(string input)
        {
            if (string.IsNullOrEmpty(input)) return input;

            string sanitized = BearerTokenRegex.Replace(input, "Bearer [REDACTED_API_KEY]");
            sanitized = OpenAIKeyRegex.Replace(sanitized, "sk-[REDACTED]");
            sanitized = GeminiKeyRegex.Replace(sanitized, "AIza[REDACTED]");
            sanitized = GroqKeyRegex.Replace(sanitized, "gsk_[REDACTED]");
            sanitized = PasswordRegex.Replace(sanitized, @"""[SECRET]"": ""[REDACTED]""");
            sanitized = QueryApiKeyRegex.Replace(sanitized, "$1[REDACTED]");
            return sanitized;
        }

        public static void Debug(string message, Exception? ex = null)
        {
            string fullMsg = ex != null ? $"{message} | Ngoại lệ: {ex.GetType().Name}: {ex.Message}" : message;
            Log(LogSeverity.Debug, fullMsg);
        }

        public static void Information(string message)
        {
            Log(LogSeverity.Information, message);
        }

        public static void Warning(string message, Exception? ex = null)
        {
            string fullMsg = ex != null ? $"{message} | Ngoại lệ: {ex.GetType().Name}: {ex.Message}" : message;
            Log(LogSeverity.Warning, fullMsg);
        }

        public static void Error(string message, Exception? ex = null)
        {
            string fullMsg = ex != null ? $"{message} | Ngoại lệ: {ex.GetType().Name}: {ex.Message}" : message;
            Log(LogSeverity.Error, fullMsg);
        }

        public static void Log(LogSeverity severity, string message, bool isSubtitleContent = false, bool allowSubtitleLogging = false)
        {
            if (isSubtitleContent && !allowSubtitleLogging)
            {
                message = $"[NỘI DUNG PHỤ ĐỀ ĐÃ ĐƯỢC ẨN ĐỂ BẢO VỆ QUYỀN RIÊNG TƯ - Độ dài: {message.Length} ký tự]";
            }

            string sanitized = Sanitize(message);
            string entry = $"[{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff}] [{severity}] {sanitized}";

            RecentLogs.Enqueue(entry);
            while (RecentLogs.Count > MaxInMemoryLogs && RecentLogs.TryDequeue(out _)) { }

            try
            {
                string logPath = GetLogFilePath();
                lock (FileLock)
                {
                    File.AppendAllText(logPath, entry + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch (Exception writeEx)
            {
                System.Diagnostics.Debug.WriteLine($"[SafeDiagnosticLogger Write Failure]: {writeEx.Message}");
            }
        }

        public static string GetLogFilePath()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VietDubPlayer", AppConstants.LogsSubdir);
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            return Path.Combine(dir, $"vietdub_{DateTime.UtcNow:yyyyMMdd}.log");
        }

        public static IReadOnlyList<string> GetRecentLogs() => RecentLogs.ToArray();

        public static async Task<string> ExportDiagnosticBundleAsync(string destinationZipPath, AppSettings settings, CancellationToken ct = default)
        {
            string stagingDir = Path.Combine(Path.GetTempPath(), $"vietdub_diag_{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(stagingDir);

                // 1. Ghi tệp logs
                string logsText = string.Join(Environment.NewLine, GetRecentLogs());
                await File.WriteAllTextAsync(Path.Combine(stagingDir, "diagnostics.log"), logsText, Encoding.UTF8, ct);

                // 2. Ghi thông tin hệ thống (System Info)
                var sysInfo = new
                {
                    AppVersion = AppConstants.CurrentAppVersion,
                    OSDescription = RuntimeInformation.OSDescription,
                    OSArchitecture = RuntimeInformation.OSArchitecture.ToString(),
                    ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
                    FrameworkDescription = RuntimeInformation.FrameworkDescription,
                    EnvironmentVersion = Environment.Version.ToString(),
                    ProcessorCount = Environment.ProcessorCount,
                    WorkingSetBytes = Environment.WorkingSet,
                    CurrentVlcVersion = settings.CurrentVlcVersion,
                    AppTheme = settings.AppTheme,
                    TimestampUtc = DateTime.UtcNow
                };
                string sysInfoJson = JsonSerializer.Serialize(sysInfo, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(Path.Combine(stagingDir, "system_info.json"), sysInfoJson, Encoding.UTF8, ct);

                // 3. Ghi cấu hình đã được làm sạch hoàn toàn khóa bảo mật
                var sanitizedSettings = new
                {
                    settings.BaseUrl,
                    settings.SelectedModel,
                    settings.SourceLanguage,
                    settings.BatchSize,
                    settings.SelectedVoice,
                    settings.SpeechRate,
                    settings.AutoFitSpeechRate,
                    settings.DubbingVolumePercent,
                    settings.OriginalAudioVolumePercent,
                    settings.SubtitleMode,
                    settings.AutoCheckVlcUpdates,
                    settings.PreBufferSubtitleMinutes,
                    settings.PreBufferTtsMinutes,
                    settings.RequestDelayMs,
                    settings.ForceOfflineMode,
                    settings.LogSubtitleContent,
                    ApiKey = "[PROTECTED_BY_DPAPI_NOT_EXPORTED]"
                };
                string configJson = JsonSerializer.Serialize(sanitizedSettings, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(Path.Combine(stagingDir, "config_sanitized.json"), configJson, Encoding.UTF8, ct);

                // 4. Tạo tệp ZIP
                string? destDir = Path.GetDirectoryName(destinationZipPath);
                if (!string.IsNullOrEmpty(destDir) && !Directory.Exists(destDir))
                {
                    Directory.CreateDirectory(destDir);
                }

                if (File.Exists(destinationZipPath))
                {
                    File.Delete(destinationZipPath);
                }

                ZipFile.CreateFromDirectory(stagingDir, destinationZipPath, CompressionLevel.Optimal, false);
                return destinationZipPath;
            }
            finally
            {
                if (Directory.Exists(stagingDir))
                {
                    try
                    {
                        Directory.Delete(stagingDir, true);
                    }
                    catch (Exception ex)
                    {
                        Debug($"Không thể dọn thư mục staging chẩn đoán: {stagingDir}", ex);
                    }
                }
            }
        }
    }
}
