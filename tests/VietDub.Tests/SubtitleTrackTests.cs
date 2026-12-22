using System;
using System.Collections.Generic;
using VietDub.Core.Models;
using Xunit;

namespace VietDub.Tests
{
    public class SubtitleTrackTests
    {
        [Fact]
        public void GetItemAtTime_BinarySearch_FindsCorrectItem()
        {
            var track = new SubtitleTrack();
            var items = new List<SubtitleItem>
            {
                new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(2), EndTime = TimeSpan.FromSeconds(5), OriginalText = "Item 1" },
                new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(10), EndTime = TimeSpan.FromSeconds(15), OriginalText = "Item 2" },
                new SubtitleItem { Index = 3, StartTime = TimeSpan.FromSeconds(20), EndTime = TimeSpan.FromSeconds(25), OriginalText = "Item 3" }
            };
            track.SetItems(items);

            // Trước item 1
            Assert.Null(track.GetItemAtTime(TimeSpan.FromSeconds(1)));

            // Trong item 1
            var match1 = track.GetItemAtTime(TimeSpan.FromSeconds(3.5));
            Assert.NotNull(match1);
            Assert.Equal(1, match1!.Index);

            // Giữa item 1 và item 2
            Assert.Null(track.GetItemAtTime(TimeSpan.FromSeconds(7)));

            // Đúng biên item 2
            var match2 = track.GetItemAtTime(TimeSpan.FromSeconds(10));
            Assert.NotNull(match2);
            Assert.Equal(2, match2!.Index);

            // Sau item 3
            Assert.Null(track.GetItemAtTime(TimeSpan.FromSeconds(30)));
        }

        [Fact]
        public void GetItemAtTime_WithOverlappingSubtitles_FindsActiveItem()
        {
            var track = new SubtitleTrack();
            var items = new List<SubtitleItem>
            {
                // Item 1: câu dài từ 1s đến 6s
                new SubtitleItem { Index = 1, StartTime = TimeSpan.FromSeconds(1), EndTime = TimeSpan.FromSeconds(6), OriginalText = "Enclosing long item" },
                // Item 2: câu ngắn xen vào từ 2s đến 4s
                new SubtitleItem { Index = 2, StartTime = TimeSpan.FromSeconds(2), EndTime = TimeSpan.FromSeconds(4), OriginalText = "Nested short item" },
                // Item 3: câu kế tiếp từ 7s đến 9s
                new SubtitleItem { Index = 3, StartTime = TimeSpan.FromSeconds(7), EndTime = TimeSpan.FromSeconds(9), OriginalText = "Third item" }
            };
            track.SetItems(items);

            // Thời điểm 4.5s: nằm sau Item 2 (kết thúc ở 4s) nhưng vẫn nằm trong Item 1 (kết thúc ở 6s)
            var activeItem = track.GetItemAtTime(TimeSpan.FromSeconds(4.5));
            Assert.NotNull(activeItem);
            Assert.Equal(1, activeItem!.Index);

            // Thời điểm 3s: nằm trong cả Item 1 và Item 2 -> phải trả về một câu hợp lệ (không được trả về null)
            var overlapItem = track.GetItemAtTime(TimeSpan.FromSeconds(3));
            Assert.NotNull(overlapItem);
            Assert.True(overlapItem!.Index == 1 || overlapItem.Index == 2);
        }
    }
}
