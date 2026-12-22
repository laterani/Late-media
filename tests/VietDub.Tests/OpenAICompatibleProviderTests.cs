using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Exceptions;
using VietDub.Core.Models;
using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    public class MockHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;
        public int CallCount { get; private set; }

        public MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_handler(request));
        }
    }

    public class OpenAICompatibleProviderTests
    {
        [Theory]
        [InlineData("https://api.openai.com/v1", true, false)]
        [InlineData("http://localhost:11434/v1", true, true)]
        [InlineData("http://127.0.0.1:8000/v1", true, true)]
        [InlineData("http://[::1]:8000/v1", true, true)]
        public void ApiEndpointValidator_AcceptsValidHttpsAndLocalhostHttp(string url, bool expectedValid, bool expectedLocal)
        {
            var result = ApiEndpointValidator.ValidateUrl(url);
            Assert.Equal(expectedValid, result.IsValid);
            Assert.Equal(expectedLocal, result.IsLocalLoopback);
            if (expectedLocal)
            {
                Assert.NotNull(result.WarningMessage);
            }
        }

        [Theory]
        [InlineData("http://api.openai.com/v1")] // HTTP ra mạng ngoài
        [InlineData("http://groq.com/openai/v1")]
        [InlineData("ftp://api.example.com")]     // Scheme không hợp lệ
        [InlineData("   ")]                       // Rỗng
        public void ApiEndpointValidator_RejectsUnencryptedExternalHttpAndInvalidSchemes(string url)
        {
            var result = ApiEndpointValidator.ValidateUrl(url);
            Assert.False(result.IsValid);
            Assert.NotNull(result.ErrorMessage);
            Assert.Throws<ApiProtocolException>(() => ApiEndpointValidator.EnsureValidEndpoint(url));
        }

        [Fact]
        public void ApiEndpointValidator_NormalizesGeminiUrl()
        {
            string raw = "https://generativelanguage.googleapis.com/v1beta";
            string normalized = ApiEndpointValidator.NormalizeBaseUrl(raw);
            Assert.EndsWith("/openai", normalized);
        }

        [Fact]
        public void ApiEndpointValidator_DetectsUnsafeRedirects()
        {
            var origin = new Uri("https://api.example.com/v1/chat");

            // 1. Chuyển hướng sang host khác -> Không an toàn (chống rò rỉ token)
            var crossHost = new Uri("https://malicious-site.com/v1/chat");
            bool safeCross = ApiEndpointValidator.IsSafeRedirect(origin, crossHost, out string? reasonCross);
            Assert.False(safeCross);
            Assert.Contains("sang máy chủ khác", reasonCross);

            // 2. Chuyển hướng hạ cấp HTTPS -> HTTP -> Không an toàn
            var downgrade = new Uri("http://api.example.com/v1/chat");
            bool safeDowngrade = ApiEndpointValidator.IsSafeRedirect(origin, downgrade, out string? reasonDown);
            Assert.False(safeDowngrade);
            Assert.Contains("hạ cấp từ HTTPS sang HTTP", reasonDown);

            // 3. Chuyển hướng nội bộ cùng host và scheme HTTPS -> An toàn
            var sameHost = new Uri("https://api.example.com/v2/chat");
            bool safeSame = ApiEndpointValidator.IsSafeRedirect(origin, sameHost, out _);
            Assert.True(safeSame);
        }

        [Fact]
        public void ExtractContentFromResponse_HandlesMissingFieldsGracefully()
        {
            // JSON thiếu choices
            string jsonNoChoices = "{\"id\": \"chatcmpl-1\"}";
            Assert.Empty(OpenAICompatibleProvider.ExtractContentFromResponse(jsonNoChoices));

            // JSON choices rỗng
            string jsonEmptyChoices = "{\"choices\": []}";
            Assert.Empty(OpenAICompatibleProvider.ExtractContentFromResponse(jsonEmptyChoices));

            // JSON thiếu message hoặc content
            string jsonNoContent = "{\"choices\": [{\"index\": 0}]}";
            Assert.Empty(OpenAICompatibleProvider.ExtractContentFromResponse(jsonNoContent));

            // JSON hợp lệ
            string jsonValid = "{\"choices\": [{\"message\": {\"content\": \"Xin chào\"}}]}";
            Assert.Equal("Xin chào", OpenAICompatibleProvider.ExtractContentFromResponse(jsonValid));
        }

        [Fact]
        public void ParseTranslatedJson_StrictlyFiltersAllowedIds_AndDetectsDuplicates()
        {
            // Batch chỉ có câu #1 và câu #2
            var allowedIds = new HashSet<int> { 1, 2 };
            var duplicateIds = new List<int>();

            // AI trả về câu #1, câu #2, câu lạ #99 (ngoài batch), và câu #1 bị lặp lại (duplicate)
            string aiOutput = @"[
                {""id"": 1, ""text"": ""Câu một ngắn""},
                {""id"": 1, ""text"": ""Câu một bản dịch đầy đủ hơn""},
                {""id"": 2, ""text"": ""Câu hai""},
                {""id"": 99, ""text"": ""Câu lạ không thuộc batch""}
            ]";

            var result = OpenAICompatibleProvider.ParseTranslatedJson(aiOutput, allowedIds, duplicateIds);

            // Phải chứa ID 1 và 2
            Assert.True(result.ContainsKey(1));
            Assert.True(result.ContainsKey(2));
            // KHÔNG ĐƯỢC CHỨA ID 99 (bảo vệ các câu ngoài batch không bị ghi đè)
            Assert.False(result.ContainsKey(99));

            // Phát hiện ID 1 bị trùng và giữ bản dịch tốt hơn
            Assert.Contains(1, duplicateIds);
            Assert.Equal("Câu một bản dịch đầy đủ hơn", result[1]);
        }

        [Fact]
        public async Task TranslateBatchAsync_ThrowsImmediatelyOn401Unauthorized_WithoutRetry()
        {
            var mockHandler = new MockHttpMessageHandler(req =>
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent("{\"error\": {\"message\": \"Invalid API Key provided.\"}}")
                };
            });

            var httpClient = new HttpClient(mockHandler);
            var provider = new OpenAICompatibleProvider(httpClient);

            var items = new List<SubtitleItem>
            {
                new SubtitleItem { Index = 1, OriginalText = "Hello" }
            };

            // Lỗi 401 phải ném ngay ApiAuthenticationException và KHÔNG được retry lặp lại
            await Assert.ThrowsAsync<ApiAuthenticationException>(async () =>
            {
                await provider.TranslateBatchAsync(
                    "https://api.openai.com/v1",
                    "invalid-key",
                    "gpt-4o-mini",
                    "English",
                    items,
                    null,
                    null);
            });

            // Chỉ gọi đúng 1 lần (không retry lỗi 401)
            Assert.Equal(1, mockHandler.CallCount);
        }

        [Fact]
        public async Task TranslateBatchAsync_ThrowsImmediatelyOn400BadRequest_WithoutRetry()
        {
            var mockHandler = new MockHttpMessageHandler(req =>
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("{\"error\": \"Bad request format\"}")
                };
            });

            var httpClient = new HttpClient(mockHandler);
            var provider = new OpenAICompatibleProvider(httpClient);

            var items = new List<SubtitleItem>
            {
                new SubtitleItem { Index = 1, OriginalText = "Hello" }
            };

            await Assert.ThrowsAsync<HttpRequestException>(async () =>
            {
                await provider.TranslateBatchAsync(
                    "https://api.openai.com/v1",
                    "key",
                    "model",
                    "English",
                    items,
                    null,
                    null);
            });

            // Lỗi 400 không retry
            Assert.Equal(1, mockHandler.CallCount);
        }

        [Fact]
        public async Task TranslateBatchAsync_RetriesOn503Unavailable_ThenThrowsApiUnavailableException()
        {
            var mockHandler = new MockHttpMessageHandler(req =>
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("Service Unavailable")
                };
            });

            var httpClient = new HttpClient(mockHandler);
            var provider = new OpenAICompatibleProvider(httpClient);

            var items = new List<SubtitleItem>
            {
                new SubtitleItem { Index = 1, OriginalText = "Hello" }
            };

            // Khi 503 kéo dài, provider retry đủ 4 lần rồi ném ApiUnavailableException
            await Assert.ThrowsAsync<ApiUnavailableException>(async () =>
            {
                await provider.TranslateBatchAsync(
                    "https://api.openai.com/v1",
                    "key",
                    "model",
                    "English",
                    items,
                    null,
                    null);
            });

            Assert.Equal(4, mockHandler.CallCount);
        }

        [Fact]
        public async Task TranslateBatchAsync_ValidatesBatchItemCountLimit()
        {
            var provider = new OpenAICompatibleProvider();
            var tooManyItems = new List<SubtitleItem>();
            for (int i = 1; i <= 51; i++) // Vượt quá 50 câu
            {
                tooManyItems.Add(new SubtitleItem { Index = i, OriginalText = $"Text {i}" });
            }

            await Assert.ThrowsAsync<ArgumentException>(async () =>
            {
                await provider.TranslateBatchAsync(
                    "https://api.openai.com/v1",
                    "key",
                    "model",
                    "English",
                    tooManyItems,
                    null,
                    null);
            });
        }
    }
}
