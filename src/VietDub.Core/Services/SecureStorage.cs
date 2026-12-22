using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    public class SecureStorage
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VietDubPlayer.DPAPI.Entropy.Salt.2026");

        /// <summary>
        /// Lấy đường dẫn thư mục cấu hình và áp dụng ACL bảo mật chỉ cho phép người dùng hiện tại truy cập.
        /// </summary>
        public static string GetConfigDirectory()
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var dir = Path.Combine(appData, "VietDubPlayer");
            EnsureDirectorySecureAcl(dir);
            return dir;
        }

        public static string GetConfigFilePath()
        {
            return Path.Combine(GetConfigDirectory(), "config.json");
        }

        public static string GetDefaultCacheDirectory()
        {
            var dir = Path.Combine(GetConfigDirectory(), "Cache");
            EnsureDirectorySecureAcl(dir);
            return dir;
        }

        /// <summary>
        /// Đặt quyền NTFS ACL để chỉ tài khoản người dùng hiện tại và SYSTEM có toàn quyền truy cập thư mục.
        /// Ngăn chặn các tài khoản khác trên máy dùng chung (shared PC) đọc trộm cấu hình và bộ nhớ đệm.
        /// </summary>
        public static void EnsureDirectorySecureAcl(string directoryPath)
        {
            if (string.IsNullOrEmpty(directoryPath)) return;

            try
            {
                var dirInfo = new DirectoryInfo(directoryPath);
                if (!dirInfo.Exists)
                {
                    dirInfo.Create();
                }

                if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    return;
                }

                var currentUser = WindowsIdentity.GetCurrent().User;
                if (currentUser == null) return;

                var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
                var security = new DirectorySecurity();

                // Chặn kế thừa quyền từ thư mục cha và xóa bỏ các quyền cũ kế thừa
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

                // Cấp FullControl cho người dùng Windows hiện tại
                security.AddAccessRule(new FileSystemAccessRule(
                    currentUser,
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));

                // Cấp FullControl cho tiến trình SYSTEM
                security.AddAccessRule(new FileSystemAccessRule(
                    systemSid,
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));

                dirInfo.SetAccessControl(security);
            }
            catch
            {
                // Tiếp tục hoạt động bình thường nếu môi trường giới hạn quyền truy cập quản trị ACL
            }
        }

        /// <summary>
        /// Ghi file an toàn theo cơ chế Atomic Write (ghi ra file tạm trước rồi tráo đổi nguyên tử).
        /// Tránh hỏng file cấu hình hoặc project state nếu ứng dụng bị tắt đột ngột lúc đang ghi.
        /// </summary>
        public static void WriteFileAtomic(string filePath, string content, Encoding encoding)
        {
            string dir = Path.GetDirectoryName(filePath) ?? "";
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string tempPath = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tempPath, content, encoding);

                if (File.Exists(filePath))
                {
                    File.Replace(tempPath, filePath, null, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(tempPath, filePath);
                }
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Debug($"File.Replace thất bại, chuyển sang File.Copy: {filePath}", ex);
                // Fallback nếu File.Replace gặp hạn chế phân quyền
                File.Copy(tempPath, filePath, overwrite: true);
                try { File.Delete(tempPath); }
                catch (Exception delEx) { SafeDiagnosticLogger.Debug($"Lỗi dọn tệp tạm atomic write: {tempPath}", delEx); }
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); }
                    catch (Exception delEx) { SafeDiagnosticLogger.Debug($"Lỗi dọn tệp tạm atomic write trong finally: {tempPath}", delEx); }
                }
            }
        }

        /// <summary>
        /// Mã hóa an toàn khóa API bằng Windows DPAPI (CurrentUser).
        /// Tuyệt đối không lưu plaintext hoặc fallback Base64.
        /// </summary>
        public static string Protect(string plainText)
        {
            if (string.IsNullOrEmpty(plainText))
                return string.Empty;

            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                throw new PlatformNotSupportedException("Bảo mật DPAPI chỉ được hỗ trợ trên hệ điều hành Windows.");
            }

            try
            {
                byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
                byte[] encrypted = ProtectedData.Protect(plainBytes, Entropy, DataProtectionScope.CurrentUser);
                return Convert.ToBase64String(encrypted);
            }
            catch (Exception ex)
            {
                throw new CryptographicException($"Lỗi mã hóa dữ liệu bảo mật DPAPI: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Giải mã an toàn khóa API với kiểm tra trạng thái tường minh.
        /// Trả về false và thông báo lỗi rõ ràng nếu giải mã thất bại (vd do đổi user Windows hoặc file hỏng).
        /// </summary>
        public static bool TryUnprotect(string cipherText, out string plainText, out string? errorMessage)
        {
            plainText = string.Empty;
            errorMessage = null;

            if (string.IsNullOrEmpty(cipherText))
            {
                return true;
            }

            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                errorMessage = "Bảo mật DPAPI chỉ được hỗ trợ trên hệ điều hành Windows.";
                return false;
            }

            try
            {
                byte[] cipherBytes = Convert.FromBase64String(cipherText);
                byte[] plainBytes = ProtectedData.Unprotect(cipherBytes, Entropy, DataProtectionScope.CurrentUser);
                plainText = Encoding.UTF8.GetString(plainBytes);
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = $"Không thể giải mã khóa API đã lưu ({ex.GetType().Name}). Khóa có thể được lưu bởi tài khoản Windows khác hoặc tệp cấu hình đã bị thay đổi.";
                return false;
            }
        }

        /// <summary>
        /// Giải mã dữ liệu và trả về chuỗi văn bản gốc nếu thành công.
        /// </summary>
        public static string Unprotect(string cipherText)
        {
            if (TryUnprotect(cipherText, out string plainText, out _))
            {
                return plainText;
            }
            return string.Empty;
        }

        /// <summary>
        /// Làm sạch các khóa nhạy cảm khỏi thông báo lỗi hoặc log để chống rò rỉ.
        /// </summary>
        public static string SanitizeSecret(string message, string? apiKey)
        {
            if (string.IsNullOrEmpty(message)) return string.Empty;

            // Loại bỏ chuỗi Bearer token dài nếu có trước
            message = Regex.Replace(
                message,
                @"Bearer\s+[^\s""]{6,}",
                "Bearer [REDACTED_TOKEN]",
                RegexOptions.IgnoreCase);

            if (!string.IsNullOrEmpty(apiKey) && apiKey.Length >= 6)
            {
                message = message.Replace(apiKey, "[REDACTED_API_KEY]");
            }

            return message;
        }

        public static AppSettings LoadSettings()
        {
            var path = GetConfigFilePath();
            if (!File.Exists(path))
            {
                return new AppSettings();
            }

            try
            {
                var json = File.ReadAllText(path, Encoding.UTF8);
                var settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();

                // Kiểm tra và nâng cấp phiên bản cấu hình nếu cần trong tương lai
                if (settings.ConfigVersion < 1)
                {
                    settings.ConfigVersion = 1;
                }

                if (!string.IsNullOrEmpty(settings.EncryptedApiKey))
                {
                    if (TryUnprotect(settings.EncryptedApiKey, out string apiKey, out string? _))
                    {
                        settings.ApiKey = apiKey;
                        settings.DecryptionFailed = false;
                    }
                    else
                    {
                        settings.ApiKey = string.Empty;
                        settings.DecryptionFailed = true;
                    }
                }

                return settings;
            }
            catch
            {
                return new AppSettings();
            }
        }

        public static void SaveSettings(AppSettings settings)
        {
            if (settings == null) return;

            settings.ConfigVersion = 1;

            if (!string.IsNullOrEmpty(settings.ApiKey))
            {
                settings.EncryptedApiKey = Protect(settings.ApiKey);
                settings.DecryptionFailed = false;
            }
            else if (!settings.DecryptionFailed)
            {
                // Chỉ xóa ciphertext khi người dùng chủ động xóa hoặc chưa từng có lỗi giải mã
                settings.EncryptedApiKey = string.Empty;
            }

            var path = GetConfigFilePath();
            var options = new JsonSerializerOptions { WriteIndented = true };
            var json = JsonSerializer.Serialize(settings, options);
            WriteFileAtomic(path, json, Encoding.UTF8);
        }
    }
}
