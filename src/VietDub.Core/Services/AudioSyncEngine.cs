using System;
using System.IO;
using VietDub.Core.Common;
using VietDub.Core.Models;

namespace VietDub.Core.Services
{
    /// <summary>
    /// Chính sách xử lý khi các câu phụ đề gối đầu/chồng lấn nhau (Subtitle Overlap Policy).
    /// </summary>
    public enum SubtitleOverlapPolicy
    {
        /// <summary>
        /// Mặc định: Lập tức ngắt câu cũ và phát ngay câu mới để bám sát hình ảnh diễn viên trên màn hình.
        /// </summary>
        StopPreviousAndPlayNew,

        /// <summary>
        /// Bỏ qua câu mới nếu câu cũ vẫn đang đọc dở để tránh ngắt quãng câu nói trước.
        /// </summary>
        SkipNewIfPlaying
    }

    /// <summary>
    /// =========================================================================================
    /// KIẾN TRÚC ĐIỀU PHỐI ĐỒNG BỘ ÂM THANH THUYẾT MINH & GIẢM ÂM NỀN (AUDIO SYNC & DUCKING ENGINE)
    /// =========================================================================================
    /// 
    /// 1. VÒNG LẶP ĐỒNG BỘ THEO DÒNG THỜI GIAN (TIMELINE SYNC LOOP):
    ///    - LibVLC phát tín hiệu thời gian (TimeChanged) với tần suất cao (khoảng 250ms/lần).
    ///    - Hàm ProcessClock nhận currentTime, xác định câu phụ đề tương ứng trong SubtitleTrack.
    ///    - Cơ chế Chốt chặn đơn kích hoạt (Single-Trigger Latching) thông qua biến `_lastPlayedIndex`:
    ///      Mỗi câu phụ đề chỉ được kích hoạt phát 1 lần duy nhất khi timeline bắt đầu chạm vào mốc thời gian,
    ///      ngăn chặn tuyệt đối hiện tượng phát lặp lại (re-trigger) âm thanh giữa chừng.
    /// 
    /// 2. BÙ TRỪ TỐC ĐỘ PHÁT ÂM THANH MỀM (SMOOTHED DYNAMIC SPEED COMPENSATION):
    ///    - Khi thời lượng tệp WAV thuyết minh dài hơn khoảng trống thời gian cho phép (availableSlot)
    ///      giữa 2 câu phụ đề liên tiếp, hệ thống áp dụng thuật toán làm mượt phi tuyến:
    ///      `smoothedRatio = ratio <= 1.08 ? ratio : 1.08 + (ratio - 1.08) * 0.35`
    ///      và kẹp trong ngưỡng an toàn `[1.0x, 1.18x]`.
    ///    - Nhờ đó, câu thoại được đọc vừa khít khung hình mà vẫn giữ ngữ điệu tự nhiên,
    ///      không bị méo tiếng hoặc gây hiệu ứng "chipmunk" (giọng sóc chuột) khó chịu.
    /// 
    /// 3. MÁY TRẠNG THÁI GIẢM ÂM NỀN (AUDIO DUCKING STATE MACHINE) & CƠ CHẾ BẢO VỆ KÉP (WATCHDOG):
    ///    - Khi bắt đầu phát thuyết minh: Âm lượng video gốc được hạ xuống mức DuckingVolumePercent (mặc định 20%).
    ///    - Khi câu thuyết minh kết thúc: Âm lượng gốc được phục hồi về mức ban đầu.
    ///    - Cơ chế Watchdog kép chống treo âm lượng:
    ///      + Kênh 1: Bắt sự kiện MediaEnded / MediaFailed của player âm thanh.
    ///      + Kênh 2: Kiểm tra đồng hồ thời gian thực (Wall-Clock) và mốc phát video (Video-Clock).
    ///        Nếu đã vượt quá thời lượng dự kiến + 2.0s mà player vẫn chưa bắn sự kiện kết thúc,
    ///        hệ thống tự động ép phục hồi âm lượng gốc để đảm bảo người xem không bị mất tiếng video.
    /// 
    /// 4. XỬ LÝ CHUYỂN ĐOẠN, TUA VIDEO (SEEK) VÀ CHỒNG LẤN PHỤ ĐỀ (OVERLAP):
    ///    - Khi người dùng tua video (Seek): Mốc thời gian thay đổi đột ngột làm lệch index,
    ///      hệ thống lập tức ngắt toàn bộ âm thanh đang phát, hủy trạng thái ducking và tái lập đồng bộ.
    ///    - Khi phụ đề chồng lấn (Overlap): Áp dụng chính sách linh hoạt StopPreviousAndPlayNew
    ///      (ngắt câu cũ phát câu mới) hoặc SkipNewIfPlaying (để câu cũ đọc xong mới xét tiếp).
    /// =========================================================================================
    /// </summary>
    public class AudioSyncEngine : IDisposable
    {
        private readonly IAudioPlayer _dubbingPlayer;
        private int _lastPlayedIndex = -1;
        private bool _isDucking = false;
        private int _originalVideoVolume = AppConstants.DefaultVideoVolumePercent;
        private bool _isAudioPaused = false;
        private bool _isPlayingAudio = false;
        private bool _isDisposed = false;
        private bool _isEnabled = true;

