using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VietDub.Core.Services
{
    public class VlcUpdateInfo
    {
        public bool HasUpdate { get; set; }
        public string CurrentVersion { get; set; } = string.Empty;
        public string LatestVersion { get; set; } = string.Empty;
        public string StatusMessage { get; set; } = string.Empty;
        public long DownloadSizeBytes { get; set; }
        public string FormattedDownloadSize { get; set; } = string.Empty;
        public string ReleaseNotes { get; set; } = string.Empty;
        public string ExpectedSha512 { get; set; } = string.Empty;
    }

    public class VlcUpdateService
    {
        private static readonly HttpClient HttpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(60)
        };

        // Pin chính xác Package ID chính thức từ VideoLAN trên kho NuGet qua giao thức HTTPS
        public const string PackageId = "VideoLAN.LibVLC.Windows";
        private const string PackageRegistrationUrl = "https://api.nuget.org/v3/registration5-semver1/videolan.libvlc.windows/index.json";
        private const string PackageIndexUrl = "https://api.nuget.org/v3-flatcontainer/videolan.libvlc.windows/index.json";
        private const string PackageDownloadUrlFormat = "https://api.nuget.org/v3-flatcontainer/videolan.libvlc.windows/{0}/videolan.libvlc.windows.{0}.nupkg";
        private const string PackageSha512UrlFormat = "https://api.nuget.org/v3-flatcontainer/videolan.libvlc.windows/{0}/videolan.libvlc.windows.{0}.nupkg.sha512";

        public static bool IsTrustedNuGetUri(string? rawUrl)
        {
            if (string.IsNullOrWhiteSpace(rawUrl)) return false;
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)) return false;
            if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            return uri.Host.Equals("api.nuget.org", StringComparison.OrdinalIgnoreCase) ||
                   uri.Host.EndsWith(".nuget.org", StringComparison.OrdinalIgnoreCase);
        }

        public static string DetectCurrentVlcVersion(string? explicitVersion = null)
        {
            if (!string.IsNullOrEmpty(explicitVersion))
                return explicitVersion;

            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string dllPath = Path.Combine(baseDir, "libvlc", "win-x64", "libvlc.dll");
                if (File.Exists(dllPath))
                {
                    var fvi = FileVersionInfo.GetVersionInfo(dllPath);
                    if (!string.IsNullOrEmpty(fvi.ProductVersion))
                    {
                        var parts = fvi.ProductVersion.Split('.');
                        if (parts.Length >= 3)
                        {
                            return $"{parts[0]}.{parts[1]}.{parts[2]}";
                        }
                        return fvi.ProductVersion;
                    }
                }
            }
            catch
            {
                // Fallback
            }

            return "3.0.24";
        }

        /// <summary>
        /// Phân tích phiên bản theo chuẩn Semantic Versioning (loại bỏ tiền tố v, pre-release như alpha/beta/rc).
        /// </summary>
        public static bool TryParseVlcVersion(string versionStr, out Version version)
        {
            version = new Version(0, 0, 0);
            if (string.IsNullOrWhiteSpace(versionStr)) return false;

            string cleaned = versionStr.Trim().TrimStart('v', 'V');

            // Bỏ qua các bản thử nghiệm không ổn định (pre-release)
            if (cleaned.Contains('-') || cleaned.Contains('+'))
            {
                return false;
            }

            var parts = cleaned.Split('.');
            if (parts.Length < 2) return false;

            int major = int.TryParse(parts[0], out int maj) ? maj : 0;
            int minor = int.TryParse(parts[1], out int min) ? min : 0;
            int build = parts.Length > 2 && int.TryParse(parts[2], out int bld) ? bld : 0;
            int revision = parts.Length > 3 && int.TryParse(parts[3], out int rev) ? rev : 0;

            version = new Version(major, minor, build, revision);
            return true;
        }

        public async Task<VlcUpdateInfo> CheckForUpdatesAsync(string currentVersion, CancellationToken cancellationToken = default)
        {
            var info = new VlcUpdateInfo
            {
                CurrentVersion = currentVersion
            };

            try
            {
                // Đảm bảo chỉ kết nối qua HTTPS
                if (!PackageRegistrationUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    throw new SecurityException("Địa chỉ kiểm tra cập nhật phải sử dụng HTTPS.");
                }

                // 1. Thử lấy siêu dữ liệu chi tiết từ Registration Endpoint
                string latestStable = string.Empty;
                string catalogUrl = string.Empty;

                try
                {
                    var regJson = await HttpClient.GetStringAsync(PackageRegistrationUrl, cancellationToken);
                    using var regDoc = JsonDocument.Parse(regJson);

                    if (regDoc.RootElement.TryGetProperty("items", out var pages) && pages.ValueKind == JsonValueKind.Array)
                    {
                        var candidateVersions = new List<(Version Ver, string VerStr, string CatUrl)>();

                        foreach (var page in pages.EnumerateArray())
                        {
                            if (page.TryGetProperty("items", out var pageItems) && pageItems.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var pkg in pageItems.EnumerateArray())
                                {
                                    if (pkg.TryGetProperty("catalogEntry", out var entry))
                                    {
                                        string verStr = entry.TryGetProperty("version", out var vProp) ? vProp.GetString() ?? "" : "";
                                        string catId = entry.TryGetProperty("@id", out var idProp) ? idProp.GetString() ?? "" : "";

                                        // Chỉ chọn phiên bản stable và tương thích với nhánh LibVLC 3.x (LibVLCSharp 3.x)
                                        if (TryParseVlcVersion(verStr, out var parsedVer) && parsedVer.Major == 3)
                                        {
                                            candidateVersions.Add((parsedVer, verStr, catId));
                                        }
                                    }
                                }
                            }
                        }

                        if (candidateVersions.Count > 0)
                        {
                            var best = candidateVersions.OrderByDescending(c => c.Ver).First();
                            latestStable = best.VerStr;
                            catalogUrl = best.CatUrl;
                        }
                    }
                }
                catch
                {
                    // Fallback sang FlatContainer nếu Registration endpoint bận
                }

                // 2. Nếu chưa tìm được qua Registration, dùng FlatContainer index làm phương án dự phòng
                if (string.IsNullOrEmpty(latestStable))
                {
                    var response = await HttpClient.GetStringAsync(PackageIndexUrl, cancellationToken);
                    using var doc = JsonDocument.Parse(response);
                    if (doc.RootElement.TryGetProperty("versions", out var versionsElem) && versionsElem.ValueKind == JsonValueKind.Array)
                    {
                        var stableVersions = new List<(Version Ver, string VerStr)>();
                        foreach (var v in versionsElem.EnumerateArray())
                        {
                            string verStr = v.GetString() ?? string.Empty;
                            if (TryParseVlcVersion(verStr, out var parsed) && parsed.Major == 3)
                            {
                                stableVersions.Add((parsed, verStr));
                            }
                        }

                        if (stableVersions.Count > 0)
                        {
                            latestStable = stableVersions.OrderByDescending(s => s.Ver).First().VerStr;
                        }
                    }
                }

                info.LatestVersion = latestStable;

                // 3. Nếu có catalog URL thuộc tên miền NuGet tin cậy, tải thêm dung lượng và mã hash SHA-512
                if (IsTrustedNuGetUri(catalogUrl))
                {
                    try
                    {
                        var catJson = await HttpClient.GetStringAsync(catalogUrl, cancellationToken);
                        using var catDoc = JsonDocument.Parse(catJson);

                        if (catDoc.RootElement.TryGetProperty("packageSize", out var sizeProp) && sizeProp.TryGetInt64(out long size))
                        {
                            info.DownloadSizeBytes = size;
                            info.FormattedDownloadSize = $"{size / (1024.0 * 1024.0):F1} MB";
                        }

                        if (catDoc.RootElement.TryGetProperty("packageHash", out var hashProp))
                        {
                            info.ExpectedSha512 = hashProp.GetString() ?? string.Empty;
                        }

                        if (catDoc.RootElement.TryGetProperty("releaseNotes", out var notesProp))
                        {
                            info.ReleaseNotes = notesProp.GetString() ?? string.Empty;
                        }
                    }
                    catch (Exception ex)
                    {
                        SafeDiagnosticLogger.Debug("Lỗi đọc metadata catalog nupkg", ex);
                    }
                }

                // Nếu rơi sang FlatContainer fallback chưa có hash, tải tệp .nupkg.sha512 chính thức từ api.nuget.org
                if (string.IsNullOrWhiteSpace(info.ExpectedSha512) && !string.IsNullOrWhiteSpace(latestStable))
                {
                    try
                    {
                        string shaUrl = string.Format(PackageSha512UrlFormat, latestStable);
                        info.ExpectedSha512 = (await HttpClient.GetStringAsync(shaUrl, cancellationToken)).Trim();
                    }
                    catch (Exception ex)
                    {
                        SafeDiagnosticLogger.Debug("Lỗi tải tệp .nupkg.sha512 từ FlatContainer", ex);
                    }
                }

                if (string.IsNullOrEmpty(info.FormattedDownloadSize))
                {
                    info.FormattedDownloadSize = "~138 MB";
                }

                if (string.IsNullOrEmpty(info.ReleaseNotes))
                {
                    info.ReleaseNotes = "https://code.videolan.org/videolan/vlc/blob/master/NEWS";
                }

                // 4. So sánh semantic version
                bool hasCurrent = TryParseVlcVersion(currentVersion, out var curVer);
                bool hasLatest = TryParseVlcVersion(latestStable, out var latVer);

                if (hasCurrent && hasLatest && latVer > curVer)
                {
                    info.HasUpdate = true;
                    info.StatusMessage = $"Đã có phiên bản VLC mới: v{latestStable} (Phiên bản hiện tại: v{currentVersion})";
                }
                else
                {
                    info.HasUpdate = false;
                    info.StatusMessage = $"Bạn đang sử dụng phiên bản VLC mới nhất (v{currentVersion}).";
                }
            }
            catch (Exception ex)
            {
                info.HasUpdate = false;
                info.StatusMessage = $"Không thể kết nối đến máy chủ VideoLAN để kiểm tra bản cập nhật: {ex.Message}";
            }

            return info;
        }

        public async Task<bool> DownloadAndExtractUpdateAsync(
            string latestVersion,
            string targetLibVlcDir,
            IProgress<double>? progress = null,
            string? expectedSha512 = null,
            CancellationToken cancellationToken = default)
        {
            if (!TryParseVlcVersion(latestVersion, out var parsedVersion) || parsedVersion.Major != 3)
            {
                throw new ArgumentException($"Phiên bản '{latestVersion}' không hợp lệ hoặc không tương thích với LibVLC 3.x.");
            }

            string downloadUrl = string.Format(PackageDownloadUrlFormat, latestVersion);
            if (!downloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                throw new SecurityException("Gói cập nhật phải được tải qua kết nối bảo mật HTTPS.");
            }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string stagingDir = Path.Combine(baseDir, "libvlc_staging");
            string pendingDir = Path.Combine(baseDir, "libvlc_pending_update");
            string tempNupkgPath = Path.Combine(Path.GetTempPath(), $"videolan_{latestVersion}_{Guid.NewGuid():N}.nupkg");

            try
            {
                // 1. Tải gói .nupkg qua HTTPS có báo cáo tiến trình
                using (var response = await HttpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
                {
                    response.EnsureSuccessStatusCode();
                    long totalBytes = response.Content.Headers.ContentLength ?? -1L;

                    using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken);
                    using var fileStream = new FileStream(tempNupkgPath, FileMode.Create, FileAccess.Write, FileShare.None);

                    byte[] buffer = new byte[81920];
                    long totalRead = 0;
                    int read;

                    while ((read = await contentStream.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        totalRead += read;
                        if (totalBytes > 0 && progress != null)
                        {
                            progress.Report((double)totalRead / totalBytes * 100.0);
                        }
                    }
                }

                // 2. BẮT BUỘC xác minh tính toàn vẹn SHA-512 (SEC-10: không bao giờ bỏ qua khi expectedSha512 rỗng)
                string resolvedSha512 = (expectedSha512 ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(resolvedSha512))
                {
                    string shaUrl = string.Format(PackageSha512UrlFormat, latestVersion);
                    if (!IsTrustedNuGetUri(shaUrl))
                    {
                        throw new SecurityException("Địa chỉ xác thực SHA-512 không thuộc máy chủ NuGet tin cậy.");
                    }
                    resolvedSha512 = (await HttpClient.GetStringAsync(shaUrl, cancellationToken)).Trim();
                }

                if (string.IsNullOrEmpty(resolvedSha512))
                {
                    throw new SecurityException("Thiếu mã băm SHA-512 chính thức từ NuGet. Đã từ chối giải nén để đảm bảo an toàn!");
                }

                using (var sha512 = SHA512.Create())
                using (var fs = File.OpenRead(tempNupkgPath))
                {
                    byte[] hashBytes = await sha512.ComputeHashAsync(fs, cancellationToken);
                    string computedHash = Convert.ToBase64String(hashBytes);

                    if (!string.Equals(computedHash, resolvedSha512, StringComparison.Ordinal))
                    {
                        throw new SecurityException("Mã băm SHA-512 của gói tải về không khớp với chữ ký chính thức từ VideoLAN/NuGet. Tệp có thể đã bị can thiệp!");
                    }
                }

                // 3. Giải nén vào thư mục Staging với cơ chế CHỐNG ZIP SLIP triệt để (bao gồm dấu phân cách thư mục cuối)
                if (Directory.Exists(stagingDir))
                {
                    Directory.Delete(stagingDir, true);
                }
                Directory.CreateDirectory(stagingDir);

                string fullStagingDir = NormalizeTrailingSeparator(Path.GetFullPath(stagingDir));

                using (var archive = ZipFile.OpenRead(tempNupkgPath))
                {
                    foreach (var entry in archive.Entries)
                    {
                        // Kiểm tra Zip Slip: Đường dẫn đích tuyệt đối không được thoát khỏi thư mục staging (chặn cả sibling-prefix ..\libvlc_staging_evil)
                        if (!IsSafeArchiveDestination(fullStagingDir, entry.FullName, out string destinationPath))
                        {
                            throw new SecurityException($"Phát hiện đường dẫn Zip Slip độc hại trong tệp nupkg: {entry.FullName}");
                        }

                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            Directory.CreateDirectory(destinationPath);
                        }
                        else
                        {
                            string? entryDir = Path.GetDirectoryName(destinationPath);
                            if (!string.IsNullOrEmpty(entryDir) && !Directory.Exists(entryDir))
                            {
                                Directory.CreateDirectory(entryDir);
                            }
                            entry.ExtractToFile(destinationPath, overwrite: true);
                        }
                    }
                }

                // 4. Tìm và kiểm tra thư mục nhị phân x64 hợp lệ trong gói nupkg
                string sourceBinDir = Path.Combine(stagingDir, "build", "x64");
                if (!Directory.Exists(sourceBinDir))
                {
                    sourceBinDir = Path.Combine(stagingDir, "build", "win-x64");
                }

                if (!Directory.Exists(sourceBinDir))
                {
                    throw new DirectoryNotFoundException("Không tìm thấy thư mục nhị phân x64 hợp lệ trong gói cập nhật VideoLAN.");
                }

                // 5. Kiểm tra cấu trúc tệp bắt buộc: libvlc.dll, libvlccore.dll và thư mục plugins
                string libvlcDll = Path.Combine(sourceBinDir, "libvlc.dll");
                string libvlccoreDll = Path.Combine(sourceBinDir, "libvlccore.dll");
                string pluginsDir = Path.Combine(sourceBinDir, "plugins");

                if (!File.Exists(libvlcDll) || !File.Exists(libvlccoreDll))
                {
                    throw new FileNotFoundException("Gói cập nhật thiếu libvlc.dll hoặc libvlccore.dll.");
                }

                if (!Directory.Exists(pluginsDir) || Directory.GetFiles(pluginsDir, "*.dll", SearchOption.AllDirectories).Length == 0)
                {
                    throw new DirectoryNotFoundException("Gói cập nhật thiếu thư mục plugins hoặc không chứa plugin VLC nào.");
                }

                // 6. Kiểm tra kiến trúc nhị phân PE x64 (IMAGE_FILE_MACHINE_AMD64 = 0x8664)
                if (!IsValidPe64(libvlcDll) || !IsValidPe64(libvlccoreDll))
                {
                    throw new SecurityException("Tệp nhị phân trong gói cập nhật không phải định dạng PE x64 hợp lệ!");
                }

                // 7. Chuyển vào thư mục chờ cập nhật (libvlc_pending_update) an toàn
                if (Directory.Exists(pendingDir))
                {
                    Directory.Delete(pendingDir, true);
                }
                Directory.CreateDirectory(pendingDir);

                CopyDirectory(sourceBinDir, pendingDir);

                // Ghi tệp thông tin phiên bản chờ cập nhật
                var manifest = new
                {
                    TargetVersion = latestVersion,
                    PreparedAt = DateTime.Now,
                    PackageId = PackageId
                };
                File.WriteAllText(Path.Combine(pendingDir, "update_manifest.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

                return true;
            }
            finally
            {
                // Dọn dẹp tệp tạm và staging
                try
                {
                    if (File.Exists(tempNupkgPath)) File.Delete(tempNupkgPath);
                    if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true);
                }
                catch (Exception ex)
                {
                    SafeDiagnosticLogger.Debug($"Lỗi dọn tệp tạm nupkg hoặc staging: {stagingDir}", ex);
                }
            }
        }

        /// <summary>
        /// Kiểm tra tính hợp lệ của tệp PE 64-bit (x64 AMD64).
        /// </summary>
        public static bool IsValidPe64(string dllPath)
        {
            if (!File.Exists(dllPath)) return false;

            try
            {
                using var fs = new FileStream(dllPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var reader = new BinaryReader(fs);

                if (fs.Length < 64) return false;

                // DOS Header magic "MZ"
                ushort mz = reader.ReadUInt16();
                if (mz != 0x5A4D) return false;

                // e_lfanew offset at 0x3C
                fs.Seek(0x3C, SeekOrigin.Begin);
                int peOffset = reader.ReadInt32();

                if (peOffset <= 0 || peOffset + 24 > fs.Length) return false;

                fs.Seek(peOffset, SeekOrigin.Begin);
                // PE signature "PE\0\0" = 0x00004550
                uint peSig = reader.ReadUInt32();
                if (peSig != 0x00004550) return false;

                // Machine type: 0x8664 là IMAGE_FILE_MACHINE_AMD64 (x64)
                ushort machine = reader.ReadUInt16();
                return machine == 0x8664;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Áp dụng bản cập nhật VLC đang chờ khi khởi động ứng dụng (trước khi LibVLC load DLL vào RAM).
        /// Có cơ chế tự động Backup phiên bản cũ và Rollback an toàn nếu xảy ra lỗi.
        /// </summary>
        public static void ApplyPendingUpdateIfAny(string baseDir)
        {
            string pendingDir = Path.Combine(baseDir, "libvlc_pending_update");
            if (!Directory.Exists(pendingDir)) return;

            string targetDir = Path.Combine(baseDir, "libvlc", "win-x64");
            string backupDir = Path.Combine(baseDir, "libvlc_backup", "win-x64");

            try
            {
                // 1. Sao lưu phiên bản hiện tại trước khi thay thế (Backup)
                if (Directory.Exists(targetDir))
                {
                    if (Directory.Exists(backupDir))
                    {
                        Directory.Delete(backupDir, true);
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(backupDir)!);
                    CopyDirectory(targetDir, backupDir);
                }

                // 2. Chép đè bản cập nhật mới vào thư mục target
                if (!Directory.Exists(targetDir))
                {
                    Directory.CreateDirectory(targetDir);
                }

                CopyDirectory(pendingDir, targetDir);

                // 3. Xác minh tính toàn vẹn sau khi chép
                string manifestFile = Path.Combine(pendingDir, "update_manifest.json");
                bool isRealVlcUpdate = File.Exists(manifestFile);

                if (isRealVlcUpdate)
                {
                    string targetLibvlcDll = Path.Combine(targetDir, "libvlc.dll");
                    string targetLibvlccoreDll = Path.Combine(targetDir, "libvlccore.dll");

                    if (!File.Exists(targetLibvlcDll) || !File.Exists(targetLibvlccoreDll))
                    {
                        throw new IOException("Xác minh thất bại: Thiếu DLL chính của LibVLC sau khi cập nhật.");
                    }
                }

                // Cập nhật thành công: xóa thư mục chờ
                Directory.Delete(pendingDir, true);
            }
            catch
            {
                // Gặp sự cố trong lúc copy: Tự động khôi phục (Rollback) từ bản backup
                try
                {
                    if (Directory.Exists(backupDir))
                    {
                        if (Directory.Exists(targetDir))
                        {
                            Directory.Delete(targetDir, true);
                        }
                        CopyDirectory(backupDir, targetDir);
                    }
                }
                catch (Exception ex)
                {
                    SafeDiagnosticLogger.Error("Lỗi khôi phục backup khi áp dụng bản update VLC thất bại", ex);
                }

                try
                {
                    if (Directory.Exists(pendingDir))
                    {
                        Directory.Delete(pendingDir, true);
                    }
                }
                catch (Exception ex)
                {
                    SafeDiagnosticLogger.Debug($"Lỗi dọn thư mục pendingDir: {pendingDir}", ex);
                }
            }
        }

        /// <summary>
        /// Khôi phục (Rollback) lại phiên bản LibVLC cũ từ thư mục backup nếu engine mới gặp lỗi khởi tạo native.
        /// </summary>
        public static bool RollbackFromBackup(string baseDir)
        {
            string targetDir = Path.Combine(baseDir, "libvlc", "win-x64");
            string backupDir = Path.Combine(baseDir, "libvlc_backup", "win-x64");

            try
            {
                if (Directory.Exists(backupDir) && Directory.GetFiles(backupDir).Length > 0)
                {
                    if (Directory.Exists(targetDir))
                    {
                        Directory.Delete(targetDir, true);
                    }
                    Directory.CreateDirectory(targetDir);
                    CopyDirectory(backupDir, targetDir);
                    return true;
                }
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Error("Lỗi RollbackFromBackup", ex);
            }

            return false;
        }

        public static bool HasPendingUpdate(string baseDir)
        {
            string pendingDir = Path.Combine(baseDir, "libvlc_pending_update");
            return Directory.Exists(pendingDir) && Directory.GetFiles(pendingDir).Length > 0;
        }

        public static string NormalizeTrailingSeparator(string fullDirPath)
        {
            if (!fullDirPath.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) &&
                !fullDirPath.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal))
            {
                return fullDirPath + Path.DirectorySeparatorChar;
            }
            return fullDirPath;
        }

        public static bool IsSafeArchiveDestination(string rootDirPath, string entryFullName, out string destinationPath)
        {
            string normalizedRoot = NormalizeTrailingSeparator(Path.GetFullPath(rootDirPath));
            destinationPath = Path.GetFullPath(Path.Combine(normalizedRoot, entryFullName));
            return destinationPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
        }

        private static void CopyDirectory(string sourceDir, string destinationDir)
        {
            var dir = new DirectoryInfo(sourceDir);
            if (!dir.Exists) throw new DirectoryNotFoundException($"Thư mục nguồn không tồn tại: {sourceDir}");

            Directory.CreateDirectory(destinationDir);

            foreach (var file in dir.GetFiles())
            {
                string targetFilePath = Path.Combine(destinationDir, file.Name);
                file.CopyTo(targetFilePath, true);
            }

            foreach (var subDir in dir.GetDirectories())
            {
                string newDestinationDir = Path.Combine(destinationDir, subDir.Name);
                CopyDirectory(subDir.FullName, newDestinationDir);
            }
        }
    }
}
