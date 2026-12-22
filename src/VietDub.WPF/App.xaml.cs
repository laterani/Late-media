using System;
using System.IO;
using System.Windows;
using LibVLCSharp.Shared;
using VietDub.Core.Models;
using VietDub.Core.Services;

namespace VietDub.WPF
{
    public partial class App : Application
    {
        public static AppSettings? InitialSettings { get; private set; }
        private static readonly object VlcInitLock = new();
        private static bool _vlcCoreInitialized;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Bắt lỗi toàn cục trên Dispatcher UI thread để không bao giờ bị crash âm thầm
            DispatcherUnhandledException += (s, args) =>
            {
                MessageBox.Show(
                    $"Đã xảy ra lỗi:\n{args.Exception.Message}\n\nChi tiết:\n{args.Exception.StackTrace}",
                    "Lỗi ứng dụng Late Media",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                args.Handled = true;
            };

            // Bắt lỗi unhandled ở cấp AppDomain
            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                if (args.ExceptionObject is Exception ex)
                {
                    MessageBox.Show(
                        $"Lỗi hệ thống:\n{ex.Message}",
                        "Lỗi nghiêm trọng",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            };

            try
            {
                // Nạp chủ đề giao diện (Dark / Light) đã lưu từ cấu hình (dùng lại cho MainWindow để tránh đọc lại file)
                InitialSettings = SecureStorage.LoadSettings();
                VietDub.WPF.Services.ThemeManager.ApplyTheme(InitialSettings.AppTheme);
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Warning("Không thể nạp cấu hình giao diện khi khởi động", ex);
            }

            try
            {
                // Áp dụng bản cập nhật ứng dụng đang chờ (nếu có) trước khi nạp các dịch vụ/DLL khác
                if (SafeAppUpdateService.HasStagedUpdate(AppDomain.CurrentDomain.BaseDirectory))
                {
                    SafeAppUpdateService.ApplyStagedUpdate(AppDomain.CurrentDomain.BaseDirectory);
                }
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Warning("Lỗi áp dụng bản cập nhật ứng dụng đang chờ", ex);
            }

            try
            {
                // Áp dụng bản cập nhật VLC đang chờ nếu có trước khi load DLL vào tiến trình
                VlcUpdateService.ApplyPendingUpdateIfAny(AppDomain.CurrentDomain.BaseDirectory);
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Warning("Lỗi kiểm tra bản cập nhật VLC đang chờ", ex);
            }
        }

        /// <summary>
        /// Khởi tạo LibVLC Core an toàn (có thể chạy trên background thread để không chặn cửa sổ hiển thị).
        /// </summary>
        public static void EnsureLibVlcCoreInitialized()
        {
            if (_vlcCoreInitialized) return;
            lock (VlcInitLock)
            {
                if (_vlcCoreInitialized) return;
                try
                {
                    LibVLCSharp.Shared.Core.Initialize();
                    _vlcCoreInitialized = true;
                }
                catch (Exception ex)
                {
                    if (VlcUpdateService.RollbackFromBackup(AppDomain.CurrentDomain.BaseDirectory))
                    {
                        try
                        {
                            LibVLCSharp.Shared.Core.Initialize();
                            _vlcCoreInitialized = true;
                            Current?.Dispatcher?.BeginInvoke(new Action(() =>
                            {
                                MessageBox.Show(
                                    "Phiên bản VLC mới gặp sự cố khi khởi tạo. Ứng dụng đã tự động khôi phục (Rollback) về phiên bản VLC ổn định trước đó.",
                                    "Tự động khôi phục VLC",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Information);
                            }));
                            return;
                        }
                        catch (Exception rollbackInitEx)
                        {
                            SafeDiagnosticLogger.Error("Khởi tạo LibVLC thất bại ngay cả sau khi rollback", rollbackInitEx);
                        }
                    }

                    throw new InvalidOperationException($"Không thể khởi động engine LibVLC: {ex.Message}", ex);
                }
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            base.OnExit(e);
            Environment.Exit(e.ApplicationExitCode);
        }
    }
}
