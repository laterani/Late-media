using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VietDub.Core.Services
{
    public class PiperTtsEngine : ITtsEngine
    {
        private readonly SemaphoreSlim _semaphore = new(1, 1);
        private string? _piperExePath;
        private string? _voicesDir;
        private readonly bool _isCustomSpecified;

        public string Name => "Piper TTS (Offline)";

        public bool IsAvailable => !string.IsNullOrEmpty(FindPiperExecutable());

        public PiperTtsEngine()
        {
            // Khởi tạo lười (lazy): chỉ tìm piper.exe khi cần kiểm tra hoặc tổng hợp giọng đọc
        }

        public PiperTtsEngine(string? customPiperExe, string? customVoicesDir = null)
        {
            _piperExePath = customPiperExe;
            _voicesDir = customVoicesDir;
            _isCustomSpecified = true;
        }

        /// <summary>
        /// Tìm tệp thực thi Piper TTS (piper.exe), ưu tiên AppContext.BaseDirectory và kiểm tra tính toàn vẹn PE 64-bit.
        /// Không phụ thuộc vào Directory.GetCurrentDirectory() để ngăn chặn rủi ro binary hijacking.
        /// </summary>
        public string? FindPiperExecutable()
        {
            if (_isCustomSpecified)
            {
                if (_piperExePath != null && File.Exists(_piperExePath) && IsValidPe64(_piperExePath))
                    return _piperExePath;
                return null;
            }

            if (_piperExePath != null && File.Exists(_piperExePath) && IsValidPe64(_piperExePath))
                return _piperExePath;

            string baseDir = AppContext.BaseDirectory;

            // 1. Kiểm tra trực tiếp các vị trí an toàn trong thư mục ứng dụng
            string[] directCandidates =
            {
                Path.Combine(baseDir, "tools", "piper", "piper.exe"),
                Path.Combine(baseDir, "runtimes", "piper", "piper.exe"),
                Path.Combine(baseDir, "piper.exe")
            };

            foreach (var candidate in directCandidates)
            {
                if (File.Exists(candidate) && IsValidPe64(candidate))
                {
                    _piperExePath = Path.GetFullPath(candidate);
                    _voicesDir = Path.Combine(Path.GetDirectoryName(_piperExePath)!, "voices");
                    return _piperExePath;
                }
            }

            // 2. Tìm ngược lên các thư mục cha từ AppContext.BaseDirectory (hỗ trợ môi trường phát triển / Debug / Test)
            var dir = new DirectoryInfo(baseDir);
            for (int i = 0; i < 6 && dir != null; i++)
            {
                string candidate = Path.Combine(dir.FullName, "tools", "piper", "piper.exe");
                if (File.Exists(candidate) && IsValidPe64(candidate))
                {
                    _piperExePath = Path.GetFullPath(candidate);
                    _voicesDir = Path.Combine(Path.GetDirectoryName(_piperExePath)!, "voices");
                    return _piperExePath;
                }
                dir = dir.Parent;
            }

            return null;
        }

        /// <summary>
        /// Kiểm tra tệp thực thi có đúng là định dạng Windows PE 64-bit (AMD64) hợp lệ hay không.
        /// </summary>
        public static bool IsValidPe64(string filePath)
        {
            try
            {
                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return false;
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var reader = new BinaryReader(fs);
                if (fs.Length < 64) return false;
                if (reader.ReadUInt16() != 0x5A4D) return false; // "MZ"
                fs.Seek(0x3C, SeekOrigin.Begin);
                int peOffset = reader.ReadInt32();
                if (peOffset <= 0 || peOffset + 24 > fs.Length) return false;
                fs.Seek(peOffset, SeekOrigin.Begin);
                if (reader.ReadUInt32() != 0x00004550) return false; // "PE\0\0"
                ushort machine = reader.ReadUInt16();
                return machine == 0x8664; // AMD64 (x64)
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Lấy thư mục chứa các mô hình giọng nói đã được xác minh.
        /// </summary>
        public string GetVoicesDirectory()
        {
            FindPiperExecutable();
            if (!string.IsNullOrEmpty(_voicesDir) && Directory.Exists(_voicesDir))
            {
                return _voicesDir;
            }

            string baseVoices = Path.Combine(AppContext.BaseDirectory, "tools", "piper", "voices");
            return baseVoices;
        }

        /// <summary>
        /// Lấy danh sách tên các mô hình giọng nói ONNX có sẵn trong thư mục voices.
        /// </summary>
        public List<string> GetAvailableVoices()
        {
            var voices = new List<string>();
            var voicesDir = GetVoicesDirectory();
            if (Directory.Exists(voicesDir))
            {
                foreach (var file in Directory.EnumerateFiles(voicesDir, "*.onnx"))
                {
                    voices.Add(Path.GetFileNameWithoutExtension(file));
                }
            }
            return voices;
        }

        /// <summary>
        /// Lấy đường dẫn tệp mô hình giọng nói ONNX, xác minh nghiêm ngặt nằm trong thư mục voices được phép
        /// và chống triệt để các hành vi Path Traversal.
        /// </summary>
        public string GetVoicePath(string voiceName)
        {
            if (string.IsNullOrWhiteSpace(voiceName))
            {
                throw new ArgumentException("Tên hoặc đường dẫn giọng nói không được để trống.", nameof(voiceName));
            }

            FindPiperExecutable();
            string voicesDir = GetVoicesDirectory();

            string cleanName = voiceName.Trim();
            string fileName = cleanName.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase)
                ? cleanName
                : $"{cleanName}.onnx";

            // Chống Path Traversal: Kiểm tra ký tự điều hướng
            string targetPath;
            if (Path.IsPathRooted(cleanName))
            {
                targetPath = Path.GetFullPath(cleanName);
            }
            else
            {
                if (cleanName.Contains("..", StringComparison.Ordinal))
                {
                    throw new UnauthorizedAccessException($"Bảo mật từ chối: Tên mô hình '{voiceName}' chứa ký tự điều hướng thư mục không an toàn.");
                }
                string pureFileName = Path.GetFileName(fileName);
                targetPath = Path.GetFullPath(Path.Combine(voicesDir, pureFileName));
            }

            // Kiểm tra bảo mật: targetPath BẮT BUỘC phải nằm trong thư mục voices đã được xác minh
            string canonicalVoicesDir = Path.GetFullPath(voicesDir);
            if (!canonicalVoicesDir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
            {
                canonicalVoicesDir += Path.DirectorySeparatorChar;
            }

            bool isAllowed = targetPath.StartsWith(canonicalVoicesDir, StringComparison.OrdinalIgnoreCase);

            // Cho phép thêm thư mục voices từ AppContext.BaseDirectory nếu khác
            if (!isAllowed)
            {
                string appVoicesDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "tools", "piper", "voices"));
                if (!appVoicesDir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                {
                    appVoicesDir += Path.DirectorySeparatorChar;
                }
                isAllowed = targetPath.StartsWith(appVoicesDir, StringComparison.OrdinalIgnoreCase);
            }

            if (!isAllowed)
            {
                throw new UnauthorizedAccessException(
                    $"Bảo mật từ chối: Đường dẫn mô hình giọng nói không hợp lệ hoặc nằm ngoài thư mục voices đã xác minh ('{voicesDir}').");
            }

            if (!targetPath.EndsWith(".onnx", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Tệp mô hình giọng nói Piper phải có định dạng .onnx: {targetPath}", nameof(voiceName));
            }

            if (!File.Exists(targetPath))
            {
                throw new FileNotFoundException(
                    $"Không tìm thấy tệp mô hình giọng nói: {Path.GetFileName(targetPath)}.\n" +
                    $"Vui lòng tải tệp mô hình .onnx và .onnx.json đặt vào thư mục:\n{voicesDir}\n\n{GetSetupInstructions()}",
                    targetPath);
            }

            return targetPath;
        }

        public static string ComputeAudioHash(string text, string voiceName, double speechRate)
        {
            using var md5 = MD5.Create();
            string normalized = VietnamesePhoneticNormalizer.NormalizeForTts(text);
            string raw = $"{normalized}_{voiceName}_{speechRate:F2}";
            byte[] bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(raw));
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>
        /// Tạo âm thanh giọng đọc tiếng Việt bằng tiến trình Piper TTS.
        /// Sử dụng ProcessStartInfo.ArgumentList, đọc stream song song chống deadlock,
        /// watchdog timeout bảo vệ và dọn dẹp an toàn khi bị hủy.
        /// </summary>
        public async Task<string> SynthesizeAsync(
            string text,
            string outputPath,
            string voiceName,
            double speechRate = 1.0,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                throw new ArgumentException("Văn bản cần đọc không được để trống.", nameof(text));
            }

            // Phiên âm tự động các từ tiếng Anh và ký hiệu sang âm vị tiếng Việt cho Piper TTS dễ đọc
            string normalizedText = VietnamesePhoneticNormalizer.NormalizeForTts(text);
            if (string.IsNullOrWhiteSpace(normalizedText))
            {
                normalizedText = text;
            }

            string? exe = FindPiperExecutable();
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                throw new FileNotFoundException(
                    "Không tìm thấy tệp thực thi Piper TTS (piper.exe) hợp lệ.\n" +
                    GetSetupInstructions());
            }

            string canonicalExe = Path.GetFullPath(exe);
            if (!IsValidPe64(canonicalExe))
            {
                throw new InvalidOperationException($"Tệp thực thi Piper TTS ({canonicalExe}) không phải là tệp PE 64-bit Windows hợp lệ.");
            }

            string modelPath = GetVoicePath(voiceName);

            // Đảm bảo thư mục đầu ra tồn tại
            string? outDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            // Giới hạn 1 tiến trình TTS tại một thời điểm để bảo toàn tài nguyên CPU
            await _semaphore.WaitAsync(cancellationToken);

            try
            {
                // length_scale tỉ lệ nghịch với tốc độ đọc (speech rate: 1.2x -> length_scale: 0.833)
                double lengthScale = speechRate > 0 ? 1.0 / speechRate : 1.0;
                string lengthScaleStr = lengthScale.ToString("0.00", CultureInfo.InvariantCulture);

                var startInfo = new ProcessStartInfo
                {
                    FileName = canonicalExe,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardInputEncoding = new UTF8Encoding(false),
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };

                // Dùng ProcessStartInfo.ArgumentList thay vì chuỗi Arguments để chống lỗi parse ký tự đặc biệt / injection
                startInfo.ArgumentList.Add("--model");
                startInfo.ArgumentList.Add(modelPath);
                startInfo.ArgumentList.Add("--output_file");
                startInfo.ArgumentList.Add(outputPath);
                startInfo.ArgumentList.Add("--length_scale");
                startInfo.ArgumentList.Add(lengthScaleStr);

                // Watchdog timeout 45 giây để ngăn chặn tiến trình zombie nếu Piper bị treo
                using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(45));
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
                var linkedToken = linkedCts.Token;

                using var process = new Process { StartInfo = startInfo };
                try
                {
                    process.Start();

                    // Đọc StandardOutput và StandardError song song bất đồng bộ để chống pipe buffer deadlock
                    var stdoutTask = process.StandardOutput.ReadToEndAsync(linkedToken);
                    var stderrTask = process.StandardError.ReadToEndAsync(linkedToken);

                    // Ghi văn bản đã phiên âm tiếng Việt vào StandardInput của Piper rồi đóng stdin
                    await using (var writer = new StreamWriter(process.StandardInput.BaseStream, new UTF8Encoding(false), leaveOpen: false))
                    {
                        await writer.WriteLineAsync(normalizedText.AsMemory(), linkedToken);
                        await writer.FlushAsync(linkedToken);
                    }

                    // Chờ tiến trình kết thúc
                    await process.WaitForExitAsync(linkedToken);

                    string stdout = await stdoutTask;
                    string stderr = await stderrTask;

                    if (process.ExitCode != 0)
                    {
                        TryDeleteFile(outputPath);
                        string err = !string.IsNullOrWhiteSpace(stderr) ? stderr : stdout;
                        throw new InvalidOperationException($"Lỗi tạo âm thanh Piper (Code {process.ExitCode}): {err.Trim()}");
                    }
                }
                catch (OperationCanceledException)
                {
                    await KillProcessTreeSafelyAsync(process);
                    TryDeleteFile(outputPath);

                    if (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                    {
                        throw new TimeoutException("Tiến trình Piper TTS bị treo quá thời gian bảo vệ (45 giây). Đã dừng an toàn tiến trình.");
                    }
                    throw;
                }
                catch (Exception)
                {
                    await KillProcessTreeSafelyAsync(process);
                    TryDeleteFile(outputPath);
                    throw;
                }

                if (!File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
                {
                    TryDeleteFile(outputPath);
                    throw new IOException("Tệp âm thanh WAV tạo ra bị trống hoặc không tồn tại.");
                }

                return outputPath;
            }
            finally
            {
                _semaphore.Release();
            }
        }

        private static async Task KillProcessTreeSafelyAsync(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    using var killWaitCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    try
                    {
                        await process.WaitForExitAsync(killWaitCts.Token);
                    }
                    catch (Exception ex)
                    {
                        SafeDiagnosticLogger.Debug($"Lỗi chờ tiến trình Piper thoát sau khi kill: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Debug($"Lỗi dọn dẹp tiến trình Piper: {ex.Message}");
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Debug($"Lỗi xóa tệp tạm: {path}", ex);
            }
        }

        public static string GetSetupInstructions()
        {
            return "=== HƯỚNG DẪN THIẾT LẬP PIPER TTS (OFFLINE) ===\n" +
                   "1. Tải bản phát hành Piper TTS cho Windows x64 (piper_windows_amd64.zip).\n" +
                   "2. Giải nén vào thư mục 'tools\\piper' của ứng dụng (cần có tệp 'tools\\piper\\piper.exe').\n" +
                   "3. Tải mô hình giọng nói tiếng Việt:\n" +
                   "   - vi_VN-vais1000-medium.onnx\n" +
                   "   - vi_VN-vais1000-medium.onnx.json\n" +
                   "4. Đặt cả 2 tệp mô hình trên vào thư mục 'tools\\piper\\voices\\'.\n" +
                   "5. Khởi động lại ứng dụng Late Media.";
        }

        public async Task<bool> TestAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                string tempWav = Path.Combine(Path.GetTempPath(), $"vietdub_test_{Guid.NewGuid():N}.wav");
                await SynthesizeAsync("Xin chào", tempWav, "vi_VN-vais1000-medium", 1.0, cancellationToken);
                bool success = File.Exists(tempWav) && new FileInfo(tempWav).Length > 0;
                if (File.Exists(tempWav))
                {
                    File.Delete(tempWav);
                }
                return success;
            }
            catch
            {
                return false;
            }
        }
    }
}