        private double _currentBaseSpeedRatio = 1.0;
        private DateTime _playbackStartWallClock = DateTime.MinValue;
        private TimeSpan _expectedPlaybackDuration = TimeSpan.Zero;

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_isEnabled != value)
                {
                    _isEnabled = value;
                    if (!_isEnabled)
                    {
                        StopCurrentAudio();
                        RestoreOriginalVideoVolume();
                        _lastPlayedIndex = -1;
                    }
                }
            }
        }

        private int _dubbingVolumePercent = AppConstants.DefaultDubbingVolumePercent;
        public int DubbingVolumePercent
        {
            get => _dubbingVolumePercent;
            set
            {
                _dubbingVolumePercent = Math.Clamp(value, 0, 100);
                try
                {
                    _dubbingPlayer.Volume = _dubbingVolumePercent / 100.0;
                }
                catch (Exception ex)
                {
                    SafeDiagnosticLogger.Debug($"Lỗi đặt Volume cho DubbingPlayer: {_dubbingVolumePercent}", ex);
                }
            }
        }

        public bool EnableAudioDucking { get; set; } = false;
        public int DuckingVolumePercent { get; set; } = AppConstants.DefaultDuckingVolumePercent;

        public SubtitleOverlapPolicy OverlapPolicy { get; set; } = SubtitleOverlapPolicy.StopPreviousAndPlayNew;

        public double PlaybackRate { get; private set; } = 1.0;

        public bool IsDucking => _isDucking;
        public bool IsAudioPaused => _isAudioPaused;
        public bool IsPlayingAudio => _isPlayingAudio;
        public int LastPlayedIndex => _lastPlayedIndex;

        public Action<int>? SetVideoVolumeCallback { get; set; }
        public Action<string, SubtitleItem?>? StatusCallback { get; set; }

        public AudioSyncEngine(IAudioPlayer audioPlayer)
        {
            _dubbingPlayer = audioPlayer ?? throw new ArgumentNullException(nameof(audioPlayer));
            _dubbingPlayer.MediaEnded += DubbingPlayer_MediaEnded;
            _dubbingPlayer.MediaFailed += DubbingPlayer_MediaFailed;
        }

        private void DubbingPlayer_MediaEnded(object? sender, EventArgs e)
        {
            _isPlayingAudio = false;
            _isAudioPaused = false;
            RestoreOriginalVideoVolume();
        }

        private void DubbingPlayer_MediaFailed(object? sender, Exception ex)
        {
            _isPlayingAudio = false;
            _isAudioPaused = false;
            RestoreOriginalVideoVolume();
            StatusCallback?.Invoke($"Lỗi phát âm thanh thuyết minh: {ex?.Message ?? "Tệp hỏng hoặc không hỗ trợ"}", null);
        }

        public void SetPlaybackRate(double rate)
        {
            PlaybackRate = Math.Clamp(rate, 0.25, 3.0);
            if (_isPlayingAudio)
            {
                try
                {
                    double effectiveSpeed = Math.Clamp(_currentBaseSpeedRatio * PlaybackRate, 0.5, 3.0);
                    _dubbingPlayer.SpeedRatio = Math.Round(effectiveSpeed, 2);
                }
                catch (Exception ex)
                {
                    SafeDiagnosticLogger.Debug("Lỗi cập nhật SpeedRatio khi thay đổi tốc độ phát", ex);
                }
            }
        }

        /// <summary>
        /// Xử lý nhịp đồng hồ thời gian video phát. Được gọi định kỳ khi timeline video di chuyển.
        /// </summary>
        public void ProcessClock(TimeSpan currentTime, SubtitleTrack? track, int currentVideoVolume)
        {
            if (_isDisposed) return;

            if (!IsEnabled || track == null || track.Count == 0)
            {
                if (_isDucking || _isPlayingAudio)
                {
                    StopCurrentAudio();
                    RestoreOriginalVideoVolume();
                }
                return;
            }

            var item = track.GetItemAtTime(currentTime);
            if (item != null)
            {
                // Chỉ kích hoạt một lần duy nhất cho mỗi câu khi timeline chạm vào
                if (item.Index != _lastPlayedIndex)
                {
                    // Kiểm tra tệp âm thanh có tồn tại và hợp lệ không
                    if (string.IsNullOrEmpty(item.AudioFilePath) || !File.Exists(item.AudioFilePath))
                    {
                        _lastPlayedIndex = item.Index;
                        StatusCallback?.Invoke($"Thiếu tệp âm thanh cho câu #{item.Index}", item);

                        // Nếu câu trước đó đã hết và đang ducking mà câu này không có audio -> phục hồi volume
                        if (_isDucking && !_isPlayingAudio)
                        {
                            RestoreOriginalVideoVolume();
                        }
                        return;
                    }

                    // Xử lý chính sách chồng lấn phụ đề (Overlap Policy) nếu câu trước vẫn đang phát
                    if (_isPlayingAudio)
                    {
                        if (OverlapPolicy == SubtitleOverlapPolicy.SkipNewIfPlaying)
                        {
                            _lastPlayedIndex = item.Index;
                            StatusCallback?.Invoke($"Bỏ qua câu #{item.Index} do câu trước vẫn đang phát", item);
                            return;
                        }
                        else
                        {
                            // StopPreviousAndPlayNew: Ngắt câu cũ và đóng player để phát ngay câu mới
                            StopCurrentAudio();
                        }
                    }

                    _lastPlayedIndex = item.Index;
                    _isAudioPaused = false;

                    // Kích hoạt Audio Ducking nếu bật tính năng này
                    if (EnableAudioDucking && !_isDucking)
                    {
                        _originalVideoVolume = currentVideoVolume > 0 ? currentVideoVolume : AppConstants.DefaultVideoVolumePercent;
                        int duckedVolume = (int)(_originalVideoVolume * (DuckingVolumePercent / 100.0));
                        SetVideoVolumeCallback?.Invoke(duckedVolume);
                        _isDucking = true;
                    }

                    // Tự động tinh chỉnh tốc độ phát (SpeedRatio) để âm thanh vừa khớp với khoảng thời gian phụ đề
                    try
                    {
                        var audioDuration = WavAudioHelper.GetWavDuration(item.AudioFilePath);
                        var nextItem = track.GetNextItem(item);
                        var availableSlot = WavAudioHelper.GetAvailableSlot(item, nextItem);

                        double baseRatio = 1.0;
                        if (audioDuration > TimeSpan.Zero && availableSlot > TimeSpan.Zero && audioDuration > availableSlot)
                        {
                            double targetSec = Math.Max(0.8, availableSlot.TotalSeconds - 0.1);
                            double ratio = audioDuration.TotalSeconds / targetSec;
                            // Thuật toán làm mượt tăng tốc phát: tối đa 1.18x để giữ giọng đọc êm tai và rõ ràng
                            double smoothedRatio = ratio <= 1.08 ? ratio : 1.08 + (ratio - 1.08) * 0.35;
                            baseRatio = Math.Clamp(Math.Round(smoothedRatio, 2), 1.0, AppConstants.MaxSpeechSpeedSmoothingRatio);
                        }

                        _currentBaseSpeedRatio = baseRatio;
                        double effectiveSpeed = Math.Clamp(baseRatio * PlaybackRate, 0.5, 3.0);
                        _dubbingPlayer.SpeedRatio = Math.Round(effectiveSpeed, 2);

                        _dubbingPlayer.Open(Path.GetFullPath(item.AudioFilePath));
                        _dubbingPlayer.Volume = Math.Clamp(DubbingVolumePercent / 100.0, 0.0, 1.0);
                        _dubbingPlayer.Play();
                        _isPlayingAudio = true;
                        _playbackStartWallClock = DateTime.UtcNow;
                        _expectedPlaybackDuration = audioDuration > TimeSpan.Zero
                            ? audioDuration
                            : (item.EndTime > item.StartTime ? item.EndTime - item.StartTime : TimeSpan.FromSeconds(2.0));
                    }
                    catch (Exception ex)
                    {
                        _isPlayingAudio = false;
                        RestoreOriginalVideoVolume();
                        StatusCallback?.Invoke($"Lỗi đọc file âm thanh câu #{item.Index}: {ex.Message}", item);
                    }
                }
            }
            else
            {
                // Khi timeline nằm ở khoảng trống giữa các câu:
                // KHÔNG ngắt cụt audio đang đọc nếu câu tiếp theo chưa tới, để tránh mất nội dung cuối câu.
                // Sự kiện MediaEnded sẽ tự động phục hồi âm lượng video gốc khi câu thuyết minh đọc xong.
                // Cơ chế Watchdog an toàn: Tự động phục hồi âm lượng nếu đã quá thời lượng dự kiến
                if (_isDucking)
                {
                    if (!_isPlayingAudio)
                    {
                        RestoreOriginalVideoVolume();
                    }
                    else if (_lastPlayedIndex > 0 && _lastPlayedIndex <= track.Items.Count)
                    {
                        var lastItem = track.Items[_lastPlayedIndex - 1];
                        bool videoTimePast = currentTime > lastItem.EndTime + TimeSpan.FromSeconds(3.0);
                        bool wallClockPast = _playbackStartWallClock != DateTime.MinValue &&
                            DateTime.UtcNow > _playbackStartWallClock + _expectedPlaybackDuration + TimeSpan.FromSeconds(2.0);

                        if (videoTimePast || wallClockPast)
                        {
                            StopCurrentAudio();
                            RestoreOriginalVideoVolume();
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Xử lý khi người dùng thực hiện tua video (Seek timeline).
        /// </summary>
        public void OnSeek(TimeSpan newTime, SubtitleTrack? track)
        {
            // Tua video: Lập tức dừng mọi âm thanh đang phát để tránh phát lệch mốc thời gian
            StopCurrentAudio();
            RestoreOriginalVideoVolume();

            // Nếu vị trí tua tới nằm trong một câu phụ đề, không phát lại ngay nếu câu đó vừa được phát,
            // trừ khi mốc thời gian tua nằm trước mốc bắt đầu của câu.
            if (track != null)
            {
                var item = track.GetItemAtTime(newTime);
                if (item == null || newTime < item.StartTime)
                {
                    _lastPlayedIndex = -1;
                }
            }
            else
            {
                _lastPlayedIndex = -1;
            }
        }

        public void OnPause()
        {
            if (_isPlayingAudio)
            {
                _isAudioPaused = true;
                try
                {
                    _dubbingPlayer.Pause();
                }
                catch (Exception ex)
                {
                    SafeDiagnosticLogger.Debug("Lỗi tạm dừng DubbingPlayer", ex);
                }
            }
        }

        public void OnResume()
        {
            if (_isAudioPaused)
            {
                _isAudioPaused = false;
                try
                {
                    _dubbingPlayer.Play();
                    _isPlayingAudio = true;
                }
                catch (Exception ex)
                {
                    SafeDiagnosticLogger.Warning("Lỗi phát tiếp DubbingPlayer sau Pause", ex);
                    _isPlayingAudio = false;
                    RestoreOriginalVideoVolume();
                }
            }
        }

        public void OnStop()
        {
            _isAudioPaused = false;
            StopCurrentAudio();
            RestoreOriginalVideoVolume();
            _lastPlayedIndex = -1;
        }

        public void StopCurrentAudio()
        {
            try
            {
                _isPlayingAudio = false;
                _isAudioPaused = false;
                _dubbingPlayer.Stop();
                _dubbingPlayer.Close();
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Debug("Lỗi dừng hoặc đóng DubbingPlayer", ex);
            }
        }

        public void RestoreOriginalVideoVolume()
        {
            if (_isDucking)
            {
                _isDucking = false;
                SetVideoVolumeCallback?.Invoke(_originalVideoVolume);
            }
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;

            StopCurrentAudio();
            RestoreOriginalVideoVolume();

            _dubbingPlayer.MediaEnded -= DubbingPlayer_MediaEnded;
            _dubbingPlayer.MediaFailed -= DubbingPlayer_MediaFailed;
            _dubbingPlayer.Dispose();
        }
    }
}
