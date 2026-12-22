using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using VietDub.Core.Services;

namespace VietDub.WPF
{
    public partial class CacheManagerWindow : Window
    {
        private readonly string? _customCacheDir;
        public ObservableCollection<ProjectCacheInfo> Caches { get; } = new();

        public CacheManagerWindow(string? customCacheDir = null)
        {
            InitializeComponent();
            _customCacheDir = customCacheDir;
            DgCaches.ItemsSource = Caches;
            Loaded += (s, e) => LoadCaches();
        }

        private void LoadCaches()
        {
            Caches.Clear();
            string baseDir = !string.IsNullOrEmpty(_customCacheDir) && Directory.Exists(_customCacheDir)
                ? _customCacheDir
                : SecureStorage.GetDefaultCacheDirectory();

            TxtCacheFolder.Text = $"Vị trí thư mục: {baseDir}";

            var list = ProjectManager.GetAllProjectCaches(_customCacheDir);
            foreach (var item in list.OrderByDescending(c => c.LastModified))
            {
                Caches.Add(item);
            }

            long totalBytes = list.Sum(c => c.TotalSizeBytes);
            TxtTotalStats.Text = $"Tổng dung lượng: {ProjectCacheInfo.FormatBytes(totalBytes)} | {list.Count} dự án đã lưu";
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            LoadCaches();
        }

        private void BtnCleanupOld_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show(
                "Bạn có muốn dọn dẹp các thư mục bộ nhớ đệm cũ không được sử dụng trên 30 ngày qua không?",
                "Xác nhận dọn dẹp",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            int count = ProjectManager.CleanupOldCaches(TimeSpan.FromDays(30), 5L * 1024 * 1024 * 1024, _customCacheDir);
            LoadCaches();
            MessageBox.Show($"Đã dọn dẹp {count} thư mục bộ nhớ đệm cũ.", "Hoàn tất", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnClearAll_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show(
                "Bạn có chắc chắn muốn xóa TOÀN BỘ bộ nhớ đệm của tất cả các video đã từng mở?\n(Tệp video gốc tuyệt đối không bị ảnh hưởng)",
                "Cảnh báo xóa toàn bộ cache",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes) return;

            var list = ProjectManager.GetAllProjectCaches(_customCacheDir);
            int count = 0;
            foreach (var item in list)
            {
                if (ProjectManager.DeleteProjectCacheByDir(item.DirectoryPath))
                {
                    count++;
                }
            }

            LoadCaches();
            MessageBox.Show($"Đã xóa toàn bộ {count} thư mục bộ nhớ đệm.", "Hoàn tất", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
        {
            string baseDir = !string.IsNullOrEmpty(_customCacheDir) && Directory.Exists(_customCacheDir)
                ? _customCacheDir
                : SecureStorage.GetDefaultCacheDirectory();

            if (Directory.Exists(baseDir))
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        UseShellExecute = false
                    };
                    psi.ArgumentList.Add(baseDir);
                    using var proc = Process.Start(psi);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Không thể mở thư mục: {ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private void BtnDeleteSingle_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.DataContext is ProjectCacheInfo info)
            {
                var confirm = MessageBox.Show(
                    $"Bạn có muốn xóa bộ nhớ đệm của video:\n\"{info.VideoFileName}\" ({info.DisplaySize}) không?",
                    "Xác nhận xóa cache dự án",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (confirm == MessageBoxResult.Yes)
                {
                    if (ProjectManager.DeleteProjectCacheByDir(info.DirectoryPath))
                    {
                        Caches.Remove(info);
                        long totalBytes = Caches.Sum(c => c.TotalSizeBytes);
                        TxtTotalStats.Text = $"Tổng dung lượng: {ProjectCacheInfo.FormatBytes(totalBytes)} | {Caches.Count} dự án đã lưu";
                    }
                }
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
