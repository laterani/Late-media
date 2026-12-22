using System;
using System.IO;
using System.Text;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    /// <summary>
    /// Hỗ trợ đọc thông tin tệp âm thanh WAV và tính toán tốc độ đọc thông minh (Smart Speed Fitting)
    /// để khớp giọng đọc vừa vặn trong khoảng thời lượng của phụ đề.
    /// </summary>
    public static class WavAudioHelper
    {
        /// <summary>
        /// Đọc thời lượng chính xác của tệp âm thanh WAV PCM (được tạo bởi Piper TTS).
        /// Trả về TimeSpan.Zero nếu tệp không tồn tại hoặc không phải định dạng WAV hợp lệ.
        /// </summary>
        public static TimeSpan GetWavDuration(string? filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                return TimeSpan.Zero;

            try
            {
                using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (stream.Length < 44) return TimeSpan.Zero;

                using var reader = new BinaryReader(stream);

                byte[] riffHeader = reader.ReadBytes(4);
                if (riffHeader.Length < 4 ||
                    riffHeader[0] != 'R' || riffHeader[1] != 'I' || riffHeader[2] != 'F' || riffHeader[3] != 'F')
                {
                    return TimeSpan.Zero;
                }

                reader.ReadInt32(); // Kích thước phần còn lại của file

                byte[] waveHeader = reader.ReadBytes(4);
                if (waveHeader.Length < 4 ||
                    waveHeader[0] != 'W' || waveHeader[1] != 'A' || waveHeader[2] != 'V' || waveHeader[3] != 'E')
                {
                    return TimeSpan.Zero;
                }

                int byteRate = 0;
                int dataSize = 0;

                while (stream.Position <= stream.Length - 8)
                {
                    byte[] chunkIdBytes = reader.ReadBytes(4);
                    int chunkSize = reader.ReadInt32();

                    if (chunkIdBytes.Length < 4) break;

                    string chunkId = Encoding.ASCII.GetString(chunkIdBytes);

                    if (chunkId == "fmt ")
                    {
                        if (chunkSize >= 16)
                        {
                            reader.ReadInt16(); // AudioFormat (1 = PCM)
                            reader.ReadInt16(); // NumChannels
                            reader.ReadInt32(); // SampleRate
                            byteRate = reader.ReadInt32();
                            reader.ReadInt16(); // BlockAlign
                            reader.ReadInt16(); // BitsPerSample
                            int extra = chunkSize - 16;
                            if (extra > 0 && stream.Position + extra <= stream.Length)
                            {
                                stream.Seek(extra, SeekOrigin.Current);
                            }
                        }
                        else
                        {
                            stream.Seek(chunkSize, SeekOrigin.Current);
                        }
                    }
                    else if (chunkId == "data")
                    {
                        dataSize = chunkSize;
                        break;
                    }
                    else
                    {
                        if (chunkSize > 0 && stream.Position + chunkSize <= stream.Length)
                        {
                            stream.Seek(chunkSize, SeekOrigin.Current);
                        }
                        else
                        {
                            break;
                        }
                    }
                }

                if (byteRate > 0 && dataSize > 0)
                {
                    double seconds = (double)dataSize / byteRate;
                    return TimeSpan.FromSeconds(seconds);
                }
            }
            catch
            {
                // Fallback an toàn nếu có lỗi I/O
            }

            return TimeSpan.Zero;
        }

        /// <summary>
        /// Ước tính thời lượng phát âm câu tiếng Việt (tính bằng giây).
        /// Trong tiếng Việt nói tự nhiên, mỗi từ đơn/âm tiết thường tốn khoảng 0.30 - 0.33 giây ở tốc độ chuẩn 1.0x (~3.1 từ/giây).
        /// </summary>
        public static double EstimateSpeakingDuration(string? text, double speechRate = 1.0)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0.0;

            // Chuẩn hóa phiên âm từ tiếng Anh sang tiếng Việt trước khi đếm âm tiết
            string normalized = VietnamesePhoneticNormalizer.NormalizeForTts(text);
            var words = normalized.Split(new[] { ' ', '\t', '\r', '\n', ',', '.', ';', '!', '?' }, StringSplitOptions.RemoveEmptyEntries);
            int wordCount = Math.Max(1, words.Length);

            double rate = speechRate > 0 ? speechRate : 1.0;
            // 0.31 giây/từ + 0.12s nhịp mở đầu/ngắt câu
            double baseDuration = (wordCount * 0.31) + 0.12;
            return baseDuration / rate;
        }

        /// <summary>
        /// Xác định khoảng thời gian khả dụng (Slot Duration) mà câu thuyết minh có thể chiếm dụng
        /// mà không đè vào câu tiếp theo hoặc tràn lan ra ngoài khung hình video.
        /// </summary>
        public static TimeSpan GetAvailableSlot(SubtitleItem item, SubtitleItem? nextItem)
        {
            if (item == null) return TimeSpan.FromSeconds(2.0);

            TimeSpan duration = item.Duration > TimeSpan.Zero ? item.Duration : TimeSpan.FromSeconds(2.0);

            if (nextItem != null && nextItem.StartTime > item.StartTime)
            {
                TimeSpan distanceToNext = nextItem.StartTime - item.StartTime;
                // Nếu câu tiếp theo bắt đầu ngay sát câu hiện tại: slot bị giới hạn bởi câu sau
                if (distanceToNext <= duration + TimeSpan.FromSeconds(2.0))
                {
                    return distanceToNext;
                }
                else
                {
                    // Nếu câu sau ở xa, cho phép câu hiện tại nới thêm tối đa 1.8s vào khoảng im lặng để nói tự nhiên, không bị ép nhanh
                    return duration + TimeSpan.FromSeconds(1.8);
                }
            }

            // Câu cuối cùng hoặc không có câu tiếp: nới thêm tối đa 2.0s đệm
            return duration + TimeSpan.FromSeconds(2.0);
        }

        /// <summary>
        /// Tính toán tốc độ đọc thông minh (Smart Speech Rate) sao cho câu thuyết minh
        /// vừa khít trong khoảng thời gian cho phép, êm tai, rõ chữ và không bao giờ đọc quá nhanh.
        /// Áp dụng thuật toán làm mượt phi tuyến tính (Smooth Pacing) và trần an toàn thính giác (Audible Comfort Ceiling).
        /// </summary>
        public static double CalculateSmartSpeechRate(
            string text,
            TimeSpan availableSlot,
            double baseRate = 1.0,
            double maxAutoRate = 1.25)
        {
            if (string.IsNullOrWhiteSpace(text) || availableSlot <= TimeSpan.Zero)
            {
                return baseRate;
            }

            // Trần an toàn thính giác đối với tiếng Việt: tối đa 1.35x để đảm bảo người nghe kịp từng từ và thanh điệu
            double safeMaxRate = Math.Min(Math.Max(baseRate, maxAutoRate), 1.35);

            // Khoảng an toàn đệm: trừ 0.10 giây trước câu sau
            double targetSeconds = Math.Max(0.8, availableSlot.TotalSeconds - 0.10);
            double estimatedDuration = EstimateSpeakingDuration(text, baseRate);

            if (estimatedDuration <= targetSeconds)
            {
                // Thời lượng tự nhiên đã nằm gọn trong slot: giữ nguyên tốc độ người dùng cấu hình
                return baseRate;
            }

            // Cần tăng nhẹ tốc độ đọc để khớp vừa vặn
            double neededRate = baseRate * (estimatedDuration / targetSeconds);

            // Thuật toán làm mượt phi tuyến tính (Smooth Damping):
            // Không tăng tuyến tính thô bạo. Khi câu dài thì nén mềm dải tốc độ cao để người nghe luôn nghe rõ lời.
            double smoothedRate;
            if (neededRate <= 1.12)
            {
                smoothedRate = neededRate;
            }
            else
            {
                smoothedRate = 1.12 + ((neededRate - 1.12) * 0.40);
            }

            double clampedRate = Math.Clamp(Math.Round(smoothedRate, 2), baseRate, safeMaxRate);
            return clampedRate;
        }

        /// <summary>
        /// Đọc toàn bộ dữ liệu mẫu PCM và định dạng của tệp WAV.
        /// </summary>
        public static (byte[]? pcmBytes, short channels, int sampleRate, short bitsPerSample) ReadWavPcmData(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
                return (null, 0, 0, 0);

            try
            {
                using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var reader = new BinaryReader(stream);

                if (stream.Length < 44) return (null, 0, 0, 0);

                byte[] riffHeader = reader.ReadBytes(4);
                if (riffHeader.Length < 4 || riffHeader[0] != 'R' || riffHeader[1] != 'I' || riffHeader[2] != 'F' || riffHeader[3] != 'F')
                    return (null, 0, 0, 0);

                reader.ReadInt32(); // File size - 8
                byte[] waveHeader = reader.ReadBytes(4);
                if (waveHeader.Length < 4 || waveHeader[0] != 'W' || waveHeader[1] != 'A' || waveHeader[2] != 'V' || waveHeader[3] != 'E')
                    return (null, 0, 0, 0);

                short channels = 1;
                int sampleRate = 22050;
                short bitsPerSample = 16;
                byte[]? pcmData = null;

                while (stream.Position <= stream.Length - 8)
                {
                    byte[] chunkIdBytes = reader.ReadBytes(4);
                    int chunkSize = reader.ReadInt32();
                    if (chunkIdBytes.Length < 4) break;

                    string chunkId = Encoding.ASCII.GetString(chunkIdBytes);
                    if (chunkId == "fmt ")
                    {
                        if (chunkSize >= 16)
                        {
                            reader.ReadInt16(); // format (1 = PCM)
                            channels = reader.ReadInt16();
                            sampleRate = reader.ReadInt32();
                            reader.ReadInt32(); // byteRate
                            reader.ReadInt16(); // blockAlign
                            bitsPerSample = reader.ReadInt16();
                            int extra = chunkSize - 16;
                            if (extra > 0 && stream.Position + extra <= stream.Length)
                            {
                                stream.Seek(extra, SeekOrigin.Current);
                            }
                        }
                        else
                        {
                            stream.Seek(chunkSize, SeekOrigin.Current);
                        }
                    }
                    else if (chunkId == "data")
                    {
                        if (chunkSize > 0 && stream.Position + chunkSize <= stream.Length)
                        {
                            pcmData = reader.ReadBytes(chunkSize);
                        }
                        break;
                    }
                    else
                    {
                        if (chunkSize > 0 && stream.Position + chunkSize <= stream.Length)
                        {
                            stream.Seek(chunkSize, SeekOrigin.Current);
                        }
                        else
                        {
                            break;
                        }
                    }
                }

                return (pcmData, channels, sampleRate, bitsPerSample);
            }
            catch
            {
                return (null, 0, 0, 0);
            }
        }

        /// <summary>
        /// Ghép tất cả các tệp âm thanh WAV của các câu phụ đề thành một track âm thanh hoàn chỉnh
        /// trải dài từ đầu đến cuối video (có khoảng lặng tự nhiên tại các vị trí không có lời thoại).
        /// </summary>
        public static bool ExportFullTimelineWav(
            SubtitleTrack track,
            string outputPath,
            TimeSpan totalDuration)
        {
            if (track == null || track.Count == 0) return false;

            // Xác định thời lượng tối thiểu cần xuất
            TimeSpan maxEndTime = track.Items.Max(i => i.EndTime);
            TimeSpan finalDuration = totalDuration > maxEndTime ? totalDuration : maxEndTime;
            if (finalDuration <= TimeSpan.Zero) return false;

            // Tìm tệp âm thanh đầu tiên để lấy mẫu chuẩn
            int targetSampleRate = 22050;
            short targetChannels = 1;
            short targetBitsPerSample = 16;

            var firstAudio = track.Items.FirstOrDefault(i => !string.IsNullOrEmpty(i.AudioFilePath) && File.Exists(i.AudioFilePath));
            if (firstAudio != null)
            {
                var (_, ch, sr, bps) = ReadWavPcmData(firstAudio.AudioFilePath!);
                if (sr > 0 && bps == 16)
                {
                    targetSampleRate = sr;
                    targetChannels = ch > 0 ? ch : (short)1;
                    targetBitsPerSample = bps;
                }
            }

            int totalSamples = (int)(finalDuration.TotalSeconds * targetSampleRate * targetChannels);
            if (totalSamples <= 0) return false;

            // Tạo buffer short trong RAM (1 giờ audio 22050Hz mono chỉ chiếm ~158MB)
            short[] timelineBuffer = new short[totalSamples];

            foreach (var item in track.Items)
            {
                if (string.IsNullOrEmpty(item.AudioFilePath) || !File.Exists(item.AudioFilePath))
                    continue;

                var (pcmBytes, channels, sampleRate, bitsPerSample) = ReadWavPcmData(item.AudioFilePath);
                if (pcmBytes == null || pcmBytes.Length == 0 || bitsPerSample != 16)
                    continue;

                int sampleCount = pcmBytes.Length / 2;
                int startSampleIndex = (int)(item.StartTime.TotalSeconds * targetSampleRate * targetChannels);

                for (int s = 0; s < sampleCount; s++)
                {
                    int targetIndex = startSampleIndex + s;
                    if (targetIndex >= timelineBuffer.Length) break;

                    short sampleVal = BitConverter.ToInt16(pcmBytes, s * 2);
                    // Trộn âm thanh (mix) nếu có chồng lấn nhẹ, kèm kẹp ngưỡng chống vỡ tiếng (clamping)
                    int mixed = timelineBuffer[targetIndex] + sampleVal;
                    timelineBuffer[targetIndex] = (short)Math.Clamp(mixed, short.MinValue, short.MaxValue);
                }
            }

            // Ghi ra tệp WAV hoàn chỉnh
            string? outDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            int blockAlign = targetChannels * (targetBitsPerSample / 8);
            int dataSizeBytes = timelineBuffer.Length * 2;

            using var outStream = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
            using var writer = new BinaryWriter(outStream);

            // RIFF chunk
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + dataSizeBytes);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));

            // fmt chunk
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16); // Subchunk1Size (16 cho PCM)
            writer.Write((short)1); // AudioFormat (1 = PCM)
            writer.Write(targetChannels);
            writer.Write(targetSampleRate);
            writer.Write(targetSampleRate * blockAlign); // ByteRate
            writer.Write((short)blockAlign);
            writer.Write(targetBitsPerSample);

            // data chunk
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataSizeBytes);

            // Ghi mảng samples theo từng khối 64KB
            byte[] byteBuffer = new byte[65536];
            int currentSample = 0;
            while (currentSample < timelineBuffer.Length)
            {
                int samplesToWrite = Math.Min(byteBuffer.Length / 2, timelineBuffer.Length - currentSample);
                Buffer.BlockCopy(timelineBuffer, currentSample * 2, byteBuffer, 0, samplesToWrite * 2);
                writer.Write(byteBuffer, 0, samplesToWrite * 2);
                currentSample += samplesToWrite;
            }

            return true;
        }

        /// <summary>
        /// Tìm tệp ffmpeg.exe trong hệ thống (PATH hoặc thư mục tools/ffmpeg).
        /// </summary>
        public static string? FindFfmpegExecutable()
        {
            string baseDir = AppContext.BaseDirectory;
            string[] directCandidates =
            {
                Path.Combine(baseDir, "tools", "ffmpeg", "ffmpeg.exe"),
                Path.Combine(baseDir, "runtimes", "ffmpeg", "ffmpeg.exe"),
                Path.Combine(baseDir, "ffmpeg.exe")
            };

            foreach (var candidate in directCandidates)
            {
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }

            // Kiểm tra thư mục cha
            var dir = new DirectoryInfo(baseDir);
            for (int i = 0; i < 5 && dir != null; i++)
            {
                string candidate = Path.Combine(dir.FullName, "tools", "ffmpeg", "ffmpeg.exe");
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
                dir = dir.Parent;
            }

            // Kiểm tra PATH môi trường
            string? pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (!string.IsNullOrEmpty(pathEnv))
            {
                foreach (string folder in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    try
                    {
                        string candidate = Path.Combine(folder, "ffmpeg.exe");
                        if (File.Exists(candidate)) return candidate;
                    }
                    catch (Exception ex)
                    {
                        SafeDiagnosticLogger.Debug($"Lỗi kiểm tra ffmpeg trong PATH folder: {folder}", ex);
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Ghép video gốc với track âm thanh thuyết minh (và tùy chọn phụ đề) bằng FFmpeg.
        /// </summary>
        public static async Task<(bool success, string message)> ExportDubbedVideoWithFfmpegAsync(
            string videoPath,
            string audioTrackPath,
            string outputPath,
            string? subtitlePath = null,
            CancellationToken cancellationToken = default)
        {
            string? ffmpegExe = FindFfmpegExecutable();
            if (string.IsNullOrEmpty(ffmpegExe))
            {
                return (false, "Không tìm thấy công cụ FFmpeg (ffmpeg.exe) trên máy. Bạn có thể xuất track âm thanh riêng và ghép bằng Premiere/CapCut hoặc tải ffmpeg.exe đặt vào thư mục tools/ffmpeg/");
            }

            if (!File.Exists(videoPath) || !File.Exists(audioTrackPath))
            {
                return (false, "Tệp video gốc hoặc tệp âm thanh thuyết minh không tồn tại.");
            }

            var startInfo = new System.Diagnostics.ProcessStartInfo
            {
                FileName = ffmpegExe,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            // Command: ffmpeg -y -i video.mp4 -i audio.wav -c:v copy -c:a aac -b:a 192k -map 0:v:0 -map 1:a:0 output.mp4
            startInfo.ArgumentList.Add("-y");
            startInfo.ArgumentList.Add("-i");
            startInfo.ArgumentList.Add(videoPath);
            startInfo.ArgumentList.Add("-i");
            startInfo.ArgumentList.Add(audioTrackPath);

            if (!string.IsNullOrEmpty(subtitlePath) && File.Exists(subtitlePath))
            {
                startInfo.ArgumentList.Add("-i");
                startInfo.ArgumentList.Add(subtitlePath);
                startInfo.ArgumentList.Add("-c:s");
                startInfo.ArgumentList.Add("mov_text");
            }

            startInfo.ArgumentList.Add("-c:v");
            startInfo.ArgumentList.Add("copy");
            startInfo.ArgumentList.Add("-c:a");
            startInfo.ArgumentList.Add("aac");
            startInfo.ArgumentList.Add("-b:a");
            startInfo.ArgumentList.Add("192k");
            startInfo.ArgumentList.Add("-map");
            startInfo.ArgumentList.Add("0:v:0");
            startInfo.ArgumentList.Add("-map");
            startInfo.ArgumentList.Add("1:a:0");

            if (!string.IsNullOrEmpty(subtitlePath) && File.Exists(subtitlePath))
            {
                startInfo.ArgumentList.Add("-map");
                startInfo.ArgumentList.Add("2:s:0");
            }

            startInfo.ArgumentList.Add(outputPath);

            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMinutes(30));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
            var linkedToken = linkedCts.Token;

            using var process = new System.Diagnostics.Process { StartInfo = startInfo };
            try
            {
                process.Start();

                // Đọc đồng thời stdout & stderr để tránh pipe buffer deadlock
                var stdoutTask = process.StandardOutput.ReadToEndAsync(linkedToken);
                var stderrTask = process.StandardError.ReadToEndAsync(linkedToken);

                await process.WaitForExitAsync(linkedToken);
                await stdoutTask;
                string stderr = await stderrTask;

                if (process.ExitCode == 0 && File.Exists(outputPath))
                {
                    return (true, $"Xuất video thuyết minh thành công: {Path.GetFileName(outputPath)}");
                }

                return (false, $"Lỗi xuất video FFmpeg: {stderr}");
            }
            catch (OperationCanceledException)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch (Exception killEx)
                {
                    SafeDiagnosticLogger.Debug("Không thể hủy cây tiến trình FFmpeg", killEx);
                }

                try
                {
                    if (File.Exists(outputPath))
                    {
                        File.Delete(outputPath);
                    }
                }
                catch (Exception delEx)
                {
                    SafeDiagnosticLogger.Debug($"Không thể xóa tệp video xuất dở dang: {outputPath}", delEx);
                }

                if (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    return (false, "Tiến trình FFmpeg vượt quá thời gian cho phép (30 phút) và đã được dừng an toàn.");
                }

                throw;
            }
        }
    }
}
