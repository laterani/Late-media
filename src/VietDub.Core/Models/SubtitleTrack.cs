using System;
using System.Collections.Generic;
using System.Linq;

namespace VietDub.Core.Models
{
    public class SubtitleTrack
    {
        private readonly List<SubtitleItem> _items = new();

        public IReadOnlyList<SubtitleItem> Items => _items;
        public int Count => _items.Count;

        public void SetItems(IEnumerable<SubtitleItem> items)
        {
            _items.Clear();
            _items.AddRange(items.OrderBy(i => i.StartTime));
        }

        public void Add(SubtitleItem item)
        {
            _items.Add(item);
            _items.Sort((a, b) => a.StartTime.CompareTo(b.StartTime));
        }

        public void Clear()
        {
            _items.Clear();
        }

        /// <summary>
        /// Tìm câu phụ đề ứng với thời điểm time bằng Binary Search kết hợp kiểm tra trùng lấn (Overlapping safe).
        /// </summary>
        public SubtitleItem? GetItemAtTime(TimeSpan time)
        {
            if (_items.Count == 0) return null;

            int low = 0;
            int high = _items.Count - 1;
            int candidate = -1;

            // Tìm vị trí câu có StartTime <= time lớn nhất (Lower bound binary search)
            while (low <= high)
            {
                int mid = low + (high - low) / 2;
                if (_items[mid].StartTime <= time)
                {
                    candidate = mid;
                    low = mid + 1;
                }
                else
                {
                    high = mid - 1;
                }
            }

            if (candidate == -1)
            {
                return null;
            }

            // Kiểm tra từ candidate lùi về trước để xử lý các câu bao phủ hoặc trùng lấn
            for (int i = candidate; i >= 0; i--)
            {
                var item = _items[i];
                if (time >= item.StartTime && time <= item.EndTime)
                {
                    return item;
                }

                // Nếu StartTime của câu trước đã lùi quá 30 giây so với mốc thời gian, dừng tìm kiếm
                if (time - item.StartTime > TimeSpan.FromSeconds(30))
                {
                    break;
                }
            }

            return null;
        }

        /// <summary>
        /// Tìm câu phụ đề kế tiếp bắt đầu sau thời điểm time.
        /// </summary>
        public SubtitleItem? GetNextItem(TimeSpan time)
        {
            return _items.FirstOrDefault(i => i.StartTime > time);
        }

        /// <summary>
        /// Tìm câu phụ đề kế tiếp của một câu phụ đề hiện tại.
        /// </summary>
        public SubtitleItem? GetNextItem(SubtitleItem? currentItem)
        {
            if (currentItem == null || _items.Count == 0) return null;
            int idx = _items.IndexOf(currentItem);
            if (idx >= 0 && idx + 1 < _items.Count)
            {
                return _items[idx + 1];
            }
            return GetNextItem(currentItem.StartTime);
        }

        /// <summary>
        /// Dịch chuyển thời gian (Delay / Advance) toàn bộ danh sách phụ đề theo khoảng offset.
        /// </summary>
        public void ShiftAll(TimeSpan offset)
        {
            foreach (var item in _items)
            {
                var newStart = item.StartTime + offset;
                var newEnd = item.EndTime + offset;

                if (newStart < TimeSpan.Zero)
                {
                    newEnd = newEnd - newStart; // bảo toàn duration nếu newStart bị kẹp về 0
                    newStart = TimeSpan.Zero;
                }

                if (newEnd <= newStart)
                {
                    newEnd = newStart + TimeSpan.FromMilliseconds(500);
                }

                item.StartTime = newStart;
                item.EndTime = newEnd;
            }
            _items.Sort((a, b) => a.StartTime.CompareTo(b.StartTime));
        }

        /// <summary>
        /// Thay đổi tốc độ thời lượng của phụ đề theo hệ số nhân (Time stretch / speed multiplier).
        /// Ví dụ speedMultiplier = 1.25 -> phụ đề chạy nhanh hơn 1.25x (các mốc thời gian co lại).
        /// </summary>
        public void ScaleTimestamps(double speedMultiplier)
        {
            if (speedMultiplier <= 0.05 || speedMultiplier > 10.0) return;

            foreach (var item in _items)
            {
                item.StartTime = TimeSpan.FromMilliseconds(item.StartTime.TotalMilliseconds / speedMultiplier);
                item.EndTime = TimeSpan.FromMilliseconds(item.EndTime.TotalMilliseconds / speedMultiplier);

                if (item.EndTime <= item.StartTime)
                {
                    item.EndTime = item.StartTime + TimeSpan.FromMilliseconds(300);
                }
            }
            _items.Sort((a, b) => a.StartTime.CompareTo(b.StartTime));
        }

