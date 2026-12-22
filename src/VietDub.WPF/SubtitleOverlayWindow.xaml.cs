using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using VietDub.Core.Models;

namespace VietDub.WPF
{
    public partial class SubtitleOverlayWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int WS_EX_NOACTIVATE = 0x08000000;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        public SubtitleOverlayWindow()
        {
            InitializeComponent();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);

            // Cấu hình Win32: Click-through (xuyên chuột), không hiện trên Taskbar/Alt-Tab, không cướp focus
            var hwnd = new WindowInteropHelper(this).Handle;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        }

        public void SetSubtitle(string? viText, string? origText, SubtitleDisplayMode mode, int fontSize)
        {
            if (mode == SubtitleDisplayMode.Off || (string.IsNullOrWhiteSpace(viText) && string.IsNullOrWhiteSpace(origText)))
            {
                HideSubtitle();
                return;
            }

            BorderSubtitleOverlay.Visibility = Visibility.Visible;

            switch (mode)
            {
                case SubtitleDisplayMode.VietnameseOnly:
                    TxtVietnameseSubtitle.Text = !string.IsNullOrWhiteSpace(viText) ? viText : origText;
                    TxtVietnameseSubtitle.FontSize = fontSize;
                    TxtVietnameseSubtitle.Visibility = Visibility.Visible;
                    TxtOriginalSubtitle.Visibility = Visibility.Collapsed;
                    break;

                case SubtitleDisplayMode.OriginalOnly:
                    TxtOriginalSubtitle.Text = origText ?? string.Empty;
                    TxtOriginalSubtitle.FontSize = fontSize;
                    TxtOriginalSubtitle.Visibility = Visibility.Visible;
                    TxtVietnameseSubtitle.Visibility = Visibility.Collapsed;
                    break;

                case SubtitleDisplayMode.Bilingual:
                    TxtVietnameseSubtitle.Text = !string.IsNullOrWhiteSpace(viText) ? viText : origText;
                    TxtVietnameseSubtitle.FontSize = fontSize;
                    TxtVietnameseSubtitle.Visibility = Visibility.Visible;

                    TxtOriginalSubtitle.Text = origText ?? string.Empty;
                    TxtOriginalSubtitle.FontSize = Math.Max(12, fontSize - 8);
                    TxtOriginalSubtitle.Visibility = Visibility.Visible;
                    break;
            }
        }

        public void HideSubtitle()
        {
            BorderSubtitleOverlay.Visibility = Visibility.Collapsed;
            TxtVietnameseSubtitle.Text = string.Empty;
            TxtOriginalSubtitle.Text = string.Empty;
        }

        public void SetBufferingStatus(bool isBuffering, string? details = null, double progress = 0)
        {
            // Bảng đệm 5 phút đã được gỡ bỏ hoàn toàn theo yêu cầu người dùng
        }

        public void HideBuffering()
        {
            // Bảng đệm 5 phút đã được gỡ bỏ hoàn toàn theo yêu cầu người dùng
        }
    }
}
