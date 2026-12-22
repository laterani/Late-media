using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    /// <summary>
    /// Trình điều phối hàng đợi xử lý hàng loạt nhiều video (Batch Processing Queue):
    /// - Hỗ trợ nạp nhiều video/phụ đề vào danh sách chờ.
    /// - Điều tiết số lượng công việc chạy đồng thời (Concurrency limit) để tránh tràn bộ nhớ.
    /// - Hỗ trợ Tạm dừng (Pause), Tiếp tục (Resume) và Hủy bỏ (Cancel).
    /// </summary>
    public class BatchProcessingQueue : IDisposable
    {
        private readonly List<BatchQueueItem> _items = new();
        private readonly object _lock = new();
        private readonly DubbingPipelineService _pipelineService;
        private CancellationTokenSource? _cts;
        private bool _isPaused = false;
        private readonly ManualResetEventSlim _pauseEvent = new(true);

        public event Action<BatchQueueItem>? ItemUpdated;
        public event Action? QueueCompleted;

        public BatchQueueConfig Config { get; set; } = new();
        public bool IsRunning { get; private set; } = false;

        public BatchProcessingQueue(DubbingPipelineService pipelineService)
        {
            _pipelineService = pipelineService;
        }

        public IReadOnlyList<BatchQueueItem> GetItems()
        {
            lock (_lock)
            {
                return _items.ToList();
            }
        }

        public void AddItem(string videoPath, string subtitlePath, string? outputVideoPath = null)
        {
            if (string.IsNullOrWhiteSpace(videoPath) || !File.Exists(videoPath))
            {
                throw new FileNotFoundException("Tệp video không tồn tại.", videoPath);
            }

            var item = new BatchQueueItem
            {
                VideoPath = Path.GetFullPath(videoPath),
                SubtitlePath = !string.IsNullOrEmpty(subtitlePath) && File.Exists(subtitlePath) ? Path.GetFullPath(subtitlePath) : string.Empty,
                OutputVideoPath = outputVideoPath ?? Path.ChangeExtension(videoPath, "_vietdub.mp4"),
                Status = BatchItemStatus.Queued
            };

            lock (_lock)
            {
                _items.Add(item);
            }

            ItemUpdated?.Invoke(item);
        }

        public void RemoveItem(string itemId)
        {
            lock (_lock)
            {
                var item = _items.Find(i => i.Id == itemId);
                if (item != null && item.Status != BatchItemStatus.Processing)
                {
                    _items.Remove(item);
                }
            }
        }

        public void ClearCompleted()
        {
            lock (_lock)
            {
                _items.RemoveAll(i => i.Status == BatchItemStatus.Completed || i.Status == BatchItemStatus.Cancelled);
            }
        }

        public async Task StartAsync(AppSettings settings)
        {
            if (IsRunning) return;
            IsRunning = true;
            _cts = new CancellationTokenSource();
            _pauseEvent.Set();
            _isPaused = false;

            try
            {
                using var semaphore = new SemaphoreSlim(Math.Max(1, Config.MaxConcurrentTasks));
                var tasks = new List<Task>();

                while (!_cts.IsCancellationRequested)
                {
                    _pauseEvent.Wait(_cts.Token);

                    BatchQueueItem? nextItem = null;
                    lock (_lock)
                    {
                        nextItem = _items.FirstOrDefault(i => i.Status == BatchItemStatus.Queued);
                        if (nextItem != null)
                        {
                            nextItem.Status = BatchItemStatus.Processing;
                        }
                    }

                    if (nextItem == null)
                    {
                        // Hết việc cần xử lý
                        break;
                    }

                    ItemUpdated?.Invoke(nextItem);
                    await semaphore.WaitAsync(_cts.Token);

                    var task = Task.Run(async () =>
                    {
                        try
                        {
                            await ProcessQueueItemAsync(nextItem, settings, _cts.Token);
                        }
                        finally
                        {
                            semaphore.Release();
                        }
                    }, _cts.Token);

                    tasks.Add(task);
                }

                await Task.WhenAll(tasks);
            }
            catch (OperationCanceledException)
            {
                lock (_lock)
                {
                    foreach (var item in _items.Where(i => i.Status == BatchItemStatus.Processing || i.Status == BatchItemStatus.Queued))
                    {
                        item.Status = BatchItemStatus.Cancelled;
                        item.CurrentStep = "Đã bị hủy";
                        ItemUpdated?.Invoke(item);
                    }
                }
            }
            finally
            {
                IsRunning = false;
                QueueCompleted?.Invoke();
            }
        }

        private async Task ProcessQueueItemAsync(BatchQueueItem item, AppSettings settings, CancellationToken ct)
        {
            try
            {
                ct.ThrowIfCancellationRequested();
                _pauseEvent.Wait(ct);

                item.CurrentStep = "Nạp phụ đề...";
                ItemUpdated?.Invoke(item);

                var track = new SubtitleTrack();
                if (!string.IsNullOrEmpty(item.SubtitlePath) && File.Exists(item.SubtitlePath))
                {
                    var parsed = SubtitleParser.ParseFile(item.SubtitlePath);
                    track.SetItems(parsed);
                }

                item.TotalSubtitles = track.Count;
                item.CurrentStep = "Dịch & Tạo giọng đọc...";
                ItemUpdated?.Invoke(item);

                var progress = new Progress<PipelineProgress>(p =>
                {
                    item.ProgressPercent = p.TtsProgressPercent;
                    item.CurrentStep = p.Message;
                    ItemUpdated?.Invoke(item);
                });

                await _pipelineService.TranslateAndSynthesizeAllAsync(
                    item.VideoPath,
                    track,
                    settings,
                    forceAll: false,
                    progress: progress,
                    cancellationToken: ct);

                item.Status = BatchItemStatus.Completed;
                item.ProgressPercent = 100;
                item.CurrentStep = "✓ Hoàn thành";
                item.CompletedAt = DateTime.UtcNow;
                ItemUpdated?.Invoke(item);
            }
            catch (OperationCanceledException)
            {
                item.Status = BatchItemStatus.Cancelled;
                item.CurrentStep = "Đã hủy";
                ItemUpdated?.Invoke(item);
            }
            catch (Exception ex)
            {
                item.Status = BatchItemStatus.Failed;
                item.ErrorMessage = ex.Message;
                item.CurrentStep = $"✗ Lỗi: {ex.Message}";
                ItemUpdated?.Invoke(item);
            }
        }

        public void Pause()
        {
            if (IsRunning && !_isPaused)
            {
                _isPaused = true;
                _pauseEvent.Reset();
                lock (_lock)
                {
                    foreach (var item in _items.Where(i => i.Status == BatchItemStatus.Processing))
                    {
                        item.Status = BatchItemStatus.Paused;
                        item.CurrentStep = "Tạm dừng";
                        ItemUpdated?.Invoke(item);
                    }
                }
            }
        }

        public void Resume()
        {
            if (IsRunning && _isPaused)
            {
                _isPaused = false;
                _pauseEvent.Set();
                lock (_lock)
                {
                    foreach (var item in _items.Where(i => i.Status == BatchItemStatus.Paused))
                    {
                        item.Status = BatchItemStatus.Processing;
                        item.CurrentStep = "Đang xử lý...";
                        ItemUpdated?.Invoke(item);
                    }
                }
            }
        }

        public void Cancel()
        {
            if (IsRunning)
            {
                _cts?.Cancel();
                _pauseEvent.Set();
            }
        }

        public void Dispose()
        {
            Cancel();
            _pauseEvent.Dispose();
            _cts?.Dispose();
        }
    }
}
