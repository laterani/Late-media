using System;
using System.Diagnostics;
using System.Windows;

namespace VietDub.WPF
{
    public partial class ApiKeyGuideWindow : Window
    {
        public string? AppliedBaseUrl { get; private set; }
        public string? AppliedModel { get; private set; }
        public string? AppliedProviderName { get; private set; }
        public string? AppliedKeyHint { get; private set; }

        public ApiKeyGuideWindow()
        {
            InitializeComponent();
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
                MessageBox.Show(
                    $"Không thể tự động mở trình duyệt web:\n{ex.Message}\n\nBạn có thể truy cập thủ công địa chỉ:\n{url}",
                    "Thông báo",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private void BtnOpenGeminiUrl_Click(object sender, RoutedEventArgs e)
        {
            OpenUrl("https://aistudio.google.com/app/apikey");
        }

        private void BtnApplyGemini_Click(object sender, RoutedEventArgs e)
        {
            AppliedProviderName = "Google Gemini API";
            AppliedBaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai/";
            AppliedModel = "gemini-3.8-flash";
            AppliedKeyHint = "Dạng Key mẫu: Bắt đầu bằng AIzaSy... (khoảng 39 ký tự). Đã điền sẵn URL và Model gemini-3.8-flash!";
            DialogResult = true;
            Close();
        }

        private void BtnOpenGroqUrl_Click(object sender, RoutedEventArgs e)
        {
            OpenUrl("https://console.groq.com/keys");
        }

        private void BtnApplyGroq_Click(object sender, RoutedEventArgs e)
        {
            AppliedProviderName = "GroqCloud";
            AppliedBaseUrl = "https://api.groq.com/openai/v1";
            AppliedModel = "llama-3.3-70b-versatile";
            AppliedKeyHint = "Dạng Key mẫu: Bắt đầu bằng gsk_... (khoảng 56 ký tự). Đã điền sẵn URL và Model Groq!";
            DialogResult = true;
            Close();
        }

        private void BtnOpenOpenRouterUrl_Click(object sender, RoutedEventArgs e)
        {
            OpenUrl("https://openrouter.ai/keys");
        }

        private void BtnApplyOpenRouter_Click(object sender, RoutedEventArgs e)
        {
            AppliedProviderName = "OpenRouter";
            AppliedBaseUrl = "https://openrouter.ai/api/v1";
            AppliedModel = "google/gemini-flash-1.5";
            AppliedKeyHint = "Dạng Key mẫu: Bắt đầu bằng sk-or-v1-... Đã điền sẵn URL và Model OpenRouter!";
            DialogResult = true;
            Close();
        }

        private void BtnOpenCloudflareUrl_Click(object sender, RoutedEventArgs e)
        {
            OpenUrl("https://dash.cloudflare.com/");
        }

        private void BtnApplyCloudflare_Click(object sender, RoutedEventArgs e)
        {
            AppliedProviderName = "Cloudflare Workers AI";
            AppliedBaseUrl = "https://api.cloudflare.com/client/v4/accounts/{ACCOUNT_ID}/ai/v1";
            AppliedModel = "@cf/meta/llama-3.1-8b-instruct";
            AppliedKeyHint = "Dạng Key mẫu: Token 40 ký tự. Lưu ý thay {ACCOUNT_ID} trong Base URL bằng Account ID Cloudflare của bạn!";
            DialogResult = true;
            Close();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }
    }
}
