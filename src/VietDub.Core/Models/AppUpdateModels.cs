using System;

namespace VietDub.Core.Models
{
    /// <summary>
    /// Manifest phát hành phiên bản mới có mã băm SHA-256 và chữ ký kiểm chứng tính toàn vẹn.
    /// </summary>
    public class UpdateManifest
    {
        public string Version { get; set; } = "1.0.0";
        public DateTime ReleaseDate { get; set; } = DateTime.UtcNow;
        public string ReleaseNotes { get; set; } = string.Empty;
        public string DownloadUrl { get; set; } = string.Empty;
        public string Sha256Checksum { get; set; } = string.Empty;
        public string DigitalSignature { get; set; } = string.Empty;
        public string MinSupportedVersion { get; set; } = "1.0.0";
        public bool IsMandatory { get; set; } = false;
    }

    public class UpdateCheckResult
    {
        public bool HasUpdate { get; set; }
        public string CurrentVersion { get; set; } = string.Empty;
        public string LatestVersion { get; set; } = string.Empty;
        public UpdateManifest? Manifest { get; set; }
        public string StatusMessage { get; set; } = string.Empty;
    }
}
