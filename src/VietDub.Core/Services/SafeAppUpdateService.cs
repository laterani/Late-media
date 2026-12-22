using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Common;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    /// <summary>
    /// Dịch vụ cập nhật ứng dụng tự động an toàn (Safe App Update Service):
    /// - Kiểm tra Version Manifest từ kho lưu trữ chính chủ có kiểm chứng mã băm SHA-256 và chữ ký số bất đối xứng RSA-SHA256.
    /// - Hiển thị Release Notes rõ ràng cho người dùng trước khi cập nhật.
    /// - Tải bản cập nhật về thư mục trung gian (Staging Directory) và xác thực chữ ký + mã băm trước khi giải nén.
    /// - Chống ghi đè DLL khi ứng dụng đang chạy: Chuẩn bị tệp trong thư mục chờ và áp dụng an toàn khi khởi động lại.
    /// - Tự động sao lưu đệ quy toàn bộ phiên bản cũ (Rollback Backup) để khôi phục ngay lập tức nếu bản mới gặp sự cố.
    /// </summary>
    public class SafeAppUpdateService
    {
        private readonly HttpClient _httpClient;
        private readonly string _publicKeySpkiBase64;

        public SafeAppUpdateService(HttpClient? httpClient = null, string? publicKeySpkiBase64 = null)
        {
            _httpClient = httpClient ?? new HttpClient();
            _publicKeySpkiBase64 = string.IsNullOrWhiteSpace(publicKeySpkiBase64)
                ? AppConstants.UpdateSigningPublicKeySpkiBase64
                : publicKeySpkiBase64.Trim();
        }

        public static bool IsAllowedUpdateUri(Uri? uri, bool requireOwnerPath = false)
        {
            if (uri == null || !uri.IsAbsoluteUri) return false;
            if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;

            string host = uri.Host;
            bool hostAllowed = AppConstants.AllowedUpdateHosts.Any(h =>
                host.Equals(h, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));

            if (!hostAllowed) return false;

            if (requireOwnerPath &&
                (host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
                 host.Equals("github.com", StringComparison.OrdinalIgnoreCase)))
            {
                return uri.AbsolutePath.StartsWith("/laterani/", StringComparison.OrdinalIgnoreCase);
            }

            return true;
        }

        public static string BuildCanonicalSigningPayload(UpdateManifest manifest)
        {
            string ver = (manifest.Version ?? string.Empty).Trim();
            string url = (manifest.DownloadUrl ?? string.Empty).Trim();
            string sha = (manifest.Sha256Checksum ?? string.Empty).Trim().ToLowerInvariant();
            return $"{ver}|{url}|{sha}";
        }

        public static bool VerifyManifestSignature(UpdateManifest manifest, string publicKeySpkiBase64)
        {
            if (manifest == null ||
                string.IsNullOrWhiteSpace(manifest.DigitalSignature) ||
                string.IsNullOrWhiteSpace(publicKeySpkiBase64))
            {
                return false;
            }

            try
            {
                byte[] spkiBytes = Convert.FromBase64String(publicKeySpkiBase64.Trim());
                byte[] sigBytes = Convert.FromBase64String(manifest.DigitalSignature.Trim());
                byte[] dataBytes = Encoding.UTF8.GetBytes(BuildCanonicalSigningPayload(manifest));

                using var rsa = RSA.Create();
                rsa.ImportSubjectPublicKeyInfo(spkiBytes, out _);
                return rsa.VerifyData(dataBytes, sigBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
            catch
            {
                return false;
            }
        }

        public async Task<UpdateCheckResult> CheckForUpdatesAsync(string currentVersion, string manifestUrl, CancellationToken ct = default)
        {
            try
            {
                if (!Uri.TryCreate(manifestUrl, UriKind.Absolute, out var manifestUri) ||
                    !manifestUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                {
                    return new UpdateCheckResult
                    {
                        HasUpdate = false,
                        CurrentVersion = currentVersion,
                        StatusMessage = "Địa chỉ kiểm tra cập nhật không hợp lệ (bắt buộc sử dụng HTTPS)."
                    };
                }

                if (!IsAllowedUpdateUri(manifestUri, requireOwnerPath: true))
                {
                    return new UpdateCheckResult
                    {
                        HasUpdate = false,
                        CurrentVersion = currentVersion,
                        StatusMessage = "Địa chỉ manifest không thuộc kho phát hành chính thức của ứng dụng (laterani)."
                    };
                }

                using var response = await _httpClient.GetAsync(manifestUri, ct);
                if (!response.IsSuccessStatusCode)
                {
                    return new UpdateCheckResult
                    {
                        HasUpdate = false,
                        CurrentVersion = currentVersion,
                        StatusMessage = $"Không thể tải thông tin cập nhật (Mã lỗi: {response.StatusCode})"
                    };
                }

                string json = await response.Content.ReadAsStringAsync(ct);
                var manifest = JsonSerializer.Deserialize<UpdateManifest>(json);
                if (manifest == null)
                {
                    return new UpdateCheckResult
                    {
                        HasUpdate = false,
                        CurrentVersion = currentVersion,
                        StatusMessage = "Tệp manifest phiên bản bị lỗi cấu trúc JSON."
                    };
                }

                if (Version.TryParse(manifest.Version, out var latestVer) &&
                    Version.TryParse(currentVersion, out var currVer))
                {
                    bool hasUpdate = latestVer > currVer;
                    if (hasUpdate && !VerifyManifestSignature(manifest, _publicKeySpkiBase64))
                    {
                        return new UpdateCheckResult
                        {
                            HasUpdate = false,
                            CurrentVersion = currentVersion,
                            LatestVersion = manifest.Version,
                            StatusMessage = "Bản cập nhật mới không có chữ ký số RSA-SHA256 hợp lệ nên đã bị từ chối."
                        };
                    }

                    return new UpdateCheckResult
                    {
                        HasUpdate = hasUpdate,
                        CurrentVersion = currentVersion,
                        LatestVersion = manifest.Version,
                        Manifest = manifest,
                        StatusMessage = hasUpdate
                            ? $"Đã có bản cập nhật mới v{manifest.Version}!"
                            : "Ứng dụng đang ở phiên bản mới nhất."
                    };
                }

                return new UpdateCheckResult
                {
                    HasUpdate = false,
                    CurrentVersion = currentVersion,
                    LatestVersion = manifest.Version,
                    Manifest = manifest,
                    StatusMessage = "Phiên bản không hợp lệ để so sánh."
                };
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult
                {
                    HasUpdate = false,
                    CurrentVersion = currentVersion,
                    StatusMessage = $"Lỗi kiểm tra cập nhật: {ex.Message}"
                };
            }
        }

        public async Task<bool> StageUpdateAsync(
            UpdateManifest manifest,
            string targetAppDir,
            IProgress<double>? progress = null,
            CancellationToken ct = default)
        {
            string stagingDir = Path.Combine(targetAppDir, "staging_update");
            string zipPath = Path.Combine(stagingDir, "update_package.zip");

            try
            {
                if (!Uri.TryCreate(manifest.DownloadUrl, UriKind.Absolute, out var downloadUri) ||
                    !downloadUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                {
                    throw new SecurityException("Địa chỉ tải bản cập nhật bắt buộc phải sử dụng giao thức HTTPS.");
                }

                if (string.IsNullOrWhiteSpace(manifest.Sha256Checksum))
                {
                    throw new SecurityException("Bản cập nhật thiếu mã băm SHA-256 kiểm chứng toàn vẹn. Đã từ chối tải để đảm bảo an toàn.");
                }

                if (!IsAllowedUpdateUri(downloadUri, requireOwnerPath: false))
                {
                    throw new SecurityException("Máy chủ tải bản cập nhật không nằm trong danh sách tên miền phát hành tin cậy.");
                }

                if (!VerifyManifestSignature(manifest, _publicKeySpkiBase64))
                {
                    throw new SecurityException("Chữ ký số RSA-SHA256 của bản cập nhật không hợp lệ hoặc bị thiếu. Đã chặn tải gói cập nhật!");
                }

                if (Directory.Exists(stagingDir))
                {
                    Directory.Delete(stagingDir, true);
                }
                Directory.CreateDirectory(stagingDir);

                // 1. Tải gói cập nhật với theo dõi tiến độ
                using (var response = await _httpClient.GetAsync(downloadUri, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    response.EnsureSuccessStatusCode();
                    long? totalBytes = response.Content.Headers.ContentLength;

                    using var contentStream = await response.Content.ReadAsStreamAsync(ct);
                    using var fileStream = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);

                    byte[] buffer = new byte[81920];
                    long totalRead = 0;
                    int read;

                    while ((read = await contentStream.ReadAsync(buffer, ct)) > 0)
                    {
                        await fileStream.WriteAsync(buffer.AsMemory(0, read), ct);
                        totalRead += read;
                        if (totalBytes.HasValue && totalBytes.Value > 0)
                        {
                            progress?.Report((double)totalRead / totalBytes.Value * 100);
                        }
                    }
                }

                // 2. Xác thực mã băm SHA-256 của tệp ZIP đã tải về
                if (!string.IsNullOrEmpty(manifest.Sha256Checksum))
                {
                    using var sha256 = SHA256.Create();
                    using var fs = File.OpenRead(zipPath);
                    byte[] hashBytes = await sha256.ComputeHashAsync(fs, ct);
                    string computedHash = BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();

                    if (!computedHash.Equals(manifest.Sha256Checksum.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException($"Mã băm SHA-256 không khớp! Dự kiến: {manifest.Sha256Checksum}, Thực tế: {computedHash}");
                    }
                }

                // 3. Giải nén vào thư mục staging_update/extracted (Chống Zip Slip)
                string extractedDir = Path.Combine(stagingDir, "extracted");
                Directory.CreateDirectory(extractedDir);

                using (var archive = ZipFile.OpenRead(zipPath))
                {
                    string fullExtractPath = Path.GetFullPath(extractedDir);
                    if (!fullExtractPath.EndsWith(Path.DirectorySeparatorChar.ToString()))
                    {
                        fullExtractPath += Path.DirectorySeparatorChar;
                    }

                    foreach (var entry in archive.Entries)
                    {
                        string destinationPath = Path.GetFullPath(Path.Combine(extractedDir, entry.FullName));
                        if (!destinationPath.StartsWith(fullExtractPath, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new SecurityException($"Phát hiện nguy cơ Zip Slip: Tệp {entry.FullName} nằm ngoài thư mục giải nén hợp lệ.");
                        }

                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(destinationPath);
                        }
                        else
                        {
                            string? entryDir = Path.GetDirectoryName(destinationPath);
                            if (!string.IsNullOrEmpty(entryDir)) Directory.CreateDirectory(entryDir);
                            entry.ExtractToFile(destinationPath, overwrite: true);
                        }
                    }
                }

                // Xóa tệp ZIP sau khi đã giải nén xong
                File.Delete(zipPath);

                // Ghi nhận manifest bản chuẩn bị áp dụng
                string manifestJson = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(Path.Combine(stagingDir, "update_manifest.json"), manifestJson, Encoding.UTF8, ct);

                return true;
            }
            catch (Exception ex)
            {
                if (Directory.Exists(stagingDir))
                {
                    try { Directory.Delete(stagingDir, true); }
                    catch (Exception delEx) { SafeDiagnosticLogger.Debug($"Lỗi dọn thư mục staging update: {stagingDir}", delEx); }
                }
                SafeDiagnosticLogger.Error("Lỗi trong quá trình staging update", ex);
                throw;
            }
        }

        public static bool HasStagedUpdate(string targetAppDir)
        {
            string stagingDir = Path.Combine(targetAppDir, "staging_update");
            string extractedDir = Path.Combine(stagingDir, "extracted");
            return Directory.Exists(extractedDir) && Directory.EnumerateFileSystemEntries(extractedDir).Any();
        }

        public static bool ApplyStagedUpdate(string targetAppDir)
        {
            string stagingDir = Path.Combine(targetAppDir, "staging_update");
            string extractedDir = Path.Combine(stagingDir, "extracted");
            string backupDir = Path.Combine(targetAppDir, "app_backup");

            if (!Directory.Exists(extractedDir)) return false;

            try
            {
                // 1. Tạo bản sao lưu phiên bản cũ (Rollback Backup)
                if (Directory.Exists(backupDir))
                {
                    Directory.Delete(backupDir, true);
                }
                Directory.CreateDirectory(backupDir);

                // Sao chép đệ quy toàn bộ tệp hiện tại (kể cả thư mục con, trừ staging_update và app_backup) sang thư mục backup (BUG-08)
                string normalizedStaging = VlcUpdateService.NormalizeTrailingSeparator(Path.GetFullPath(stagingDir));
                string normalizedBackup = VlcUpdateService.NormalizeTrailingSeparator(Path.GetFullPath(backupDir));

                foreach (var file in Directory.EnumerateFiles(targetAppDir, "*", SearchOption.AllDirectories))
                {
                    string fullFile = Path.GetFullPath(file);
                    if (fullFile.StartsWith(normalizedStaging, StringComparison.OrdinalIgnoreCase) ||
                        fullFile.StartsWith(normalizedBackup, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string rel = Path.GetRelativePath(targetAppDir, file);
                    string destBackupFile = Path.Combine(backupDir, rel);
                    string? destBackupDir = Path.GetDirectoryName(destBackupFile);
                    if (!string.IsNullOrEmpty(destBackupDir))
                    {
                        Directory.CreateDirectory(destBackupDir);
                    }
                    File.Copy(file, destBackupFile, overwrite: true);
                }

                // 2. Sao chép các tệp mới từ extracted sang thư mục ứng dụng
                foreach (var dir in Directory.EnumerateDirectories(extractedDir, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.GetRelativePath(extractedDir, dir);
                    Directory.CreateDirectory(Path.Combine(targetAppDir, rel));
                }

                foreach (var file in Directory.EnumerateFiles(extractedDir, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.GetRelativePath(extractedDir, file);
                    string destFile = Path.Combine(targetAppDir, rel);
                    File.Copy(file, destFile, overwrite: true);
                }

                // 3. Xóa thư mục staging sau khi áp dụng thành công
                Directory.Delete(stagingDir, true);
                return true;
            }
            catch
            {
                // Nếu áp dụng thất bại, khôi phục từ backup
                Rollback(targetAppDir);
                throw;
            }
        }

        public static bool Rollback(string targetAppDir)
        {
            string backupDir = Path.Combine(targetAppDir, "app_backup");
            if (!Directory.Exists(backupDir)) return false;

            try
            {
                foreach (var file in Directory.EnumerateFiles(backupDir, "*", SearchOption.AllDirectories))
                {
                    string rel = Path.GetRelativePath(backupDir, file);
                    string destFile = Path.Combine(targetAppDir, rel);
                    string? destDir = Path.GetDirectoryName(destFile);
                    if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);
                    File.Copy(file, destFile, overwrite: true);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
