using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    public class SubtitleParseResult
    {
        public List<SubtitleItem> Items { get; set; } = new();
        public List<string> Warnings { get; set; } = new();
        public List<string> Errors { get; set; } = new();
        public int DuplicateIndexCount { get; set; }
        public int OverlapCount { get; set; }
        public int AutoFixedTimestampsCount { get; set; }
        public string DetectedFormat { get; set; } = "SRT";
        public string DetectedEncoding { get; set; } = "UTF-8";
        public bool HasIssues => Warnings.Count > 0 || Errors.Count > 0;
    }

    public class SubtitleParser
    {
        public static List<SubtitleItem> ParseFile(string filePath)
        {
            var result = ParseFileWithDetails(filePath);
            return result.Items;
        }

        public static SubtitleParseResult ParseFileWithDetails(string filePath)
        {
            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException($"Không tìm thấy tệp phụ đề: {filePath}");
            }

            var (encoding, encodingName) = DetectEncoding(filePath);
            string content;
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new StreamReader(fs, encoding))
            {
                content = reader.ReadToEnd();
            }

            string ext = Path.GetExtension(filePath);
            var result = ParseContentWithDetails(content, ext);
            result.DetectedEncoding = encodingName;
            return result;
        }

        public static List<SubtitleItem> ParseContent(string content)
        {
            var result = ParseContentWithDetails(content);
            return result.Items;
        }

        public static SubtitleParseResult ParseContentWithDetails(string content, string? formatHint = null)
        {
            var result = new SubtitleParseResult();
            if (string.IsNullOrWhiteSpace(content))
            {
                return result;
            }

            string trimmedStart = content.TrimStart();
            bool isAss = (!string.IsNullOrEmpty(formatHint) && (formatHint.EndsWith(".ass", StringComparison.OrdinalIgnoreCase) || formatHint.EndsWith(".ssa", StringComparison.OrdinalIgnoreCase))) ||
                         (trimmedStart.Contains("[Events]", StringComparison.OrdinalIgnoreCase) && trimmedStart.Contains("Dialogue:", StringComparison.OrdinalIgnoreCase));

            bool isVtt = (!string.IsNullOrEmpty(formatHint) && formatHint.EndsWith(".vtt", StringComparison.OrdinalIgnoreCase)) ||
                         trimmedStart.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase);

            if (isAss)
            {
                ParseAssContent(content, result);
            }
            else
            {
                ParseSrtOrVttContent(content, result, isVtt);
            }

            // Kiểm tra trùng lấn thời gian (Overlap check)
            CheckSubtitleOverlaps(result);

            return result;
        }

        private static void ParseAssContent(string content, SubtitleParseResult result)
        {
            result.DetectedFormat = "ASS/SSA";
            var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            bool inEvents = false;
            var columnMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            int startIndex = 1;
            int endIndex = 2;
            int textIndex = 9;
            int seqIndex = 1;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith(';')) continue;

                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    inEvents = line.Equals("[Events]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!inEvents) continue;

                if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
                {
                    string formatHeader = line.Substring(7).Trim();
                    var cols = formatHeader.Split(',').Select(c => c.Trim()).ToList();
                    columnMap.Clear();
                    for (int c = 0; c < cols.Count; c++)
                    {
                        columnMap[cols[c]] = c;
                    }
                    if (columnMap.TryGetValue("Start", out int sIdx)) startIndex = sIdx;
                    if (columnMap.TryGetValue("End", out int eIdx)) endIndex = eIdx;
                    if (columnMap.TryGetValue("Text", out int tIdx)) textIndex = tIdx;
                    continue;
                }

                if (line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
                {
                    string dialogLine = line.Substring(9).Trim();
                    int maxParts = Math.Max(textIndex + 1, columnMap.Count > 0 ? columnMap.Count : 10);
                    var parts = dialogLine.Split(',', maxParts);

                    if (parts.Length > Math.Max(startIndex, Math.Max(endIndex, textIndex)))
                    {
                        string startStr = parts[startIndex].Trim();
                        string endStr = parts[endIndex].Trim();
                        string rawText = parts[textIndex];

                        if (TryParseTimestampToken(startStr, out var start) && TryParseTimestampToken(endStr, out var end))
                        {
                            if (end <= start)
                            {
                                result.AutoFixedTimestampsCount++;
                                end = start + TimeSpan.FromMilliseconds(1000);
                                result.Warnings.Add($"Cảnh báo ASS: Dòng #{seqIndex} có mốc thời gian kết thúc <= bắt đầu. Đã tự động điều chỉnh thành 1.0 giây.");
                            }

                            string cleanText = CleanSubtitleText(rawText);
                            if (!string.IsNullOrWhiteSpace(cleanText))
                            {
                                result.Items.Add(new SubtitleItem
                                {
                                    Index = seqIndex++,
                                    StartTime = start,
                                    EndTime = end,
                                    OriginalText = cleanText,
                                    TranslatedText = string.Empty
                                });
                            }
                        }
                        else
                        {
                            result.Warnings.Add($"Cảnh báo ASS: Không thể phân tích thời gian dòng Dialogue: {startStr} -> {endStr}");
                        }
                    }
                }
            }
        }

        private static void ParseSrtOrVttContent(string content, SubtitleParseResult result, bool isVtt)
        {
            result.DetectedFormat = isVtt ? "WebVTT" : "SRT";
            var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int totalLines = lines.Length;
            int i = 0;
            int seqIndex = 1;
            var seenIndices = new HashSet<int>();

            // Bỏ qua header WebVTT
            if (isVtt)
            {
                while (i < totalLines)
                {
                    string trimmed = lines[i].Trim();
                    if (trimmed.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith("NOTE", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith("STYLE", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith("REGION", StringComparison.OrdinalIgnoreCase))
                    {
                        i++;
                        while (i < totalLines && !string.IsNullOrWhiteSpace(lines[i])) i++;
                        continue;
                    }
                    break;
                }
            }

            while (i < totalLines)
            {
                string line = lines[i].Trim();
                if (string.IsNullOrEmpty(line))
                {
                    i++;
                    continue;
                }

                int explicitIndex = 0;
                int arrowIdx = line.IndexOf("-->", StringComparison.Ordinal);

                // Trường hợp 1: Dòng hiện tại là số thứ tự (index)
                if (arrowIdx < 0 && int.TryParse(line, out int parsedNum))
                {
                    explicitIndex = parsedNum;
                    i++;
                    if (i >= totalLines) break;
                    line = lines[i].Trim();
                    arrowIdx = line.IndexOf("-->", StringComparison.Ordinal);
                }

                // Trường hợp 2: Dòng hiện tại chứa mốc thời gian -->
                if (arrowIdx > 0)
                {
                    string startPart = line.Substring(0, arrowIdx).Trim();
                    string endPart = line.Substring(arrowIdx + 3).Trim();

                    // Nếu WebVTT có thuộc tính layout (align:..., line:...) sau timestamp
                    int spaceIdx = endPart.IndexOfAny(new[] { ' ', '\t' });
                    if (spaceIdx > 0)
                    {
                        endPart = endPart.Substring(0, spaceIdx).Trim();
                    }

                    if (TryParseTimestampToken(startPart, out var start) && TryParseTimestampToken(endPart, out var end))
                    {
                        int finalIndex;
                        if (explicitIndex > 0)
                        {
                            if (seenIndices.Contains(explicitIndex))
                            {
                                result.DuplicateIndexCount++;
                                result.Warnings.Add($"Cảnh báo: Phát hiện chỉ mục câu bị trùng #{explicitIndex} tại {start:hh\\:mm\\:ss}. Tự động đánh lại thành #{seqIndex}.");
                                finalIndex = seqIndex;
                            }
                            else
                            {
                                seenIndices.Add(explicitIndex);
                                finalIndex = explicitIndex;
                            }
                        }
                        else
                        {
                            finalIndex = seqIndex;
                        }
                        seqIndex = Math.Max(seqIndex + 1, finalIndex + 1);

                        if (end <= start)
                        {
                            result.AutoFixedTimestampsCount++;
                            end = start + TimeSpan.FromMilliseconds(1000);
                            result.Warnings.Add($"Cảnh báo: Câu #{finalIndex} có thời gian kết thúc nhỏ hơn hoặc bằng bắt đầu ({start:hh\\:mm\\:ss} >= {end:hh\\:mm\\:ss}). Đã tự động điều chỉnh.");
                        }

                        // Đọc các dòng văn bản phụ đề tiếp theo cho tới dòng trống
                        i++;
                        var textBuilder = new StringBuilder();
                        while (i < totalLines && !string.IsNullOrWhiteSpace(lines[i]))
                        {
                            // Kiểm tra nếu dòng tiếp theo đột nhiên là 1 timestamp khác (SRT bị thiếu dòng trống)
                            if (lines[i].Contains("-->") && lines[i].IndexOf("-->", StringComparison.Ordinal) > 0)
                            {
                                break;
                            }

                            if (textBuilder.Length > 0) textBuilder.Append('\n');
                            textBuilder.Append(lines[i]);
                            i++;
                        }

                        string cleaned = CleanSubtitleText(textBuilder.ToString());
                        if (!string.IsNullOrWhiteSpace(cleaned))
                        {
                            result.Items.Add(new SubtitleItem
                            {
                                Index = finalIndex,
                                StartTime = start,
                                EndTime = end,
                                OriginalText = cleaned,
                                TranslatedText = string.Empty
                            });
                        }
                    }
                    else
                    {
                        result.Warnings.Add($"Cảnh báo cú pháp: Không thể phân tích mốc thời gian tại dòng {i + 1}: \"{line}\"");
                        i++;
                    }
                }
                else
                {
                    result.Warnings.Add($"Cảnh báo cú pháp: Bỏ qua dòng không đúng định dạng tại dòng {i + 1}: \"{line}\"");
                    i++;
                }
            }
        }

        private static void CheckSubtitleOverlaps(SubtitleParseResult result)
        {
            if (result.Items.Count < 2) return;

            // Sắp xếp theo StartTime để đối soát chính xác
            result.Items.Sort((a, b) => a.StartTime.CompareTo(b.StartTime));

            for (int k = 0; k < result.Items.Count - 1; k++)
            {
                var current = result.Items[k];
                var next = result.Items[k + 1];

                if (current.EndTime > next.StartTime)
                {
                    result.OverlapCount++;
                    var overlap = current.EndTime - next.StartTime;
                    if (overlap.TotalMilliseconds > 100)
                    {
                        result.Warnings.Add($"Phát hiện trùng lấn thời gian ({overlap.TotalMilliseconds:F0}ms) giữa câu #{current.Index} ({current.StartTime:hh\\:mm\\:ss} -> {current.EndTime:hh\\:mm\\:ss}) và câu #{next.Index} ({next.StartTime:hh\\:mm\\:ss} -> {next.EndTime:hh\\:mm\\:ss}).");
                    }
                }
            }
        }

        /// <summary>
        /// Phân tích mốc thời gian hỗ trợ: HH:MM:SS,mmm; HH:MM:SS.mmm; MM:SS,mmm; MM:SS.mmm; H:M:S...
        /// và tự động cuộn (rollover) các giá trị giây hoặc phút >= 60 một cách an toàn.
        /// </summary>
        public static bool TryParseTimestampToken(string token, out TimeSpan time)
        {
            time = TimeSpan.Zero;
            if (string.IsNullOrWhiteSpace(token)) return false;

            string clean = token.Trim().Replace(',', '.');
            var parts = clean.Split(':');
            if (parts.Length < 2 || parts.Length > 3) return false;

            try
            {
                double hours = 0;
                double minutes = 0;
                double seconds = 0;

                if (parts.Length == 3) // hh:mm:ss.fff
                {
                    if (!double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out hours)) return false;
                    if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out minutes)) return false;
                    if (!double.TryParse(parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)) return false;
                }
                else // mm:ss.fff (thiếu giờ)
                {
                    if (!double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out minutes)) return false;
                    if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)) return false;
                }

                if (hours < 0 || minutes < 0 || seconds < 0) return false;

                double totalSeconds = hours * 3600.0 + minutes * 60.0 + seconds;
                time = TimeSpan.FromSeconds(totalSeconds);
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Làm sạch thẻ HTML (i, b, u, font), WebVTT (v, c), thẻ ASS ({...}), giải mã HTML entities
        /// nhưng bảo toàn nguyên vẹn cấu trúc ngắt dòng (line breaks).
        /// </summary>
        public static string CleanSubtitleText(string rawText)
        {
            if (string.IsNullOrWhiteSpace(rawText)) return string.Empty;

            // Tối ưu hiệu năng: Nếu không chứa bất kỳ ký tự đặc biệt nào (<, {, \, &) thì chỉ chuẩn hóa xuống dòng
            if (rawText.IndexOfAny(new[] { '<', '{', '\\', '&' }) < 0)
            {
                return NormalizeLineBreaks(rawText);
            }

            string text = rawText;

            // 1. Chuyển <br>, <br/> thành ký tự xuống dòng tiêu chuẩn \n
            text = Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);

            // 2. Chuyển ngắt dòng của ASS/SSA (\N hoặc \n) thành \n, \h thành khoảng trắng
            text = Regex.Replace(text, @"\\[Nn]", "\n");
            text = text.Replace(@"\h", " ");

            // 3. Loại bỏ các thẻ định dạng của ASS/SSA {...}
            text = Regex.Replace(text, @"\{[^}]*\}", "");

            // 4. Loại bỏ thẻ HTML / WebVTT (<i>, <b>, <u>, <font ...>, </font>, <v ...>, </v>, <c.color>, v.v.)
            text = Regex.Replace(text, @"<[^>]+>", "");

            // 5. Giải mã các thực thể HTML (&amp;, &lt;, &gt;, &quot;, &#39;, &nbsp;, ...)
            text = WebUtility.HtmlDecode(text);

            return NormalizeLineBreaks(text);
        }

        private static string NormalizeLineBreaks(string text)
        {
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var sb = new StringBuilder();
            foreach (var line in lines)
            {
                string trimmed = line.Trim();
                if (!string.IsNullOrEmpty(trimmed))
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(trimmed);
                }
            }
            return sb.ToString();
        }

        public static string ExportSrt(
            IEnumerable<SubtitleItem> items,
            bool useTranslatedText = true,
            bool reindexSequential = true)
        {
            var sb = new StringBuilder();
            int seq = 1;

            foreach (var item in items)
            {
                string text = useTranslatedText && !string.IsNullOrWhiteSpace(item.TranslatedText)
                    ? item.TranslatedText
                    : item.OriginalText;

                int indexToWrite = reindexSequential ? seq : (item.Index > 0 ? item.Index : seq);
                sb.AppendLine(indexToWrite.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine($"{FormatTimeSpan(item.StartTime)} --> {FormatTimeSpan(item.EndTime)}");
                sb.AppendLine(text);
                sb.AppendLine();
                seq++;
            }

            return sb.ToString();
        }

        public static void SaveSrtFile(
            string filePath,
            IEnumerable<SubtitleItem> items,
            bool useTranslatedText = true,
            bool reindexSequential = true)
        {
            var directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var content = ExportSrt(items, useTranslatedText, reindexSequential);
            SecureStorage.WriteFileAtomic(filePath, content, new UTF8Encoding(true));
        }

        /// <summary>
        /// Xuất phụ đề song ngữ (Bilingual SRT: gồm câu gốc và câu dịch tiếng Việt).
        /// </summary>
        public static string ExportBilingualSrt(
            IEnumerable<SubtitleItem> items,
            bool reindexSequential = true,
            bool translatedFirst = true)
        {
            var sb = new StringBuilder();
            int seq = 1;

            foreach (var item in items)
            {
                int indexToWrite = reindexSequential ? seq : (item.Index > 0 ? item.Index : seq);
                sb.AppendLine(indexToWrite.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine($"{FormatTimeSpan(item.StartTime)} --> {FormatTimeSpan(item.EndTime)}");

                string trans = !string.IsNullOrWhiteSpace(item.TranslatedText) ? item.TranslatedText.Trim() : item.OriginalText.Trim();
                string orig = item.OriginalText.Trim();

                if (translatedFirst)
                {
                    sb.AppendLine(trans);
                    if (!string.Equals(trans, orig, StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine(orig);
                    }
                }
                else
                {
                    sb.AppendLine(orig);
                    if (!string.Equals(trans, orig, StringComparison.OrdinalIgnoreCase))
                    {
                        sb.AppendLine(trans);
                    }
                }
                sb.AppendLine();
                seq++;
            }

            return sb.ToString();
        }

        public static void SaveBilingualSrtFile(
            string filePath,
            IEnumerable<SubtitleItem> items,
            bool reindexSequential = true,
            bool translatedFirst = true)
        {
            var directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var content = ExportBilingualSrt(items, reindexSequential, translatedFirst);
            SecureStorage.WriteFileAtomic(filePath, content, new UTF8Encoding(true));
        }

        /// <summary>
        /// Xuất phụ đề định dạng WebVTT (.vtt) giữ nguyên định dạng dấu chấm miligiây.
        /// </summary>
        public static string ExportWebVtt(
            IEnumerable<SubtitleItem> items,
            bool useTranslatedText = true)
        {
            var sb = new StringBuilder();
            sb.AppendLine("WEBVTT");
            sb.AppendLine();
            int seq = 1;

            foreach (var item in items)
            {
                string text = useTranslatedText && !string.IsNullOrWhiteSpace(item.TranslatedText)
                    ? item.TranslatedText.Trim()
                    : item.OriginalText.Trim();

                sb.AppendLine(seq.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine($"{FormatWebVttTimeSpan(item.StartTime)} --> {FormatWebVttTimeSpan(item.EndTime)}");
                sb.AppendLine(text);
                sb.AppendLine();
                seq++;
            }

            return sb.ToString();
        }

        public static string FormatWebVttTimeSpan(TimeSpan ts)
        {
            int hours = (int)ts.TotalHours;
            return string.Format(CultureInfo.InvariantCulture,
                "{0:D2}:{1:D2}:{2:D2}.{3:D3}",
                hours,
                ts.Minutes,
                ts.Seconds,
                ts.Milliseconds);
        }

        /// <summary>
        /// Chuẩn hóa và làm sạch tên tệp để an toàn trước các ký tự đặc biệt nguy hiểm trên hệ điều hành Windows.
        /// </summary>
        public static string SanitizeFileName(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return "vietdub_export";
            var invalidChars = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder();
            foreach (char c in fileName)
            {
                if (Array.IndexOf(invalidChars, c) < 0 && c != '"' && c != '<' && c != '>' && c != '|' && c != ':' && c != '*' && c != '?' && c != '\\' && c != '/')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                }
            }
            string clean = sb.ToString().Trim('.', ' ', '_');
            return string.IsNullOrEmpty(clean) ? "vietdub_export" : clean;
        }

        public static string FormatTimeSpan(TimeSpan ts)
        {
            int hours = (int)ts.TotalHours;
            return string.Format(CultureInfo.InvariantCulture,
                "{0:D2}:{1:D2}:{2:D2},{3:D3}",
                hours,
                ts.Minutes,
                ts.Seconds,
                ts.Milliseconds);
        }

        public static (Encoding encoding, string encodingName) DetectEncoding(string filePath)
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return DetectEncodingFromStream(fs);
        }

        public static (Encoding encoding, string encodingName) DetectEncodingFromStream(Stream stream)
        {
            byte[] bom = new byte[4];
            int read = stream.Read(bom, 0, 4);

            if (read >= 3 && bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF)
                return (new UTF8Encoding(true), "UTF-8 BOM");

            if (read >= 2 && bom[0] == 0xFF && bom[1] == 0xFE)
                return (Encoding.Unicode, "UTF-16 LE");

            if (read >= 2 && bom[0] == 0xFE && bom[1] == 0xFF)
                return (Encoding.BigEndianUnicode, "UTF-16 BE");

            if (read >= 4 && bom[0] == 0 && bom[1] == 0 && bom[2] == 0xFE && bom[3] == 0xFF)
                return (Encoding.UTF32, "UTF-32 BE");

            // Đọc một mẫu để kiểm tra tính hợp lệ của UTF-8
            stream.Seek(0, SeekOrigin.Begin);
            int sampleSize = (int)Math.Min(stream.Length, 64 * 1024);
            byte[] sample = new byte[sampleSize];
            int sampleRead = stream.Read(sample, 0, sampleSize);

            if (IsValidUtf8(sample, sampleRead))
            {
                return (new UTF8Encoding(false), "UTF-8");
            }

            // Fallback sang Windows-1252 / ANSI
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                var win1252 = Encoding.GetEncoding(1252);
                return (win1252, "Windows-1252");
            }
            catch
            {
                return (Encoding.Latin1, "Latin-1");
            }
        }

        public static bool IsValidUtf8(byte[] bytes, int count)
        {
            try
            {
                var utf8Strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
                utf8Strict.GetCharCount(bytes, 0, count);
                return true;
            }
            catch (DecoderFallbackException)
            {
                return false;
            }
        }
    }
}