        /// <summary>
        /// Gộp nhiều câu phụ đề được chọn thành một câu duy nhất.
        /// </summary>
        public SubtitleItem? MergeItems(IEnumerable<int> indices)
        {
            var targetIndices = indices.Distinct().OrderBy(i => i).ToList();
            if (targetIndices.Count < 2) return null;

            // Đảm bảo các câu được chọn là liên tiếp nhau
            for (int i = 0; i < targetIndices.Count - 1; i++)
            {
                if (targetIndices[i + 1] != targetIndices[i] + 1)
                {
                    return null;
                }
            }

            var itemsToMerge = _items.Where(i => targetIndices.Contains(i.Index)).OrderBy(i => i.StartTime).ToList();
            if (itemsToMerge.Count < 2) return null;

            var first = itemsToMerge.First();
            var last = itemsToMerge.Last();

            string combinedOriginal = string.Join(" ", itemsToMerge.Select(i => i.OriginalText.Trim()).Where(s => !string.IsNullOrEmpty(s)));
            string combinedTranslated = string.Join(" ", itemsToMerge.Select(i => i.TranslatedText.Trim()).Where(s => !string.IsNullOrEmpty(s)));

            var mergedItem = new SubtitleItem
            {
                Index = first.Index,
                StartTime = first.StartTime,
                EndTime = last.EndTime > first.StartTime ? last.EndTime : first.StartTime + TimeSpan.FromSeconds(2),
                OriginalText = combinedOriginal,
                TranslatedText = combinedTranslated,
                AudioStatus = AudioSynthesisStatus.NotStarted,
                AudioFilePath = null
            };

            // Xóa các item cũ
            _items.RemoveAll(i => targetIndices.Contains(i.Index));
            _items.Add(mergedItem);

            Reindex();
            return mergedItem;
        }

        /// <summary>
        /// Tách một câu phụ đề thành hai câu tại điểm thời gian splitTime (hoặc ở chính giữa).
        /// </summary>
        public (SubtitleItem first, SubtitleItem second)? SplitItem(int index, TimeSpan? splitTime = null)
        {
            var item = _items.FirstOrDefault(i => i.Index == index);
            if (item == null || item.Duration.TotalMilliseconds < 400) return null;

            var split = splitTime ?? (item.StartTime + TimeSpan.FromMilliseconds(item.Duration.TotalMilliseconds / 2));
            if (split <= item.StartTime + TimeSpan.FromMilliseconds(150) || split >= item.EndTime - TimeSpan.FromMilliseconds(150))
            {
                split = item.StartTime + TimeSpan.FromMilliseconds(item.Duration.TotalMilliseconds / 2);
            }

            // Tách câu nguyên bản theo khoảng trắng / dấu câu
            var (orig1, orig2) = SplitTextRoughlyInHalf(item.OriginalText);
            var (trans1, trans2) = SplitTextRoughlyInHalf(item.TranslatedText);

            var item1 = new SubtitleItem
            {
                Index = item.Index,
                StartTime = item.StartTime,
                EndTime = split,
                OriginalText = orig1,
                TranslatedText = trans1,
                AudioStatus = AudioSynthesisStatus.NotStarted
            };

            var item2 = new SubtitleItem
            {
                Index = item.Index + 1,
                StartTime = split,
                EndTime = item.EndTime,
                OriginalText = orig2,
                TranslatedText = trans2,
                AudioStatus = AudioSynthesisStatus.NotStarted
            };

            int idx = _items.IndexOf(item);
            _items.RemoveAt(idx);
            _items.Insert(idx, item1);
            _items.Insert(idx + 1, item2);

            Reindex();
            return (item1, item2);
        }

        private static (string part1, string part2) SplitTextRoughlyInHalf(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return (string.Empty, string.Empty);
            var words = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length <= 1) return (text.Trim(), string.Empty);

            int mid = (words.Length + 1) / 2;
            string p1 = string.Join(" ", words.Take(mid));
            string p2 = string.Join(" ", words.Skip(mid));
            return (p1, p2);
        }

        /// <summary>
        /// Đánh số lại thứ tự Index từ 1 đến N và sắp xếp lại theo StartTime.
        /// </summary>
        public void Reindex()
        {
            _items.Sort((a, b) => a.StartTime.CompareTo(b.StartTime));
            for (int i = 0; i < _items.Count; i++)
            {
                _items[i].Index = i + 1;
            }
        }

        /// <summary>
        /// Tạo bản sao lưu toàn bộ danh sách phụ đề cho tính năng Undo/Redo.
        /// </summary>
        public List<SubtitleItem> CreateSnapshot()
        {
            return _items.Select(i => i.Clone()).ToList();
        }

        /// <summary>
        /// Khôi phục danh sách phụ đề từ một snapshot Undo/Redo.
        /// </summary>
        public void RestoreSnapshot(IEnumerable<SubtitleItem> snapshot)
        {
            _items.Clear();
            _items.AddRange(snapshot.Select(i => i.Clone()));
            Reindex();
        }
    }
}
