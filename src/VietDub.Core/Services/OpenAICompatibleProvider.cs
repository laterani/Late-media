using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Exceptions;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    public class OpenAICompatibleProvider : ITranslationProvider
    {
        private static readonly SocketsHttpHandler DefaultSocketsHandler = new()
        {
            AllowAutoRedirect = false, // Quản lý chuyển hướng an toàn để chống rò rỉ Authorization Header
            PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            ConnectTimeout = TimeSpan.FromSeconds(30)
        };

        private static readonly HttpClient DefaultHttpClient = new(DefaultSocketsHandler)
        {
            Timeout = TimeSpan.FromSeconds(120) // Nâng lên 120s để hỗ trợ batch lớn và mô hình local LLM
        };

        private readonly HttpClient _httpClient;

        public OpenAICompatibleProvider(HttpClient? httpClient = null)
        {
            _httpClient = httpClient ?? DefaultHttpClient;
        }

        public async Task<bool> TestConnectionAsync(string baseUrl, string apiKey, string model, CancellationToken cancellationToken = default)
        {
            try
            {
                string targetBaseUrl = ApiEndpointValidator.NormalizeBaseUrl(baseUrl);
                var endpointUri = new Uri($"{targetBaseUrl}/chat/completions");

                var payload = new
                {
                    model = string.IsNullOrWhiteSpace(model) ? "gpt-4o-mini" : model,
                    messages = new[]
                    {
                        new { role = "user", content = "Ping" }
                    },
                    max_tokens = 5
                };

                using var response = await SendWithSafeRedirectAsync(
                    uri =>
                    {
                        var req = new HttpRequestMessage(HttpMethod.Post, uri);
                        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
                        return req;
                    },
                    endpointUri,
                    apiKey,
                    cancellationToken);

                return response.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }

        public async Task<List<string>> GetAvailableModelsAsync(string baseUrl, string apiKey, CancellationToken cancellationToken = default)
        {
            var models = new List<string>();
            try
            {
                string targetBaseUrl = ApiEndpointValidator.NormalizeBaseUrl(baseUrl);
                var endpointUri = new Uri($"{targetBaseUrl}/models");

                using var response = await SendWithSafeRedirectAsync(
                    uri => new HttpRequestMessage(HttpMethod.Get, uri),
                    endpointUri,
                    apiKey,
                    cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    string json = await ReadLimitedStringAsync(response.Content, maxBytes: 1024 * 1024, cancellationToken);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("data", out var dataElement) && dataElement.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in dataElement.EnumerateArray())
                        {
                            if (item.TryGetProperty("id", out var idElement))
                            {
                                var id = idElement.GetString();
                                if (!string.IsNullOrEmpty(id))
                                {
                                    models.Add(id);
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // Endpoint /models có thể không được hỗ trợ trên một số proxy, trả về danh sách trống
            }

            return models.OrderBy(m => m).ToList();
        }

        public Task<Dictionary<int, string>> TranslateBatchAsync(
            string baseUrl,
            string apiKey,
            string model,
            string sourceLanguage,
            List<SubtitleItem> items,
            string? precedingContext,
            string? followingContext,
            CancellationToken cancellationToken = default)
        {
            return TranslateBatchAdvancedAsync(
                baseUrl,
                apiKey,
                model,
                sourceLanguage,
                items,
                precedingContext,
                followingContext,
                customPromptTemplate: null,
                glossary: null,
                preserveProperNouns: false,
                cancellationToken: cancellationToken);
        }

        public async Task<Dictionary<int, string>> TranslateBatchAdvancedAsync(
            string baseUrl,
            string apiKey,
            string model,
            string sourceLanguage,
            List<SubtitleItem> items,
            string? precedingContext,
            string? followingContext,
            string? customPromptTemplate = null,
            string? glossary = null,
            bool preserveProperNouns = false,
            CancellationToken cancellationToken = default)
        {
            var results = new Dictionary<int, string>();
            if (items == null || items.Count == 0) return results;

            // Kiểm tra số lượng câu trong lô
            if (items.Count > 50)
            {
                throw new ArgumentException($"Số lượng câu trong một lô ({items.Count}) vượt quá giới hạn tối đa cho phép (50 câu). Vui lòng giảm kích thước lô (Batch Size).", nameof(items));
            }

            // Kiểm tra tổng độ dài văn bản trước khi gửi
            int totalChars = items.Sum(i => i.OriginalText?.Length ?? 0);
            if (totalChars > 45000)
            {
                throw new ArgumentException($"Tổng độ dài văn bản trong lô quá lớn (~{totalChars} ký tự). Vui lòng giảm kích thước lô (Batch Size).", nameof(items));
            }

            // Tập hợp ID hợp lệ cho phép nhận về (ngăn chặn ID lạ và không cho phép AI ghi đè câu ngoài batch)
            var allowedIds = new HashSet<int>(items.Select(i => i.Index));
            string batchRange = $"#{items.First().Index} - #{items.Last().Index}";

            string targetBaseUrl = ApiEndpointValidator.NormalizeBaseUrl(baseUrl);
            var endpointUri = new Uri($"{targetBaseUrl}/chat/completions");

            string systemPrompt = BuildSystemPrompt(customPromptTemplate, glossary, preserveProperNouns);
            string userPrompt = BuildUserPrompt(items, sourceLanguage, precedingContext, followingContext);

            var payload = new
            {
                model = model,
                messages = new object[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                },
                temperature = 0.3,
                max_tokens = 4096
            };

            int maxRetries = 4;
            int baseDelayMs = 2000;

            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    using var response = await SendWithSafeRedirectAsync(
                        uri =>
                        {
                            var req = new HttpRequestMessage(HttpMethod.Post, uri);
                            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
                            return req;
                        },
                        endpointUri,
                        apiKey,
                        cancellationToken);

                    // Xử lý các mã phản hồi không thành công
                    if (!response.IsSuccessStatusCode)
                    {
                        var rawErr = await ReadLimitedStringAsync(response.Content, maxBytes: 64 * 1024, cancellationToken);
                        string safeErr = SecureStorage.SanitizeSecret(TruncateErrorBody(rawErr), apiKey);

                        // 1. Lỗi xác thực (401, 403) -> Ném ngay ApiAuthenticationException, KHÔNG RETRY
                        if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
                        {
                            throw new ApiAuthenticationException($"Lỗi xác thực API ({response.StatusCode}): {safeErr}. Vui lòng kiểm tra lại API Key hoặc quyền truy cập của tài khoản.", response.StatusCode);
                        }

                        // 2. Lỗi Rate Limit (429) -> Thử lại với exponential backoff kèm jitter
                        if (response.StatusCode == HttpStatusCode.TooManyRequests)
                        {
                            if (attempt == maxRetries)
                            {
                                throw new ApiRateLimitException($"API bị giới hạn tốc độ (Rate Limit 429) cho lô {batchRange} sau {maxRetries} lần thử: {safeErr}", response.Headers.RetryAfter?.Delta);
                            }

                            int delay = CalculateBackoffWithJitter(attempt, baseDelayMs, response.Headers.RetryAfter?.Delta);
                            await Task.Delay(delay, cancellationToken);
                            continue;
                        }

                        // 3. Lỗi tạm thời máy chủ (408, 5xx) -> Cho phép retry
                        if (IsTransientStatusCode(response.StatusCode))
                        {
                            if (attempt == maxRetries)
                            {
                                throw new ApiUnavailableException($"Máy chủ AI tạm thời không khả dụng ({response.StatusCode}) khi xử lý lô {batchRange}: {safeErr}", response.StatusCode);
                            }

                            int delay = CalculateBackoffWithJitter(attempt, baseDelayMs, response.Headers.RetryAfter?.Delta);
                            await Task.Delay(delay, cancellationToken);
                            continue;
                        }

                        // 4. Các lỗi client khác (400 Bad Request, 404 Not Found...) -> KHÔNG RETRY
                        var clientEx = new HttpRequestException($"Lỗi yêu cầu API ({response.StatusCode}) cho lô {batchRange}: {safeErr}");
                        clientEx.Data["NonRetryable"] = true;
                        throw clientEx;
                    }

                    // Đọc nội dung phản hồi có giới hạn kích thước tối đa 2MB
                    string responseJson = await ReadLimitedStringAsync(response.Content, maxBytes: 2 * 1024 * 1024, cancellationToken);

                    // Parse JSON response an toàn (phòng trường hợp thiếu choices hoặc message)
                    string content = ExtractContentFromResponse(responseJson);

                    // Parse kết quả và đối chiếu chặt chẽ với allowedIds
                    var duplicateIds = new List<int>();
                    var parsed = ParseTranslatedJson(content, allowedIds, duplicateIds);
                    foreach (var kvp in parsed)
                    {
                        if (!string.IsNullOrWhiteSpace(kvp.Value))
                        {
                            results[kvp.Key] = kvp.Value;
                        }
                    }

                    // Nếu thiếu câu, thử fallback bằng regex
                    if (results.Count < items.Count)
                    {
                        var fallbackParsed = ParseFallbackLines(content, allowedIds);
                        foreach (var kvp in fallbackParsed)
                        {
                            if (!results.ContainsKey(kvp.Key) && !string.IsNullOrWhiteSpace(kvp.Value))
                            {
                                results[kvp.Key] = kvp.Value;
                            }
                        }
                    }

                    // KIỂM TRA TỰ ĐỘNG DỊCH LẠI: Nếu AI bỏ sót một số câu trong lô, tự động gửi dịch lại các câu bị thiếu
                    var missingItems = items.Where(i => !results.ContainsKey(i.Index) || string.IsNullOrWhiteSpace(results[i.Index])).ToList();
                    if (missingItems.Count > 0 && missingItems.Count < items.Count)
                    {
                        try
                        {
                            await Task.Delay(1000, cancellationToken);
                            var retryMissingDict = await TranslateMissingSubBatchAsync(
                                endpointUri, apiKey, model, sourceLanguage, missingItems, allowedIds, cancellationToken);

                            foreach (var kvp in retryMissingDict)
                            {
                                if (!string.IsNullOrWhiteSpace(kvp.Value))
                                {
                                    results[kvp.Key] = kvp.Value;
                                }
                            }
                        }
                        catch
                        {
                            // Bỏ qua lỗi sub-retry để trả về các câu đã dịch được
                        }
                    }

                    return results;
                }
                catch (Exception ex) when (attempt < maxRetries && IsRetryableException(ex))
                {
                    int delay = CalculateBackoffWithJitter(attempt, baseDelayMs, null);
                    await Task.Delay(delay, cancellationToken);
                }
            }

            return results;
        }

        private static bool IsRetryableException(Exception ex)
        {
            if (ex is OperationCanceledException ||
                ex is ApiAuthenticationException ||
                ex is ApiProtocolException ||
                ex is ArgumentException ||
                ex.Data.Contains("NonRetryable"))
            {
                return false;
            }

            return ex is HttpRequestException ||
                   ex is IOException ||
                   ex is TimeoutException;
        }

        private async Task<Dictionary<int, string>> TranslateMissingSubBatchAsync(
            Uri endpointUri,
            string apiKey,
            string model,
            string sourceLanguage,
            List<SubtitleItem> missingItems,
            HashSet<int> allowedIds,
            CancellationToken cancellationToken)
        {
            var dict = new Dictionary<int, string>();
            if (missingItems.Count == 0) return dict;

            var sbItems = new StringBuilder();
            foreach (var item in missingItems)
            {
                sbItems.AppendLine($"{item.Index}: {item.OriginalText.Replace("\r", " ").Replace("\n", " ")}");
            }

            string systemPrompt = "Bạn là dịch giả thuyết minh video tiếng Việt. Hãy dịch chính xác từng câu sang tiếng Việt ngắn gọn, súc tích, dễ nghe kịp. BẮT BUỘC phiên âm hoặc dịch toàn bộ các từ tiếng Anh, từ viết tắt và tên riêng sang âm vần tiếng Việt (ví dụ: video -> vi-đê-ô, OK -> ô kê, AI -> A-I, Facebook -> Phây-sờ-búc) để bộ đọc TTS phát âm chuẩn xác. BẮT BUỘC trả về mảng JSON: [{\"id\": 1, \"text\": \"bản dịch\"}]. Không thêm lời giải thích.";
            var userPrompt = $"Dịch các câu phụ đề sau sang tiếng Việt (Ngôn ngữ: {sourceLanguage}):\n{sbItems}";

            var payload = new
            {
                model = model,
                messages = new object[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userPrompt }
                },
                temperature = 0.2,
                max_tokens = 2048
            };

            using var response = await SendWithSafeRedirectAsync(
                uri =>
                {
                    var req = new HttpRequestMessage(HttpMethod.Post, uri);
                    req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
                    return req;
                },
                endpointUri,
                apiKey,
                cancellationToken);

            if (!response.IsSuccessStatusCode) return dict;

            string responseJson = await ReadLimitedStringAsync(response.Content, maxBytes: 1024 * 1024, cancellationToken);
            string content = ExtractContentFromResponse(responseJson);

            var duplicateIds = new List<int>();
            var parsed = ParseTranslatedJson(content, allowedIds, duplicateIds);
            foreach (var kvp in parsed)
            {
                if (!string.IsNullOrWhiteSpace(kvp.Value))
                {
                    dict[kvp.Key] = kvp.Value;
                }
            }

            if (dict.Count < missingItems.Count)
            {
                var fallback = ParseFallbackLines(content, allowedIds);
                foreach (var kvp in fallback)
                {
                    if (!dict.ContainsKey(kvp.Key) && !string.IsNullOrWhiteSpace(kvp.Value))
                    {
                        dict[kvp.Key] = kvp.Value;
                    }
                }
            }

            return dict;
        }


        /// <summary>
        /// Gửi yêu cầu HTTP và kiểm soát chuyển hướng (redirect) an toàn.
        /// Chặn chuyển hướng hạ cấp từ HTTPS sang HTTP và chặn chuyển hướng sang host khác để không làm rò rỉ Authorization Header.
        /// </summary>
        public async Task<HttpResponseMessage> SendWithSafeRedirectAsync(
            Func<Uri, HttpRequestMessage> requestFactory,
            Uri initialUri,
            string? apiKey,
            CancellationToken cancellationToken,
            int maxRedirects = 3)
        {
            Uri currentUri = initialUri;
            for (int redirectCount = 0; redirectCount <= maxRedirects; redirectCount++)
            {
                var request = requestFactory(currentUri);
                if (!string.IsNullOrEmpty(apiKey))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                }

                HttpResponseMessage response;
                try
                {
                    response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                }
                catch
                {
                    request.Dispose();
                    throw;
                }

                int statusCode = (int)response.StatusCode;
                if (statusCode is 301 or 302 or 307 or 308)
                {
                    var location = response.Headers.Location;
                    if (location == null)
                    {
                        return response;
                    }

                    Uri nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                    if (!ApiEndpointValidator.IsSafeRedirect(currentUri, nextUri, out string? reason))
                    {
                        response.Dispose();
                        request.Dispose();
                        throw new ApiProtocolException(reason ?? "Chuyển hướng không an toàn.");
                    }

                    response.Dispose();
                    request.Dispose();
                    currentUri = nextUri;
                    continue;
                }

                return response;
            }

            throw new ApiProtocolException("Vượt quá số lần chuyển hướng cho phép (tối đa 3 lần).");
        }

        private static bool IsTransientStatusCode(HttpStatusCode statusCode)
        {
            int code = (int)statusCode;
            return statusCode == HttpStatusCode.RequestTimeout ||
                   statusCode == HttpStatusCode.TooManyRequests ||
                   (code >= 500 && code <= 599);
        }

        private static int CalculateBackoffWithJitter(int attempt, int baseDelayMs, TimeSpan? retryAfterHeader)
        {
            int exponential = baseDelayMs * (int)Math.Pow(2, Math.Min(attempt - 1, 4));
            // Thêm jitter ngẫu nhiên từ 150ms đến 650ms để phân tán tải
            int jitter = Random.Shared.Next(150, 650);
            int delay = exponential + jitter;

            if (retryAfterHeader.HasValue)
            {
                delay = Math.Max(delay, (int)retryAfterHeader.Value.TotalMilliseconds);
            }

            return Math.Min(delay, 30000); // Giới hạn tối đa 30s
        }

        /// <summary>
        /// Đọc nội dung phản hồi với ngưỡng giới hạn dung lượng byte tối đa để phòng ngừa tràn RAM.
        /// </summary>
        public static async Task<string> ReadLimitedStringAsync(HttpContent content, int maxBytes, CancellationToken cancellationToken)
        {
            if (content == null) return string.Empty;

            if (content.Headers.ContentLength.HasValue && content.Headers.ContentLength.Value > maxBytes)
            {
                throw new InvalidOperationException($"Phản hồi từ máy chủ API vượt quá giới hạn cho phép ({content.Headers.ContentLength.Value} bytes > {maxBytes} bytes).");
            }

            using var stream = await content.ReadAsStreamAsync(cancellationToken);
            using var ms = new MemoryStream();
            byte[] buffer = new byte[8192];
            int totalRead = 0;
            int bytesRead;

            while ((bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
            {
                totalRead += bytesRead;
                if (totalRead > maxBytes)
                {
                    throw new InvalidOperationException($"Phản hồi từ máy chủ API quá lớn (vượt quá {maxBytes} bytes). Đã ngắt kết nối để bảo toàn bộ nhớ.");
                }
                ms.Write(buffer, 0, bytesRead);
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        }

        private static string TruncateErrorBody(string? body, int maxChars = 250)
        {
            if (string.IsNullOrWhiteSpace(body)) return "Không có nội dung chi tiết.";
            string cleaned = body.Trim().Replace("\r", " ").Replace("\n", " ");
            if (cleaned.Length > maxChars)
            {
                return cleaned.Substring(0, maxChars) + "... (nội dung đã được rút gọn)";
            }
            return cleaned;
        }

        /// <summary>
        /// Trích xuất nội dung content an toàn từ JSON phản hồi của OpenAI-Compatible API.
        /// Phòng thủ triệt để trường hợp thiếu choices, rỗng mảng hoặc thiếu content.
        /// </summary>
        public static string ExtractContentFromResponse(string responseJson)
        {
            if (string.IsNullOrWhiteSpace(responseJson)) return string.Empty;

            try
            {
                using var doc = JsonDocument.Parse(responseJson);

                if (doc.RootElement.TryGetProperty("choices", out var choicesElement) &&
                    choicesElement.ValueKind == JsonValueKind.Array &&
                    choicesElement.GetArrayLength() > 0)
                {
                    var firstChoice = choicesElement[0];
                    if (firstChoice.TryGetProperty("message", out var messageElement) &&
                        messageElement.TryGetProperty("content", out var contentElement) &&
                        contentElement.ValueKind == JsonValueKind.String)
                    {
                        return contentElement.GetString() ?? string.Empty;
                    }
                    else if (firstChoice.TryGetProperty("text", out var textElement) &&
                             textElement.ValueKind == JsonValueKind.String)
                    {
                        return textElement.GetString() ?? string.Empty;
                    }
                }
            }
            catch
            {
                // Nếu JSON toàn thể không parse được, trả về chuỗi rỗng
            }

            return string.Empty;
        }

        public static Dictionary<int, string> ParseTranslatedJson(string rawContent, HashSet<int>? allowedIds = null, List<int>? duplicateIds = null)
        {
            var dict = new Dictionary<int, string>();
            string cleaned = rawContent.Trim();

            // Làm sạch markdown json code block nếu có
            if (cleaned.StartsWith("```json", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned.Substring(7);
            }
            else if (cleaned.StartsWith("```"))
            {
                cleaned = cleaned.Substring(3);
            }
            if (cleaned.EndsWith("```"))
            {
                cleaned = cleaned.Substring(0, cleaned.Length - 3);
            }
            cleaned = cleaned.Trim();

            try
            {
                using var doc = JsonDocument.Parse(cleaned);
                JsonElement? arrayElement = null;

                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    arrayElement = doc.RootElement;
                }
                else if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.Array)
                        {
                            arrayElement = prop.Value;
                            break;
                        }
                    }
                }

                if (arrayElement.HasValue)
                {
                    foreach (var item in arrayElement.Value.EnumerateArray())
                    {
                        ExtractItemFromJson(item, dict, allowedIds, duplicateIds);
                    }
                }
            }
            catch
            {
                ExtractItemsByRegex(cleaned, dict, allowedIds, duplicateIds);
            }

            return dict;
        }


        private static void ExtractItemFromJson(JsonElement item, Dictionary<int, string> dict, HashSet<int>? allowedIds, List<int>? duplicateIds)
        {
            int id = -1;
            string text = string.Empty;

            string[] idFieldNames = { "id", "index", "idx", "no", "num", "key" };
            foreach (var name in idFieldNames)
            {
                if (item.TryGetProperty(name, out var idProp))
                {
                    if (idProp.ValueKind == JsonValueKind.Number && idProp.TryGetInt32(out int parsedNum))
                    {
                        id = parsedNum;
                        break;
                    }
                    else if (idProp.ValueKind == JsonValueKind.String && int.TryParse(idProp.GetString(), out int parsedStrNum))
                    {
                        id = parsedStrNum;
                        break;
                    }
                }
            }

            string[] textFieldNames = { "text", "translation", "translatedText", "translated", "vi", "vietnamese", "content", "sub", "result" };
            foreach (var name in textFieldNames)
            {
                if (item.TryGetProperty(name, out var textProp) && textProp.ValueKind == JsonValueKind.String)
                {
                    text = textProp.GetString() ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(text)) break;
                }
            }

            if (id > 0 && !string.IsNullOrWhiteSpace(text))
            {
                // Kiểm tra ràng buộc: ID phải thuộc đúng tập ID đã gửi
                if (allowedIds != null && !allowedIds.Contains(id))
                {
                    // Loại bỏ ID lạ không nằm trong batch
                    return;
                }

                // Phát hiện ID trùng lặp
                if (dict.ContainsKey(id))
                {
                    duplicateIds?.Add(id);
                    if (text.Trim().Length > dict[id].Length)
                    {
                        dict[id] = text.Trim();
                    }
                    return;
                }

                dict[id] = text.Trim();
            }
        }

        private static void ExtractItemsByRegex(string content, Dictionary<int, string> dict, HashSet<int>? allowedIds, List<int>? duplicateIds)
        {
            var objectRegex = new Regex(
                @"\{\s*""(?:id|index|idx|no|num|key)""\s*:\s*(\d+)\s*,\s*""(?:text|translation|translatedText|vi|content|sub)""\s*:\s*""((?:\\.|[^""\\])*)""\s*\}",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);

            var matches = objectRegex.Matches(content);
            foreach (Match match in matches)
            {
                if (int.TryParse(match.Groups[1].Value, out int id))
                {
                    if (allowedIds != null && !allowedIds.Contains(id))
                    {
                        continue;
                    }

                    string rawText = match.Groups[2].Value;
                    string unescaped = Regex.Unescape(rawText).Trim();
                    if (!string.IsNullOrWhiteSpace(unescaped))
                    {
                        if (dict.ContainsKey(id))
                        {
                            duplicateIds?.Add(id);
                            if (unescaped.Length > dict[id].Length)
                            {
                                dict[id] = unescaped;
                            }
                        }
                        else
                        {
                            dict[id] = unescaped;
                        }
                    }
                }
            }
        }

        public static Dictionary<int, string> ParseFallbackLines(string rawContent, HashSet<int>? allowedIds = null)
        {
            var dict = new Dictionary<int, string>();
            var regex = new Regex(@"(?:^|\n)\s*(?:\[|\#)?\s*(\d+)\s*(?:\])?\s*[:\.\-\)]\s*([^\n]+)", RegexOptions.Compiled);
            var matches = regex.Matches(rawContent);

            foreach (Match match in matches)
            {
                if (int.TryParse(match.Groups[1].Value, out int id))
                {
                    if (allowedIds != null && !allowedIds.Contains(id))
                    {
                        continue;
                    }

                    var text = match.Groups[2].Value.Trim().Trim('"').Trim('\'');
                    if (!dict.ContainsKey(id) && !string.IsNullOrWhiteSpace(text))
                    {
                        dict[id] = text;
                    }
                }
            }

            return dict;
        }

        public static string BuildSystemPrompt(string? customPromptTemplate, string? glossary, bool preserveProperNouns)
        {
            string properNounsInstruction = preserveProperNouns
                ? @"   - Với tên riêng, thương hiệu, địa danh nước ngoài: GIỮ NGUYÊN dạng chữ gốc tiếng Anh / ngôn ngữ gốc (ví dụ: David, New York, Facebook, Google), không phiên âm sang tiếng Việt."
                : @"   - Với tên riêng, thương hiệu, địa danh nước ngoài: Phiên âm cách đọc tiếng Việt (ví dụ: David -> Đê-vít, John -> Giôn, New York -> Niu Oóc, Paris -> Pa-ri, Facebook -> Phây-sờ-búc, Google -> Gúc-gồ, YouTube -> Diu-túp, TikTok -> Tích-tốc).";

            string styleInstruction = (customPromptTemplate?.ToLowerInvariant()) switch
            {
                "concise" => "Dịch ngắn gọn, súc tích tối đa, ưu tiên các câu thoại ngắn để đọc nhanh theo video tốc độ cao.",
                "expressive" => "Dịch biểu cảm, mượt mà, văn phong truyền cảm, giàu ngữ điệu phù hợp cho phim tài liệu hoặc thuyết minh kịch tính.",
                "documentary" => "Dịch chính xác học thuật, trung tính, nghiêm túc, chuẩn xác các thuật ngữ chuyên ngành.",
                _ => "Dịch tự nhiên theo phong cách phim điện ảnh/đời sống, giữ nguyên ý nghĩa và cảm xúc."
            };

            string systemPrompt;
            if (!string.IsNullOrWhiteSpace(customPromptTemplate) &&
                customPromptTemplate != "movie" &&
                customPromptTemplate != "concise" &&
                customPromptTemplate != "expressive" &&
                customPromptTemplate != "documentary")
            {
                systemPrompt = $"{customPromptTemplate.Trim()}\n\n[QUY TẮC TÊN RIÊNG & ĐỊA DANH]:\n{properNounsInstruction}\n\nTrả về ĐÚNG định dạng JSON mảng các đối tượng: [{{\"id\": 1, \"text\": \"Nội dung dịch\"}}]";
            }
            else
            {
                systemPrompt = $@"Bạn là dịch giả phụ đề và thuyết minh video chuyên nghiệp sang tiếng Việt tự nhiên, chuẩn âm thanh thuyết minh (TTS).
Nhiệm vụ của bạn là dịch các câu phụ đề được cung cấp sang tiếng Việt.
Phong cách yêu cầu: {styleInstruction}

YÊU CẦU BẮT BUỘC:
1. Giữ nguyên ý nghĩa, sắc thái cảm xúc, ngữ cảnh hội thoại, đại từ xưng hô phù hợp với hoàn cảnh.
2. QUY TẮC DỊCH VÀ PHIÊN ÂM CHO BỘ ĐỌC (TTS):
   - Với từ tiếng Anh thông thường: Dịch sang nghĩa tiếng Việt tự nhiên (ví dụ: computer -> máy tính, doctor -> bác sĩ, boss -> sếp, car -> ô tô, car key -> chìa khóa xe).
   - Với các từ mượn thông dụng, công nghệ, mạng xã hội: Phiên âm sang tiếng Việt dễ đọc (ví dụ: video -> vi-đê-ô, clip -> cờ-líp, OK/okay -> ô kê, like -> lai, view -> viu, online -> on-lai, fan -> phan, livestream -> lai-xờ-trim, wifi -> oai-phai, game -> gêm).
{properNounsInstruction}
   - Với từ viết tắt tiếng Anh (AI, CEO, FBI, CIA, KFC, VIP, PC, USB...): Phiên âm cách đọc từng chữ cái bằng tiếng Việt (ví dụ: AI -> A-I hoặc trí tuệ nhân tạo, CEO -> Xi-I-Ô, FBI -> Ép-Bi-Ai, VIP -> Víp, PC -> Pi-Xi, KFC -> Ca-Ép-Xê).
3. QUY TẮC THUYẾT MINH: Dịch ngắn gọn, cô đọng, súc tích, độ dài câu dịch tương đương câu thoại gốc để vừa khớp thời lượng phụ đề, tuyệt đối tránh thêm thắt từ ngữ đệm dài dòng làm người xem không nghe kịp.
4. Không tự ý gộp câu, không thêm hoặc bớt câu.
5. Trả về ĐÚNG định dạng JSON mảng các đối tượng: [{{""id"": 1, ""text"": ""Nội dung dịch""}}]
6. KHÔNG giải thích, KHÔNG viết thêm lời mở đầu hay kết thúc.";
            }

            if (!string.IsNullOrWhiteSpace(glossary))
            {
                systemPrompt += $"\n\n[BẢNG THUẬT NGỮ, TÊN NHÂN VẬT & CÁCH XƯNG HÔ BẮT BUỘC ÁP DỤNG]:\n{glossary.Trim()}";
            }

            return systemPrompt;
        }

        public static string BuildUserPrompt(List<SubtitleItem> items, string sourceLanguage, string? precedingContext, string? followingContext)
        {
            var userPromptBuilder = new StringBuilder();
            if (!string.IsNullOrEmpty(precedingContext))
            {
                userPromptBuilder.AppendLine($"[Ngữ cảnh các câu trước đó để tham khảo]:\n{precedingContext}\n");
            }

            userPromptBuilder.AppendLine($"[Danh sách các câu cần dịch sang tiếng Việt (Ngôn ngữ gốc: {sourceLanguage})]:");
            foreach (var item in items)
            {
                userPromptBuilder.AppendLine($"{item.Index}: {item.OriginalText.Replace("\r", " ").Replace("\n", " ")}");
            }

            if (!string.IsNullOrEmpty(followingContext))
            {
                userPromptBuilder.AppendLine($"\n[Ngữ cảnh các câu tiếp theo để tham khảo]:\n{followingContext}");
            }

            return userPromptBuilder.ToString();
        }

        public static (string systemPrompt, string userPrompt) GeneratePromptPreview(
            string sourceLanguage,
            List<SubtitleItem> items,
            string? precedingContext = null,
            string? followingContext = null,
            string? customPromptTemplate = null,
            string? glossary = null,
            bool preserveProperNouns = false)
        {
            string sys = BuildSystemPrompt(customPromptTemplate, glossary, preserveProperNouns);
            string user = BuildUserPrompt(items, sourceLanguage, precedingContext, followingContext);
            return (sys, user);
        }

        public static (int estimatedTokens, double estimatedCostUsd) EstimateTokensAndCost(
            IEnumerable<SubtitleItem> items,
            string model = "gpt-4o-mini")
        {
            int totalChars = items.Sum(i => i.OriginalText?.Length ?? 0);
            int itemCount = items.Count();
            if (itemCount == 0 || totalChars == 0) return (0, 0.0);

            // System prompt + instructions overhead ~ 450 tokens
            int systemTokens = 450;
            // Input prompt: ~3.5 chars per token + IDs and formatting (~15 tokens per item)
            int inputTokens = systemTokens + (int)(totalChars / 3.5) + (itemCount * 15);
            // Output tokens (Vietnamese translation): ~1.2x length in Vietnamese syllables
            int outputTokens = (int)(totalChars * 1.2 / 3.2) + (itemCount * 10);
            int totalTokens = inputTokens + outputTokens;

            double costPerMillionInput = 0.15;
            double costPerMillionOutput = 0.60;

            if (model.Contains("gpt-4o", StringComparison.OrdinalIgnoreCase) && !model.Contains("mini", StringComparison.OrdinalIgnoreCase))
            {
                costPerMillionInput = 2.50;
                costPerMillionOutput = 10.00;
            }
            else if (model.Contains("claude-3-5-sonnet", StringComparison.OrdinalIgnoreCase))
            {
                costPerMillionInput = 3.00;
                costPerMillionOutput = 15.00;
            }
            else if (model.Contains("gemini", StringComparison.OrdinalIgnoreCase))
            {
                costPerMillionInput = 0.075;
                costPerMillionOutput = 0.30;
            }

            double cost = (inputTokens * costPerMillionInput / 1_000_000.0) + (outputTokens * costPerMillionOutput / 1_000_000.0);
            return (totalTokens, Math.Round(cost, 4));
        }
    }
}
