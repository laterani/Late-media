using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    public class SecureStorageTests
    {
        [Fact]
        public void ProtectAndUnprotect_MatchesOriginalString()
        {
            string secretKey = "sk-test-secret-key-123456789-!@#$%-tiếng-Việt";

            string encrypted = SecureStorage.Protect(secretKey);
            Assert.NotEmpty(encrypted);
            Assert.NotEqual(secretKey, encrypted);

            string decrypted = SecureStorage.Unprotect(encrypted);
            Assert.Equal(secretKey, decrypted);
        }

        [Fact]
        public void Protect_EmptyOrNull_ReturnsEmpty()
        {
            Assert.Equal(string.Empty, SecureStorage.Protect(string.Empty));
            Assert.Equal(string.Empty, SecureStorage.Unprotect(string.Empty));
        }

        [Fact]
        public void AppSettings_Defaults_EnableAudioDuckingIsFalse_AndDubbingVolumeIs100()
        {
            var settings = new VietDub.Core.Models.AppSettings();
            Assert.False(settings.EnableAudioDucking);
            Assert.Equal(100, settings.DubbingVolumePercent);
            Assert.Equal(1, settings.ConfigVersion);
            Assert.False(settings.DecryptionFailed);
        }

        [Fact]
        public void TryUnprotect_CorruptCipher_ReturnsFalseAndExplicitErrorMessage()
        {
            string corruptCipher = System.Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
            bool success = SecureStorage.TryUnprotect(corruptCipher, out string plainText, out string? errorMessage);

            Assert.False(success);
            Assert.Empty(plainText);
            Assert.NotNull(errorMessage);
            Assert.Contains("Không thể giải mã", errorMessage);
        }

        [Fact]
        public void SanitizeSecret_RedactsKeyAndBearer()
        {
            string apiKey = "sk-proj-1234567890abcdef";
            string rawError = $"Lỗi kết nối tới https://api.openai.com với key sk-proj-1234567890abcdef và Authorization: Bearer sk-proj-1234567890abcdef";

            string safeError = SecureStorage.SanitizeSecret(rawError, apiKey);

            Assert.DoesNotContain(apiKey, safeError);
            Assert.Contains("[REDACTED_API_KEY]", safeError);
            Assert.Contains("Bearer [REDACTED_TOKEN]", safeError);
        }

        [Fact]
        public void WriteFileAtomic_WritesContentAndReplacesAtomically()
        {
            string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vietdub_atomic_test_{System.Guid.NewGuid():N}");
            try
            {
                System.IO.Directory.CreateDirectory(tempDir);
                string testFile = System.IO.Path.Combine(tempDir, "settings.json");

                // Ghi lần 1
                SecureStorage.WriteFileAtomic(testFile, "VERSION_1", System.Text.Encoding.UTF8);
                Assert.True(System.IO.File.Exists(testFile));
                Assert.Equal("VERSION_1", System.IO.File.ReadAllText(testFile));

                // Ghi đè lần 2 (atomic replace)
                SecureStorage.WriteFileAtomic(testFile, "VERSION_2_UPDATED", System.Text.Encoding.UTF8);
                Assert.Equal("VERSION_2_UPDATED", System.IO.File.ReadAllText(testFile));
            }
            finally
            {
                if (System.IO.Directory.Exists(tempDir))
                {
                    try { System.IO.Directory.Delete(tempDir, true); } catch { }
                }
            }
        }

        [Fact]
        public void EnsureDirectorySecureAcl_ExecutesWithoutCrashing()
        {
            string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vietdub_acl_test_{System.Guid.NewGuid():N}");
            try
            {
                SecureStorage.EnsureDirectorySecureAcl(tempDir);
                Assert.True(System.IO.Directory.Exists(tempDir));
            }
            finally
            {
                if (System.IO.Directory.Exists(tempDir))
                {
                    try { System.IO.Directory.Delete(tempDir, true); } catch { }
                }
            }
        }
    }
}
