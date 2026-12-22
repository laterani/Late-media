using System;
using System.Collections.Generic;
using System.Linq;
using VietDub.Core.Common;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    /// <summary>
    /// Service xử lý toàn bộ logic nghiệp vụ biên tập phụ đề:
    /// Dịch chuyển delay, co giãn tốc độ, gộp câu, tách câu, tìm kiếm và thay thế.
    /// Tách biệt hoàn toàn khỏi WPF code-behind để dễ dàng viết unit test độc lập.
    /// </summary>
    public class SubtitleEditingService
    {
        public bool ApplyTimeShift(IEnumerable<SubtitleItem> items, TimeSpan offset)
        {
            if (items == null) return false;
            foreach (var item in items)
            {
                var newStart = item.StartTime + offset;
                var newEnd = item.EndTime + offset;

                item.StartTime = newStart < TimeSpan.Zero ? TimeSpan.Zero : newStart;
                item.EndTime = newEnd < item.StartTime ? item.StartTime + TimeSpan.FromMilliseconds(AppConstants.MinSubtitleDurationMs) : newEnd;
            }
            return true;
        }

        public bool ApplySpeedStretch(IEnumerable<SubtitleItem> items, double factor)
        {
            if (items == null || factor <= 0.1 || factor > 10.0) return false;
            foreach (var item in items)
            {
                var duration = item.EndTime - item.StartTime;
                var newDuration = TimeSpan.FromTicks((long)(duration.Ticks / factor));
                var newStart = TimeSpan.FromTicks((long)(item.StartTime.Ticks / factor));

                item.StartTime = newStart;
                item.EndTime = newStart + newDuration;
            }
            return true;
        }

        public SubtitleItem? MergeItems(IList<SubtitleItem> allItems, IList<SubtitleItem> itemsToMerge)
        {
            if (allItems == null || itemsToMerge == null || itemsToMerge.Count < 2) return null;

            var sorted = itemsToMerge.OrderBy(i => i.StartTime).ToList();
            var first = sorted.First();
            var last = sorted.Last();

            var mergedItem = new SubtitleItem
            {
                Index = first.Index,
                StartTime = first.StartTime,
                EndTime = last.EndTime,
                OriginalText = string.Join(" ", sorted.Select(i => i.OriginalText?.Trim()).Where(s => !string.IsNullOrEmpty(s))),
                TranslatedText = string.Join(" ", sorted.Select(i => i.TranslatedText?.Trim()).Where(s => !string.IsNullOrEmpty(s))),
                AudioStatus = AudioSynthesisStatus.Pending,
                AudioFilePath = null
            };

            int insertIndex = allItems.IndexOf(first);
            if (insertIndex < 0) return null;

            foreach (var item in sorted)
            {
                allItems.Remove(item);
            }

            allItems.Insert(insertIndex, mergedItem);
            ReindexItems(allItems);

            return mergedItem;
        }

        public (SubtitleItem first, SubtitleItem second)? SplitItem(IList<SubtitleItem> allItems, SubtitleItem itemToSplit)
        {
            if (allItems == null || itemToSplit == null) return null;

            int index = allItems.IndexOf(itemToSplit);
            if (index < 0) return null;

            var duration = itemToSplit.EndTime - itemToSplit.StartTime;
            if (duration < TimeSpan.FromMilliseconds(AppConstants.MinSubtitleDurationMs * 2))
            {
                return null;
            }

            var midTime = itemToSplit.StartTime + TimeSpan.FromTicks(duration.Ticks / 2);

            var (orig1, orig2) = SplitTextAtMidpoint(itemToSplit.OriginalText);
            var (trans1, trans2) = SplitTextAtMidpoint(itemToSplit.TranslatedText);

            var firstItem = new SubtitleItem
            {
                Index = itemToSplit.Index,
                StartTime = itemToSplit.StartTime,
                EndTime = midTime,
                OriginalText = orig1,
                TranslatedText = trans1,
                AudioStatus = AudioSynthesisStatus.Pending,
                AudioFilePath = null
            };

            var secondItem = new SubtitleItem
            {
                Index = itemToSplit.Index + 1,
                StartTime = midTime,
                EndTime = itemToSplit.EndTime,
                OriginalText = orig2,
                TranslatedText = trans2,
                AudioStatus = AudioSynthesisStatus.Pending,
                AudioFilePath = null
            };

            allItems.RemoveAt(index);
            allItems.Insert(index, firstItem);
            allItems.Insert(index + 1, secondItem);

            ReindexItems(allItems);
            return (firstItem, secondItem);
        }

        public int FindNext(
            IReadOnlyList<SubtitleItem> items,
            string searchText,
            int startIndex,
            bool matchCase,
            bool searchOriginal)
        {
            if (items == null || items.Count == 0 || string.IsNullOrEmpty(searchText)) return -1;

            var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            int count = items.Count;

            for (int i = 0; i < count; i++)
            {
                int checkIndex = (startIndex + i) % count;
                var item = items[checkIndex];
                string? textToSearch = searchOriginal ? item.OriginalText : item.TranslatedText;

                if (!string.IsNullOrEmpty(textToSearch) && textToSearch.IndexOf(searchText, comparison) >= 0)
                {
                    return checkIndex;
                }
            }

            return -1;
        }

        public int ReplaceAll(
            IList<SubtitleItem> items,
            string findText,
            string replaceText,
            bool matchCase,
            bool inOriginal)
        {
            if (items == null || string.IsNullOrEmpty(findText)) return 0;

            int count = 0;
            var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

            foreach (var item in items)
            {
                string? source = inOriginal ? item.OriginalText : item.TranslatedText;
                if (string.IsNullOrEmpty(source)) continue;

                if (source.IndexOf(findText, comparison) >= 0)
                {
                    string replaced = matchCase
                        ? source.Replace(findText, replaceText)
                        : System.Text.RegularExpressions.Regex.Replace(
                            source,
                            System.Text.RegularExpressions.Regex.Escape(findText),
                            replaceText,
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

                    if (inOriginal)
                    {
                        item.OriginalText = replaced;
                    }
                    else
                    {
                        item.TranslatedText = replaced;
                        // Reset audio khi bản dịch bị thay đổi
                        item.AudioStatus = AudioSynthesisStatus.Pending;
                        item.AudioFilePath = null;
                    }
                    count++;
                }
            }

            return count;
        }

        public static void ReindexItems(IList<SubtitleItem> items)
        {
            if (items == null) return;
            for (int i = 0; i < items.Count; i++)
            {
                items[i].Index = i + 1;
            }
        }

        private static (string part1, string part2) SplitTextAtMidpoint(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return (string.Empty, string.Empty);

            var words = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length <= 1)
            {
                return (text, string.Empty);
            }

            int half = (words.Length + 1) / 2;
            string part1 = string.Join(" ", words.Take(half));
            string part2 = string.Join(" ", words.Skip(half));
            return (part1, part2);
        }
    }
}
