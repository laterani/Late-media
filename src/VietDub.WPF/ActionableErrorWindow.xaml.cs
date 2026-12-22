using System;
using System.Windows;

namespace VietDub.WPF
{
    public partial class ActionableErrorWindow : Window
    {
        public ActionableErrorWindow(string title, string cause, string actionableSteps)
        {
            InitializeComponent();
            TxtErrorTitle.Text = title;
            TxtErrorDetails.Text = string.IsNullOrWhiteSpace(cause) ? "Không có thông tin chi tiết từ hệ thống." : cause;
            TxtActionSteps.Text = string.IsNullOrWhiteSpace(actionableSteps) ? "Vui lòng khởi động lại ứng dụng và thử lại." : actionableSteps;
        }

        public static void Show(Window? owner, string title, string cause, string actionableSteps)
        {
            try
            {
                var win = new ActionableErrorWindow(title, cause, actionableSteps);
                if (owner != null && owner.IsVisible)
                {
                    win.Owner = owner;
                }
                win.ShowDialog();
            }
            catch
            {
                // Fallback to standard MessageBox in edge cases
                MessageBox.Show(
                    $"{title}\n\n[NGUYÊN NHÂN]\n{cause}\n\n[HƯỚNG DẪN KHẮC PHỤC]\n{actionableSteps}",
                    title,
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void BtnCopyError_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var report = $"[SỰ CỐ LATE MEDIA]\nTiêu đề: {TxtErrorTitle.Text}\n\nNguyên nhân:\n{TxtErrorDetails.Text}\n\nHướng dẫn khắc phục:\n{TxtActionSteps.Text}\n\nThời gian: {DateTime.Now:yyyy-MM-dd HH:mm:ss}";
                Clipboard.SetText(report);
                TxtCopyStatus.Text = "✓ Đã sao chép vào bộ nhớ tạm!";
            }
            catch (Exception ex)
            {
                TxtCopyStatus.Text = $"Không thể sao chép: {ex.Message}";
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
