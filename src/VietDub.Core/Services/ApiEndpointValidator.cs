using System;
using VietDub.Core.Exceptions;

namespace VietDub.Core.Services
{
    public class EndpointValidationResult
    {
        public bool IsValid { get; set; }
        public Uri? Uri { get; set; }
        public bool IsLocalLoopback { get; set; }
        public bool IsUnencryptedHttp { get; set; }
        public string? WarningMessage { get; set; }
        public string? ErrorMessage { get; set; }
    }

    public static class ApiEndpointValidator
    {
        /// <summary>
        /// Kiểm tra và chuẩn hóa URL endpoint API theo các quy tắc bảo mật:
        /// 1. Chỉ cho phép https:// cho môi trường mạng internet/production.
        /// 2. Chỉ cho phép http:// cho localhost hoặc 127.0.0.1 / [::1] (các mô hình AI chạy local như Ollama, LM Studio, vLLM).
        /// 3. Cảnh báo rõ ràng khi kết nối HTTP không mã hóa.
        /// 4. Tự động chuẩn hóa các URL đặc thù (như Gemini endpoint).
        /// </summary>
        public static EndpointValidationResult ValidateUrl(string rawUrl)
        {
            var result = new EndpointValidationResult();

            if (string.IsNullOrWhiteSpace(rawUrl))
            {
                result.IsValid = false;
                result.ErrorMessage = "Địa chỉ API (Base URL) không được để trống.";
                return result;
            }

            string normalized = rawUrl.Trim();
            if (!normalized.Contains("://"))
            {
                // Mặc định thêm https:// nếu người dùng chỉ nhập domain mà quên nhập scheme (vd: api.openai.com/v1)
                normalized = "https://" + normalized;
            }

            if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
            {
                result.IsValid = false;
                result.ErrorMessage = $"Địa chỉ API không đúng định dạng URL hợp lệ: '{rawUrl}'";
                return result;
            }

            result.Uri = uri;

            bool isHttp = uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase);
            bool isHttps = uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase);

            if (!isHttp && !isHttps)
            {
                result.IsValid = false;
                result.ErrorMessage = $"Giao thức '{uri.Scheme}' không được hỗ trợ. Chỉ hỗ trợ HTTPS hoặc HTTP cho máy chủ cục bộ (localhost).";
                return result;
            }

            bool isLoopback = uri.IsLoopback ||
                              uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                              uri.Host.Equals("127.0.0.1") ||
                              uri.Host.Equals("::1") ||
                              uri.Host.Equals("[::1]");

            result.IsLocalLoopback = isLoopback;

            if (isHttp)
            {
                result.IsUnencryptedHttp = true;
                if (!isLoopback)
                {
                    result.IsValid = false;
                    result.ErrorMessage = "Giao thức HTTP không mã hóa bị từ chối trên mạng ngoài để chống rò rỉ API Key. Vui lòng sử dụng HTTPS (chỉ cho phép HTTP với máy chủ cục bộ localhost / 127.0.0.1).";
                    return result;
                }
                else
                {
                    result.WarningMessage = "⚠️ Đang kết nối qua HTTP không mã hóa tới máy chủ cục bộ (Localhost). Hãy đảm bảo đây là dịch vụ AI local nội bộ an toàn.";
                }
            }

            result.IsValid = true;
            return result;
        }

        /// <summary>
        /// Ném ApiProtocolException nếu endpoint không đạt tiêu chuẩn an toàn.
        /// </summary>
        public static Uri EnsureValidEndpoint(string rawUrl)
        {
            var validation = ValidateUrl(rawUrl);
            if (!validation.IsValid)
            {
                throw new ApiProtocolException(validation.ErrorMessage ?? "Địa chỉ API không an toàn.");
            }
            return validation.Uri!;
        }

        /// <summary>
        /// Chuẩn hóa đường dẫn Base URL cho các dịch vụ AI phổ biến (vd: Google Gemini API).
        /// </summary>
        public static string NormalizeBaseUrl(string rawUrl)
        {
            var uri = EnsureValidEndpoint(rawUrl);
            string url = uri.ToString().TrimEnd('/');

            // Chuẩn hóa endpoint Google Gemini nếu thiếu đường dẫn /openai
            if (url.Contains("generativelanguage.googleapis.com", StringComparison.OrdinalIgnoreCase))
            {
                if (!url.EndsWith("/openai", StringComparison.OrdinalIgnoreCase))
                {
                    if (url.EndsWith("/v1beta", StringComparison.OrdinalIgnoreCase))
                    {
                        url += "/openai";
                    }
                    else
                    {
                        url += "/v1beta/openai";
                    }
                }
            }

            return url;
        }

        /// <summary>
        /// Kiểm tra tính an toàn khi máy chủ phản hồi mã chuyển hướng (301, 302, 307, 308).
        /// Ngăn chặn rò rỉ Authorization Header sang máy chủ khác (Cross-Host Redirect Leak) hoặc hạ cấp sang HTTP.
        /// </summary>
        public static bool IsSafeRedirect(Uri originalUri, Uri redirectUri, out string? reason)
        {
            reason = null;

            // Không cho phép chuyển hướng hạ cấp từ HTTPS sang HTTP
            if (originalUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) &&
                redirectUri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase))
            {
                reason = "Phát hiện chuyển hướng không an toàn hạ cấp từ HTTPS sang HTTP.";
                return false;
            }

            // Chuyển hướng sang host khác có nguy cơ lộ Bearer token
            if (!originalUri.Host.Equals(redirectUri.Host, StringComparison.OrdinalIgnoreCase))
            {
                reason = $"Phát hiện chuyển hướng sang máy chủ khác ({originalUri.Host} -> {redirectUri.Host}). Đã chặn để bảo vệ API key.";
                return false;
            }

            return true;
        }
    }
}
