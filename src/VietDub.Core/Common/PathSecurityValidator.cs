using System;
using System.IO;

namespace VietDub.Core.Common
{
    /// <summary>
    /// Tiện ích xác thực và chuẩn hóa đường dẫn an toàn (Path Security Validator):
    /// - Kiểm tra và loại bỏ các nỗ lực tấn công Directory Traversal (../).
    /// - Phát hiện ký tự cấm, null-byte injection.
    /// - Kiểm tra và bắt buộc đường dẫn phải nằm trong thư mục gốc cho phép (Allowed Parent Directory).
    /// - Xác thực an toàn mọi đường dẫn nạp từ file cấu hình, bộ nhớ cache hoặc tệp dự án JSON.
    /// </summary>
    public static class PathSecurityValidator
    {
        /// <summary>
        /// Xác thực đường dẫn và chuyển về đường dẫn tuyệt đối chuẩn hóa (Canonical Full Path).
        /// </summary>
        /// <param name="path">Đường dẫn cần kiểm tra.</param>
        /// <param name="allowedBaseDirectory">Thư mục gốc bắt buộc phải chứa đường dẫn (tùy chọn).</param>
        /// <param name="canonicalPath">Đường dẫn đầy đủ đã được chuẩn hóa.</param>
        /// <returns>True nếu đường dẫn hợp lệ và an toàn; ngược lại False.</returns>
        public static bool TryValidateAndCanonicalize(string? path, string? allowedBaseDirectory, out string canonicalPath)
        {
            canonicalPath = string.Empty;
            if (string.IsNullOrWhiteSpace(path)) return false;

            // Kiểm tra null-byte injection
            if (path.IndexOf('\0') >= 0) return false;

            try
            {
                // Kiểm tra ký tự không hợp lệ cho đường dẫn Windows
                char[] invalidChars = Path.GetInvalidPathChars();
                if (path.IndexOfAny(invalidChars) >= 0) return false;

                // Chuẩn hóa về đường dẫn tuyệt đối đầy đủ
                string fullPath = Path.GetFullPath(path);

                if (!string.IsNullOrEmpty(allowedBaseDirectory))
                {
                    string fullBaseDir = Path.GetFullPath(allowedBaseDirectory);
                    if (!fullBaseDir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) &&
                        !fullBaseDir.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                    {
                        fullBaseDir += Path.DirectorySeparatorChar;
                    }

                    // Đảm bảo đường dẫn đích nằm hoàn toàn bên trong thư mục gốc cho phép
                    if (!fullPath.StartsWith(fullBaseDir, StringComparison.OrdinalIgnoreCase))
                    {
                        return false;
                    }
                }

                canonicalPath = fullPath;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Xác thực tệp tin tồn tại và nằm trong đường dẫn an toàn.
        /// </summary>
        public static bool ValidateExistingFile(string? path, out string canonicalPath)
        {
            return ValidateExistingFile(path, null, out canonicalPath);
        }

        /// <summary>
        /// Xác thực tệp tin tồn tại và nằm trong thư mục gốc cho phép.
        /// </summary>
        public static bool ValidateExistingFile(string? path, string? allowedBaseDirectory, out string canonicalPath)
        {
            canonicalPath = string.Empty;
            if (TryValidateAndCanonicalize(path, allowedBaseDirectory, out canonicalPath))
            {
                return File.Exists(canonicalPath);
            }
            return false;
        }

        /// <summary>
        /// Xác thực thư mục tồn tại và nằm trong đường dẫn an toàn.
        /// </summary>
        public static bool ValidateExistingDirectory(string? path, out string canonicalPath)
        {
            return ValidateExistingDirectory(path, null, out canonicalPath);
        }

        /// <summary>
        /// Xác thực thư mục tồn tại và nằm trong thư mục gốc cho phép.
        /// </summary>
        public static bool ValidateExistingDirectory(string? path, string? allowedBaseDirectory, out string canonicalPath)
        {
            canonicalPath = string.Empty;
            if (TryValidateAndCanonicalize(path, allowedBaseDirectory, out canonicalPath))
            {
                return Directory.Exists(canonicalPath);
            }
            return false;
        }

        /// <summary>
        /// Làm sạch tên tệp, loại bỏ hoàn toàn các ký tự cấm của hệ điều hành.
        /// </summary>
        public static string SanitizeFileName(string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return "file";

            char[] invalidChars = Path.GetInvalidFileNameChars();
            var sb = new System.Text.StringBuilder(fileName.Length);
            foreach (char c in fileName)
            {
                if (Array.IndexOf(invalidChars, c) < 0)
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                }
            }
            string result = sb.ToString().Trim('.', ' ');
            return string.IsNullOrEmpty(result) ? "file" : result;
        }
    }
}
