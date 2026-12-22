using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    /// <summary>
    /// Quản lý danh sách các hồ sơ Provider AI (OpenAI, Gemini, Groq, OpenRouter, Ollama local, Custom endpoint).
    /// Mỗi hồ sơ sử dụng DPAPI riêng biệt kèm Entropy theo Id của Profile để bảo vệ khóa API an toàn tuyệt đối.
    /// </summary>
    public static class ProviderProfileManager
    {
        private static byte[] GetProfileEntropy(string profileId)
        {
            return SHA256.HashData(Encoding.UTF8.GetBytes($"VietDub_Profile_Entropy_{profileId}"));
        }

        public static string ProtectApiKey(string plainApiKey, string profileId)
        {
            if (string.IsNullOrEmpty(plainApiKey)) return string.Empty;
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("Mã hóa bảo vệ khóa API bằng DPAPI chỉ được hỗ trợ trên hệ điều hành Windows. Tuyệt đối không fallback bằng Base64 thô.");
            }

            byte[] entropy = GetProfileEntropy(profileId);
            byte[] plainBytes = Encoding.UTF8.GetBytes(plainApiKey);
            byte[] encrypted = ProtectedData.Protect(plainBytes, entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(encrypted);
        }

        public static string UnprotectApiKey(string encryptedBase64, string profileId)
        {
            if (string.IsNullOrEmpty(encryptedBase64)) return string.Empty;
            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("Giải mã bảo vệ khóa API bằng DPAPI chỉ được hỗ trợ trên hệ điều hành Windows.");
            }

            try
            {
                byte[] entropy = GetProfileEntropy(profileId);
                byte[] encryptedBytes = Convert.FromBase64String(encryptedBase64);
                byte[] plainBytes = ProtectedData.Unprotect(encryptedBytes, entropy, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(plainBytes);
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Warning($"Không thể giải mã khóa API cho profile {profileId}", ex);
                return string.Empty;
            }
        }

        public static List<ProviderProfile> GetDefaultProfiles()
        {
            return new List<ProviderProfile>
            {
                ProviderProfile.CreatePreset(ProviderType.OpenAI),
                ProviderProfile.CreatePreset(ProviderType.Gemini),
                ProviderProfile.CreatePreset(ProviderType.Groq),
                ProviderProfile.CreatePreset(ProviderType.OpenRouter),
                ProviderProfile.CreatePreset(ProviderType.Ollama),
                ProviderProfile.CreatePreset(ProviderType.Custom)
            };
        }

        public static void EnsureProfilesInitialized(AppSettings settings)
        {
            if (settings.ProviderProfiles == null || settings.ProviderProfiles.Count == 0)
            {
                settings.ProviderProfiles = GetDefaultProfiles();
                // Gán profile OpenAI làm active mặc định
                settings.ProviderProfiles[0].IsActive = true;
                settings.ActiveProfileId = settings.ProviderProfiles[0].Id;
            }

            // Giải mã API key cho từng profile nếu có
            foreach (var profile in settings.ProviderProfiles)
            {
                if (!string.IsNullOrEmpty(profile.EncryptedApiKey) && string.IsNullOrEmpty(profile.ApiKey))
                {
                    profile.ApiKey = UnprotectApiKey(profile.EncryptedApiKey, profile.Id);
                }
            }
        }

        public static ProviderProfile? GetActiveProfile(AppSettings settings)
        {
            EnsureProfilesInitialized(settings);
            return settings.ProviderProfiles.Find(p => p.Id == settings.ActiveProfileId) ??
                   settings.ProviderProfiles.Find(p => p.IsActive) ??
                   settings.ProviderProfiles[0];
        }

        public static void SetActiveProfile(AppSettings settings, string profileId)
        {
            EnsureProfilesInitialized(settings);
            foreach (var profile in settings.ProviderProfiles)
            {
                profile.IsActive = (profile.Id == profileId);
            }
            settings.ActiveProfileId = profileId;

            var active = GetActiveProfile(settings);
            if (active != null)
            {
                settings.BaseUrl = active.BaseUrl;
                settings.SelectedModel = active.Model;
                settings.ApiKey = active.ApiKey;
                settings.EncryptedApiKey = active.EncryptedApiKey;
                settings.RequestDelayMs = active.RequestDelayMs;
            }
        }
    }
}
