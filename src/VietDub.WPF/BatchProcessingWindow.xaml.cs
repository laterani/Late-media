using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using VietDub.Core.Models;
using VietDub.Core.Services;

namespace VietDub.WPF
{
    public partial class BatchProcessingWindow : Window
    {
        private readonly BatchProcessingQueue _queue;
        private readonly AppSettings _settings;
        private readonly ObservableCollection<BatchQueueItem> _observableItems = new();

        public BatchProcessingWindow(BatchProcessingQueue queue, AppSettings settings)
        {
            InitializeComponent();
            _queue = queue;
            _settings = settings;

            DgQueue.ItemsSource = _observableItems;
            RefreshList();

            _queue.ItemUpdated += OnQueueItemUpdated;
            _queue.QueueCompleted += OnQueueCompleted;
        }

        private void RefreshList()
        {
            _observableItems.Clear();
            int stt = 1;
            foreach (var item in _queue.GetItems())
            {
                item.Id = (stt++).ToString();
                _observableItems.Add(item);
            }
            UpdateStatusText();
        }

        private void OnQueueItemUpdated(BatchQueueItem item)
        {
            Dispatcher.Invoke(() =>
            {
                DgQueue.Items.Refresh();
                UpdateStatusText();
            });
        }

        private void OnQueueCompleted()
        {
            Dispatcher.Invoke(() =>
            {
                UpdateStatusText();
                MessageBox.Show("Đã hoàn tất xử lý toàn bộ hàng đợi video!", "Hàng Đợi Batch", MessageBoxButton.OK, MessageBoxImage.Information);
            });
        }

        private void UpdateStatusText()
        {
            int total = _observableItems.Count;
            int completed = 0;
            int processing = 0;
            foreach (var item in _observableItems)
            {
                if (item.Status == BatchItemStatus.Completed) completed++;
                if (item.Status == BatchItemStatus.Processing) processing++;
            }

            TxtQueueStatus.Text = $"Tổng số: {total} video | Đang xử lý: {processing} | Hoàn thành: {completed}";
        }

        private void BtnAddVideo_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Chọn tệp video để thêm vào hàng đợi",
                Filter = "Tệp Video (*.mp4;*.mkv;*.avi;*.mov)|*.mp4;*.mkv;*.avi;*.mov|Tất cả tệp (*.*)|*.*",
                Multiselect = true
            };

            if (dialog.ShowDialog() == true)
            {
                foreach (var videoFile in dialog.FileNames)
                {
                    // Tự động tìm phụ đề cùng tên nếu có
                    string subCandidate = Path.ChangeExtension(videoFile, ".srt");
                    string subPath = File.Exists(subCandidate) ? subCandidate : string.Empty;
                    _queue.AddItem(videoFile, subPath);
                }
                RefreshList();
            }
        }

        private async void BtnStartQueue_Click(object sender, RoutedEventArgs e)
        {
            if (CboConcurrency.SelectedItem is ComboBoxItem item && int.TryParse(item.Content.ToString(), out int c))
            {
                _queue.Config.MaxConcurrentTasks = c;
            }

            BtnStartQueue.IsEnabled = false;
            try
            {
                await _queue.StartAsync(_settings);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Lỗi khi xử lý hàng đợi: {ex.Message}", "Lỗi", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnStartQueue.IsEnabled = true;
            }
        }

        private void BtnPauseQueue_Click(object sender, RoutedEventArgs e) => _queue.Pause();

        private void BtnResumeQueue_Click(object sender, RoutedEventArgs e) => _queue.Resume();

        private void BtnCancelQueue_Click(object sender, RoutedEventArgs e) => _queue.Cancel();

        private void BtnClearCompleted_Click(object sender, RoutedEventArgs e)
        {
            _queue.ClearCompleted();
            RefreshList();
        }

        private void BtnRemoveItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string id)
            {
                _queue.RemoveItem(id);
                RefreshList();
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

        protected override void OnClosed(EventArgs e)
        {
            _queue.ItemUpdated -= OnQueueItemUpdated;
            _queue.QueueCompleted -= OnQueueCompleted;
            base.OnClosed(e);
        }
    }
}
