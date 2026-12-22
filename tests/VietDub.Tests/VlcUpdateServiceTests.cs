using System;
using System.IO;
using System.Threading.Tasks;
using VietDub.Core.Services;
using Xunit;

namespace VietDub.Tests
{
    public class VlcUpdateServiceTests
    {
        [Fact]
        public void DetectCurrentVlcVersion_ExplicitVersion_ReturnsSame()
        {
            var version = VlcUpdateService.DetectCurrentVlcVersion("3.0.24");
            Assert.Equal("3.0.24", version);
        }

        [Fact]
        public void DetectCurrentVlcVersion_NullOrEmpty_ReturnsFallback()
        {
            var version = VlcUpdateService.DetectCurrentVlcVersion(null);
            Assert.False(string.IsNullOrWhiteSpace(version));
            Assert.Contains(".", version);
        }

        [Fact]
        public async Task CheckForUpdatesAsync_WhenCurrentIsLatest_ReportsNoUpdate()
        {
            var service = new VlcUpdateService();
            // 3.0.24 là bản hiện tại trên NuGet
            var info = await service.CheckForUpdatesAsync("3.0.24");

            Assert.NotNull(info);
            Assert.Equal("3.0.24", info.CurrentVersion);
            // Nếu có kết nối internet thì LatestVersion sẽ không rỗng
            if (!string.IsNullOrEmpty(info.LatestVersion) && info.LatestVersion == "3.0.24")
            {
                Assert.False(info.HasUpdate);
            }
        }

        [Fact]
        public async Task CheckForUpdatesAsync_WhenCurrentIsOld_ReportsUpdateAvailable()
        {
            var service = new VlcUpdateService();
            // Giả lập phiên bản cũ 3.0.0
            var info = await service.CheckForUpdatesAsync("3.0.0");

            Assert.NotNull(info);
            Assert.Equal("3.0.0", info.CurrentVersion);
            if (!string.IsNullOrEmpty(info.LatestVersion) && info.LatestVersion != "3.0.0")
            {
                Assert.True(info.HasUpdate);
                Assert.Contains("Đã có phiên bản VLC mới", info.StatusMessage);
            }
        }

        [Fact]
        public void ApplyPendingUpdateIfAny_CopiesFilesAndRemovesPendingFolder()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vietdub_test_{Guid.NewGuid():N}");
            string pendingDir = Path.Combine(tempDir, "libvlc_pending_update");
            string targetDir = Path.Combine(tempDir, "libvlc", "win-x64");

            try
            {
                Directory.CreateDirectory(pendingDir);
                string testFile = Path.Combine(pendingDir, "test_vlc.dll");
                File.WriteAllText(testFile, "mock vlc content");

                Assert.True(VlcUpdateService.HasPendingUpdate(tempDir));

                VlcUpdateService.ApplyPendingUpdateIfAny(tempDir);

                Assert.False(Directory.Exists(pendingDir));
                Assert.True(File.Exists(Path.Combine(targetDir, "test_vlc.dll")));
                Assert.Equal("mock vlc content", File.ReadAllText(Path.Combine(targetDir, "test_vlc.dll")));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, true);
                }
            }
        }

        [Fact]
        public void TryParseVlcVersion_IgnoresPreReleases_AndComparesSemVer()
        {
            // Pre-release versions phải bị bỏ qua
            Assert.False(VlcUpdateService.TryParseVlcVersion("3.0.0-alpha", out _));
            Assert.False(VlcUpdateService.TryParseVlcVersion("3.0.25-rc1", out _));

            // Stable versions phải parse thành công
            Assert.True(VlcUpdateService.TryParseVlcVersion("3.0.24", out var ver24));
            Assert.True(VlcUpdateService.TryParseVlcVersion("3.0.0", out var ver0));
            Assert.True(VlcUpdateService.TryParseVlcVersion("v3.0.23.1", out var ver23));

            Assert.True(ver24 > ver0);
            Assert.True(ver24 > ver23);
        }

        [Fact]
        public void IsValidPe64_ValidatesHeadersProperly()
        {
            string tempFile = Path.Combine(Path.GetTempPath(), $"test_pe_{Guid.NewGuid():N}.dll");
            try
            {
                // File rỗng / giả mạo -> false
                File.WriteAllText(tempFile, "NOT_A_PE_FILE");
                Assert.False(VlcUpdateService.IsValidPe64(tempFile));

                // Tạo tệp PE x64 hợp lệ nhân tạo
                using (var fs = new FileStream(tempFile, FileMode.Create, FileAccess.Write))
                using (var bw = new BinaryWriter(fs))
                {
                    // DOS Header (64 bytes)
                    bw.Write((ushort)0x5A4D); // "MZ"
                    byte[] paddingDos = new byte[58];
                    bw.Write(paddingDos);
                    bw.Write((int)64); // e_lfanew = 64

                    // PE Header at offset 64
                    bw.Write((uint)0x00004550); // "PE\0\0"
                    bw.Write((ushort)0x8664);    // Machine = IMAGE_FILE_MACHINE_AMD64 (x64)
                    byte[] paddingPe = new byte[100];
                    bw.Write(paddingPe);
                }

                Assert.True(VlcUpdateService.IsValidPe64(tempFile));
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }

        [Fact]
        public void ApplyPendingUpdateIfAny_CreatesBackup_AndRollbackRestoresPrevious()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"vietdub_rollback_test_{Guid.NewGuid():N}");
            string targetDir = Path.Combine(tempDir, "libvlc", "win-x64");
            string pendingDir = Path.Combine(tempDir, "libvlc_pending_update");
            string backupDir = Path.Combine(tempDir, "libvlc_backup", "win-x64");

            try
            {
                // Giả lập phiên bản hiện tại v1
                Directory.CreateDirectory(targetDir);
                File.WriteAllText(Path.Combine(targetDir, "libvlc.dll"), "ORIGINAL_V1");

                // Giả lập pending update v2
                Directory.CreateDirectory(pendingDir);
                File.WriteAllText(Path.Combine(pendingDir, "libvlc.dll"), "NEW_V2");

                // Áp dụng pending update
                VlcUpdateService.ApplyPendingUpdateIfAny(tempDir);

                // Thư mục target phải có nội dung mới
                Assert.Equal("NEW_V2", File.ReadAllText(Path.Combine(targetDir, "libvlc.dll")));
                // Thư mục backup phải chứa nội dung cũ
                Assert.True(Directory.Exists(backupDir));
                Assert.Equal("ORIGINAL_V1", File.ReadAllText(Path.Combine(backupDir, "libvlc.dll")));

                // Thử nghiệm khôi phục Rollback
                bool rolledBack = VlcUpdateService.RollbackFromBackup(tempDir);
                Assert.True(rolledBack);
                // Sau rollback, targetDir phải quay về V1
                Assert.Equal("ORIGINAL_V1", File.ReadAllText(Path.Combine(targetDir, "libvlc.dll")));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }
    }
}
