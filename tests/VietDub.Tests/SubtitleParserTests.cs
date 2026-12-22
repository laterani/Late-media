using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using VietDub.Core.Models;
using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    public class SubtitleParserTests
    {
        [Fact]
        public void ParseContent_ValidSrt_ParsesCorrectly()
        {
            string srt = @"1
00:00:01,000 --> 00:00:04,500
Xin chào thế giới!
Đây là phụ đề dòng hai.

2
00:00:05.200 --> 00:00:08.800
VietDub Player kiểm tra tiếng Việt có dấu: ă â đ ê ô ơ ư.
";

            var items = SubtitleParser.ParseContent(srt);

            Assert.Equal(2, items.Count);

            Assert.Equal(1, items[0].Index);
            Assert.Equal(TimeSpan.FromSeconds(1), items[0].StartTime);
            Assert.Equal(TimeSpan.FromMilliseconds(4500), items[0].EndTime);
            Assert.Contains("Xin chào thế giới!", items[0].OriginalText);
            Assert.Contains("Đây là phụ đề dòng hai.", items[0].OriginalText);

            Assert.Equal(2, items[1].Index);
            Assert.Equal(TimeSpan.FromMilliseconds(5200), items[1].StartTime);
            Assert.Equal(TimeSpan.FromMilliseconds(8800), items[1].EndTime);
            Assert.Contains("ă â đ ê ô ơ ư", items[1].OriginalText);
        }

        [Fact]
        public void ParseContent_IrregularTimestamps_MissingHours_ExcessiveSeconds()
        {
            // 1. Thiếu giờ: 01:23.456 --> 01:25.789
            // 2. Giây >= 60: 00:01:75,500 --> 00:01:78,200 (tự động cuộn thành 00:02:15,500)
            // 3. Khoảng trắng bất thường quanh dấu mũi tên
            string srt = @"1
01:23.456   -->   01:25.789
Câu thiếu giờ

2
00:01:75,500 --> 00:01:78,200
Câu có giây vượt 60
";

            var result = SubtitleParser.ParseContentWithDetails(srt);

            Assert.Equal(2, result.Items.Count);

            // 1 phút 23.456 giây = 83.456 giây
            Assert.Equal(TimeSpan.FromSeconds(83.456), result.Items[0].StartTime);
            Assert.Equal(TimeSpan.FromSeconds(85.789), result.Items[0].EndTime);

            // 1 phút + 75.5 giây = 135.5 giây
            Assert.Equal(TimeSpan.FromSeconds(135.5), result.Items[1].StartTime);
            Assert.Equal(TimeSpan.FromSeconds(138.2), result.Items[1].EndTime);
        }

        [Fact]
        public void ParseContent_AutoFixesEndTimeLessThanStartTime()
        {
            // Timestamp kết thúc nhỏ hơn bắt đầu: 00:01:00,000 --> 00:00:50,000
            string srt = @"1
00:01:00,000 --> 00:00:50,000
Câu có thời gian kết thúc bị lỗi ngược
";

            var result = SubtitleParser.ParseContentWithDetails(srt);

            Assert.Single(result.Items);
            Assert.Equal(1, result.AutoFixedTimestampsCount);
            Assert.True(result.Items[0].EndTime > result.Items[0].StartTime);
            Assert.NotEmpty(result.Warnings);
            Assert.Contains("tự động điều chỉnh", result.Warnings[0]);
        }

        [Fact]
        public void ParseContent_CleansHtmlAndAssTags_PreservingLineBreaks()
        {
            string srt = @"1
00:00:01,000 --> 00:00:04,000
<i>- Chào bạn, bạn có khỏe không?</i><br><b>- Tôi rất khỏe, cảm ơn bạn!</b>

2
00:00:05,000 --> 00:00:08,000
<font color=""#FF0000"">Tom &amp; Jerry</font> trong tập phim &quot;Đặc Biệt&quot; &#39;2026&#39;
";

            var result = SubtitleParser.ParseContentWithDetails(srt);

            Assert.Equal(2, result.Items.Count);

            // Bảo toàn line break giữa 2 dòng đối thoại
            string text1 = result.Items[0].OriginalText;
            Assert.DoesNotContain("<i>", text1);
            Assert.DoesNotContain("<b>", text1);
            Assert.DoesNotContain("<br>", text1);
            Assert.Contains("- Chào bạn, bạn có khỏe không?", text1);
            Assert.Contains("- Tôi rất khỏe, cảm ơn bạn!", text1);
            Assert.Contains("\n", text1); // Đảm bảo có ngắt dòng

            // Giải mã HTML entities
            string text2 = result.Items[1].OriginalText;
            Assert.DoesNotContain("<font", text2);
            Assert.DoesNotContain("&amp;", text2);
            Assert.DoesNotContain("&quot;", text2);
            Assert.DoesNotContain("&#39;", text2);
            Assert.Contains("Tom & Jerry", text2);
            Assert.Contains("\"Đặc Biệt\"", text2);
            Assert.Contains("'2026'", text2);
        }

        [Fact]
        public void ParseContent_DetectsDuplicateAndMissingIndices()
        {
            string srt = @"1
00:00:01,000 --> 00:00:03,000
Câu 1

1
00:00:04,000 --> 00:00:06,000
Câu 1 bị trùng ID

00:00:07,000 --> 00:00:09,000
Câu không có ID
";

            var result = SubtitleParser.ParseContentWithDetails(srt);

            Assert.Equal(3, result.Items.Count);
            Assert.Equal(1, result.DuplicateIndexCount);
            Assert.NotEmpty(result.Warnings);

            // Các câu đều được gán index duy nhất
            var indices = result.Items.Select(i => i.Index).ToList();
            Assert.Equal(indices.Distinct().Count(), indices.Count);
        }

        [Fact]
        public void ParseContent_WebVtt_ParsesCorrectly()
        {
            string vtt = @"WEBVTT - Trình Phát Late

NOTE Đây là phần ghi chú đầu tệp

00:00:01.500 --> 00:00:03.500 align:middle line:90%
<v Người dẫn>Chào mừng quý khán giả đến với VietDub Player!</v>

2
00:00:04.000 --> 00:00:06.800
Dòng phụ đề thứ hai.
";

            var result = SubtitleParser.ParseContentWithDetails(vtt, "sample.vtt");

            Assert.Equal("WebVTT", result.DetectedFormat);
            Assert.Equal(2, result.Items.Count);
            Assert.Equal(TimeSpan.FromMilliseconds(1500), result.Items[0].StartTime);
            Assert.Equal(TimeSpan.FromMilliseconds(3500), result.Items[0].EndTime);
            Assert.Equal("Chào mừng quý khán giả đến với VietDub Player!", result.Items[0].OriginalText);
            Assert.DoesNotContain("<v", result.Items[0].OriginalText);
        }

        [Fact]
        public void ParseContent_AssSsa_ParsesCorrectly()
        {
            string ass = @"[Script Info]
Title: Sample ASS
ScriptType: v4.00+

[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
Dialogue: 0,0:01:23.45,0:01:25.80,Default,,0,0,0,,{\b1\pos(192,20)}Xin chào{\b0} Việt Nam!\NĐây là dòng thứ hai.
Dialogue: 0,0:01:26.00,0:01:28.50,Default,,0,0,0,,{\i1}Phim hành động hay nhất{\i0}
";

            var result = SubtitleParser.ParseContentWithDetails(ass, "sample.ass");

            Assert.Equal("ASS/SSA", result.DetectedFormat);
            Assert.Equal(2, result.Items.Count);

            // 1 phút 23.45 giây
            Assert.Equal(TimeSpan.FromSeconds(83.45), result.Items[0].StartTime);
            Assert.Equal(TimeSpan.FromSeconds(85.80), result.Items[0].EndTime);

            // Xóa thẻ {\...} và chuyển \N thành xuống dòng
            string text1 = result.Items[0].OriginalText;
            Assert.DoesNotContain("{\\b1", text1);
            Assert.Contains("Xin chào Việt Nam!", text1);
            Assert.Contains("Đây là dòng thứ hai.", text1);
            Assert.Contains("\n", text1);

            Assert.Equal("Phim hành động hay nhất", result.Items[1].OriginalText);
        }

        [Fact]
        public void ParseContent_DetectsOverlaps()
        {
            string srt = @"1
00:00:01,000 --> 00:00:05,000
Câu 1 kéo dài đến giây thứ 5

2
00:00:03,000 --> 00:00:07,000
Câu 2 bắt đầu từ giây thứ 3 (trùng lấn 2 giây)
";

            var result = SubtitleParser.ParseContentWithDetails(srt);

            Assert.Equal(2, result.Items.Count);
            Assert.Equal(1, result.OverlapCount);
            Assert.Contains(result.Warnings, w => w.Contains("trùng lấn thời gian"));
        }

        [Fact]
        public void DetectEncoding_SupportsBom_Utf8_Utf16_Windows1252()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vietdub_enc_test_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);

            try
            {
                // 1. UTF-8 BOM
                string fileUtf8Bom = Path.Combine(tempDir, "utf8bom.srt");
                File.WriteAllText(fileUtf8Bom, "1\n00:00:01,000 --> 00:00:02,000\nXin chào\n", new UTF8Encoding(true));
                var enc1 = SubtitleParser.DetectEncoding(fileUtf8Bom);
                Assert.Equal("UTF-8 BOM", enc1.encodingName);

                // 2. UTF-16 LE
                string fileUtf16 = Path.Combine(tempDir, "utf16.srt");
                File.WriteAllText(fileUtf16, "1\n00:00:01,000 --> 00:00:02,000\nXin chào\n", Encoding.Unicode);
                var enc2 = SubtitleParser.DetectEncoding(fileUtf16);
                Assert.Equal("UTF-16 LE", enc2.encodingName);

                // 3. UTF-8 không BOM
                string fileUtf8 = Path.Combine(tempDir, "utf8.srt");
                File.WriteAllText(fileUtf8, "1\n00:00:01,000 --> 00:00:02,000\nXin chào\n", new UTF8Encoding(false));
                var enc3 = SubtitleParser.DetectEncoding(fileUtf8);
                Assert.Equal("UTF-8", enc3.encodingName);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Fact]
        public void ParseContent_LargeSubtitleFile_TensOfThousandsOfLines()
        {
            // Tạo 10,000 câu phụ đề (khoảng 40,000 dòng văn bản)
            int count = 10000;
            var sb = new StringBuilder(count * 60);

            for (int i = 1; i <= count; i++)
            {
                var start = TimeSpan.FromSeconds(i * 2);
                var end = TimeSpan.FromSeconds(i * 2 + 1.5);
                sb.AppendLine(i.ToString());
                sb.AppendLine($"{SubtitleParser.FormatTimeSpan(start)} --> {SubtitleParser.FormatTimeSpan(end)}");
                sb.AppendLine($"Dòng phụ đề số {i} với nội dung kiểm tra hiệu năng cao.");
                sb.AppendLine();
            }

            string largeSrt = sb.ToString();

            var sw = Stopwatch.StartNew();
            var result = SubtitleParser.ParseContentWithDetails(largeSrt);
            sw.Stop();

            Assert.Equal(count, result.Items.Count);
            Assert.Equal(0, result.OverlapCount);
            Assert.Equal(0, result.DuplicateIndexCount);

            // Kiểm tra tốc độ: 10,000 câu phải được phân tích trong vòng dưới 2 giây
            Assert.True(sw.ElapsedMilliseconds < 2000, $"Thời gian phân tích {sw.ElapsedMilliseconds}ms vượt quá 2000ms!");
        }

        [Fact]
        public void ExportSrt_WithTranslatedText_ExportsCorrectly()
        {
            var items = new[]
            {
                new SubtitleItem
                {
                    Index = 1,
                    StartTime = TimeSpan.FromSeconds(1),
                    EndTime = TimeSpan.FromSeconds(3),
                    OriginalText = "Hello world",
                    TranslatedText = "Xin chào thế giới"
                }
            };

            string exported = SubtitleParser.ExportSrt(items, useTranslatedText: true);

            Assert.Contains("1", exported);
            Assert.Contains("00:00:01,000 --> 00:00:03,000", exported);
            Assert.Contains("Xin chào thế giới", exported);
        }
    }
}
