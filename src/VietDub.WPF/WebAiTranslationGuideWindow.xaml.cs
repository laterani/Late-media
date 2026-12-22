using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace VietDub.WPF
{
    public partial class WebAiTranslationGuideWindow : Window
    {
        public Action? ExportSrtRequested { get; set; }
        public Action? ImportSrtRequested { get; set; }

        private readonly DispatcherTimer _copyStatusTimer;

        public const string StandardAiPrompt = @"Bạn là một chuyên gia dịch thuật phụ đề phim và thuyết minh video chuyên nghiệp sang tiếng Việt tự nhiên, chuẩn âm thanh cho bộ đọc thuyết minh (TTS).

Tôi sẽ cung cấp cho bạn toàn bộ nội dung của tệp phụ đề định dạng SubRip (.srt). Nhiệm vụ của bạn là dịch toàn bộ nội dung các câu thoại sang tiếng Việt chuẩn xác và trả về đúng định dạng tệp .srt hoàn chỉnh từ đầu đến cuối.

YÊU CẦU BẮT BUỘC:
1. BẢO TOÀN ĐỊNH DẠNG SRT:
   - Giữ nguyên số thứ tự câu (Index: 1, 2, 3...)
   - Giữ nguyên mốc thời gian hiển thị (ví dụ: 00:01:23,456 --> 00:01:26,789). Tuyệt đối không làm sai lệch mốc thời gian.
   - Giữ nguyên cấu trúc phân đoạn và dòng trống giữa các câu phụ đề.

2. QUY TẮC THUYẾT MINH (TTS) - NGẮN GỌN & KHỚP THỜI LƯỢNG:
   - Dịch tự nhiên, thuần Việt, cô đọng, súc tích.
   - Độ dài câu dịch phải tương đương hoặc ngắn hơn câu thoại gốc để giọng đọc nói vừa vặn với thời lượng hiển thị phụ đề, tránh nói dồn dập hoặc đè sang câu sau.

3. QUY TẮC PHIÊN ÂM TIẾNG ANH CHO BỘ ĐỌC (TTS):
   - Bộ đọc thuyết minh Piper TTS chỉ phát âm được âm vần tiếng Việt, KHÔNG đọc được tiếng Anh.
   - Tuyệt đối KHÔNG giữ nguyên từ tiếng Anh trong câu dịch:
     + Từ tiếng Anh thông thường: Dịch sang nghĩa tiếng Việt tương đương (ví dụ: computer -> máy tính, doctor -> bác sĩ, car -> xe hơi, boss -> sếp).
     + Từ mượn thông dụng, công nghệ, mạng xã hội: Phiên âm sang tiếng Việt dễ đọc (ví dụ: video -> vi-đê-ô, clip -> cờ-líp, OK/okay -> ô kê, like -> lai, view -> viu, livestream -> lai-xờ-trim, wifi -> oai-phai, game -> gêm, online -> on-lai, fan -> phan).
     + Tên riêng & địa danh nước ngoài: Phiên âm cách đọc tiếng Việt (ví dụ: David -> Đê-vít, John -> Giôn, New York -> Niu Oóc, Paris -> Pa-ri, Facebook -> Phây-sờ-búc, YouTube -> Diu-túp, TikTok -> Tích-tốc).
     + Từ viết tắt tiếng Anh: Phiên âm cách đọc từng chữ cái bằng tiếng Việt (ví dụ: AI -> A-I, FBI -> Ép-Bi-Ai, CEO -> Xi-I-Ô, KFC -> Ca-Ép-Xê, VIP -> Víp, PC -> Pi-Xi, USB -> U-Ét-Bê).

4. ĐỊNH DẠNG ĐẦU RA:
   - Trả về toàn bộ tệp SRT hoàn chỉnh từ câu đầu đến câu cuối.
   - Không viết lời mở đầu, không giải thích ngoài lề, không chia nhỏ đứt quãng, để tôi có thể tải hoặc sao chép lưu thành file .srt dùng ngay.";

        public WebAiTranslationGuideWindow()
        {
            InitializeComponent();
            TxtPromptContent.Text = StandardAiPrompt;

            _copyStatusTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2.5)
            };
            _copyStatusTimer.Tick += (s, e) =>
            {
                _copyStatusTimer.Stop();
                TxtCopyStatus.Text = string.Empty;
            };
        }

        private void BtnOpenClaude_Click(object sender, RoutedEventArgs e)
        {
            OpenUrl("https://claude.ai/");
        }

        private void BtnOpenChatGPT_Click(object sender, RoutedEventArgs e)
        {
            OpenUrl("https://chatgpt.com/");
        }

        private void BtnCopyPrompt_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(StandardAiPrompt);
                TxtCopyStatus.Text = "✅ Đã sao chép câu lệnh!";
                _copyStatusTimer.Stop();
                _copyStatusTimer.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Không thể sao chép vào bộ nhớ tạm: {ex.Message}", "Lỗi sao chép", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BtnExportCurrentSrt_Click(object sender, RoutedEventArgs e)
        {
            ExportSrtRequested?.Invoke();
        }

        private void BtnImportTranslatedSrt_Click(object sender, RoutedEventArgs e)
        {
            ImportSrtRequested?.Invoke();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private static void OpenUrl(string url)
        {
            try
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                    (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                     !uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new ArgumentException("Liên kết không hợp lệ. Chỉ hỗ trợ HTTP/HTTPS.");
                }

                var psi = new ProcessStartInfo
                {
                    FileName = uri.AbsoluteUri,
                    UseShellExecute = true
                };
                using var proc = Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Không thể mở trình duyệt web:\n{ex.Message}\n\nVui lòng tự mở trình duyệt và truy cập: {url}", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
    }
}
