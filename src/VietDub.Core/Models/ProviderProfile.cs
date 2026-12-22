using System;
using System.Text.Json.Serialization;

namespace VietDub.Core.Models
{
    public enum ProviderType
    {
        OpenAI,
        Gemini,
        Groq,
        OpenRouter,
        Ollama,
        Custom
    }

    /// <summary>
    /// Cấu hình hồ sơ nhà cung cấp dịch vụ AI (OpenAI, Gemini, Groq, OpenRouter, Ollama local, Custom endpoint).
    /// </summary>
    public class ProviderProfile
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = "Mặc định";
        public ProviderType ProviderType { get; set; } = ProviderType.OpenAI;
        public string BaseUrl { get; set; } = "https://api.openai.com/v1";
        public string Model { get; set; } = "gpt-4o-mini";
        public string EncryptedApiKey { get; set; } = string.Empty;
        public int RequestDelayMs { get; set; } = 2500;
        public bool IsActive { get; set; } = false;

        [JsonIgnore]
        public string ApiKey { get; set; } = string.Empty;

        [JsonIgnore]
        public bool IsLocalEndpoint =>
            BaseUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase) ||
            BaseUrl.Contains("127.0.0.1", StringComparison.OrdinalIgnoreCase);

        public static ProviderProfile CreatePreset(ProviderType type)
        {
            return type switch
            {
                ProviderType.OpenAI => new ProviderProfile
                {
                    Name = "OpenAI",
                    ProviderType = ProviderType.OpenAI,
                    BaseUrl = "https://api.openai.com/v1",
                    Model = "gpt-4o-mini",
                    RequestDelayMs = 2000
                },
                ProviderType.Gemini => new ProviderProfile
                {
                    Name = "Google Gemini",
                    ProviderType = ProviderType.Gemini,
                    BaseUrl = "https://generativelanguage.googleapis.com/v1beta/openai",
                    Model = "gemini-2.5-flash",
                    RequestDelayMs = 2500
                },
                ProviderType.Groq => new ProviderProfile
                {
                    Name = "Groq Llama",
                    ProviderType = ProviderType.Groq,
                    BaseUrl = "https://api.groq.com/openai/v1",
                    Model = "llama-3.3-70b-versatile",
                    RequestDelayMs = 1500
                },
                ProviderType.OpenRouter => new ProviderProfile
                {
                    Name = "OpenRouter",
                    ProviderType = ProviderType.OpenRouter,
                    BaseUrl = "https://openrouter.ai/api/v1",
                    Model = "google/gemini-2.5-flash",
                    RequestDelayMs = 2000
                },
                ProviderType.Ollama => new ProviderProfile
                {
                    Name = "Ollama Local (Offline)",
                    ProviderType = ProviderType.Ollama,
                    BaseUrl = "http://localhost:11434/v1",
                    Model = "qwen2.5:7b",
                    RequestDelayMs = 500
                },
                _ => new ProviderProfile
                {
                    Name = "Tùy chỉnh nội bộ",
                    ProviderType = ProviderType.Custom,
                    BaseUrl = "http://localhost:8000/v1",
                    Model = "default",
                    RequestDelayMs = 1000
                }
            };
        }
    }
}
