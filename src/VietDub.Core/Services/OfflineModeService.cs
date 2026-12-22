using System;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    /// <summary>
    /// Dịch vụ quản lý Chế độ Ngoại tuyến (Offline Mode):
    /// - Tự động phát hiện trạng thái kết nối mạng (Internet availability).
    /// - Cho phép kích hoạt Chế độ Ngoại tuyến cưỡng bức qua cài đặt.
    /// - Khi ngoại tuyến: Cho phép phát video, chỉnh sửa phụ đề và chạy Piper TTS hoàn toàn bình thường (vì Piper chạy offline).
    /// - Ngăn chặn gọi API đám mây khi mất mạng để tránh treo UI hoặc spam lỗi mạng.
    /// - Riêng các máy chủ AI nội bộ (Ollama localhost) vẫn được phép hoạt động khi ngoại tuyến.
    /// </summary>
    public static class OfflineModeService
    {
        public static bool IsNetworkAvailable()
        {
            try
            {
                return NetworkInterface.GetIsNetworkAvailable();
            }
            catch
            {
                return false;
            }
        }

        public static bool IsOffline(AppSettings settings)
        {
            if (settings.ForceOfflineMode) return true;
            return !IsNetworkAvailable();
        }

        public static bool CanCallTranslationApi(AppSettings settings, out string reason)
        {
            bool isOffline = IsOffline(settings);
            var activeProfile = ProviderProfileManager.GetActiveProfile(settings);

            // Nếu endpoint là localhost (như Ollama), luôn cho phép chạy kể cả khi không có mạng Internet
            if (activeProfile != null && activeProfile.IsLocalEndpoint)
            {
                reason = "Mô hình AI cục bộ (Local Ollama) được phép hoạt động không cần Internet.";
                return true;
            }

            if (isOffline)
            {
                reason = "Ứng dụng đang ở Chế độ ngoại tuyến hoặc máy tính bị mất kết nối Internet. " +
                         "Bạn vẫn có thể phát video, chỉnh sửa phụ đề, nghe thuyết minh và tạo giọng đọc Piper TTS offline.";
                return false;
            }

            reason = "Kết nối mạng khả dụng.";
            return true;
        }
    }
}
