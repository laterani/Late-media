using System;
using System.Net;

namespace VietDub.Core.Exceptions
{
    /// <summary>
    /// Ngoại lệ xác thực API (HTTP 401 Unauthorized, 403 Forbidden hoặc API Key không hợp lệ).
    /// </summary>
    public class ApiAuthenticationException : Exception
    {
        public HttpStatusCode StatusCode { get; }

        public ApiAuthenticationException(string message, HttpStatusCode statusCode = HttpStatusCode.Unauthorized, Exception? innerException = null)
            : base(message, innerException)
        {
            StatusCode = statusCode;
        }
    }

    /// <summary>
    /// Ngoại lệ chạm ngưỡng giới hạn tốc độ yêu cầu (HTTP 429 Too Many Requests, RPM / TPM rate limits).
    /// </summary>
    public class ApiRateLimitException : Exception
    {
        public TimeSpan? RetryAfter { get; }

        public ApiRateLimitException(string message, TimeSpan? retryAfter = null, Exception? innerException = null)
            : base(message, innerException)
        {
            RetryAfter = retryAfter;
        }
    }

    /// <summary>
    /// Ngoại lệ giao thức mạng hoặc URL không an toàn (HTTP không mã hóa ngoài localhost, chuyển hướng không an toàn, URL sai).
    /// </summary>
    public class ApiProtocolException : Exception
    {
        public ApiProtocolException(string message, Exception? innerException = null)
            : base(message, innerException)
        {
        }
    }

    /// <summary>
    /// Ngoại lệ máy chủ API tạm thời không khả dụng (HTTP 500, 502, 503, 504, 408 hoặc lỗi mạng tạm thời).
    /// </summary>
    public class ApiUnavailableException : Exception
    {
        public HttpStatusCode? StatusCode { get; }

        public ApiUnavailableException(string message, HttpStatusCode? statusCode = null, Exception? innerException = null)
            : base(message, innerException)
        {
            StatusCode = statusCode;
        }
    }
}
