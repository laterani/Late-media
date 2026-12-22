using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LibVLCSharp.Shared;
using Microsoft.Win32;
using VietDub.Core.Common;
using VietDub.Core.Exceptions;
using VietDub.Core.Models;
using VietDub.Core.Services;
using VietDub.WPF.Services;
using VlcMediaPlayer = LibVLCSharp.Shared.MediaPlayer;
using AppSubtitleTrack = VietDub.Core.Models.SubtitleTrack;

namespace VietDub.WPF
{
    public enum ToastType
    {
        Info,
        Success,
        Warning,
        Error
    }

    public partial class MainWindow : Window
    {
        private LibVLC? _libVLC;
        private VlcMediaPlayer? _mediaPlayer;

        private readonly AppSubtitleTrack _subtitleTrack = new();
        private readonly ObservableCollection<SubtitleItem> _subtitlesObservable = new();
        private readonly TranslationService _translationService;
        private readonly ITranslationProvider _translationProvider;
        private readonly ITtsEngine _ttsEngine;
        private readonly TtsBatchService _ttsBatchService;
        private readonly AudioSyncEngine _syncEngine;
        private readonly DubbingPipelineService _pipelineService;
        private readonly System.Windows.Media.MediaPlayer _previewPlayer = new();
        private readonly VlcUpdateService _vlcUpdateService = new();

        private AppSettings _settings = new();

        public enum LoopMode
        {
            Off = 0,
            LoopAll = 1,
            LoopSubtitle = 2
        }

        private LoopMode _loopMode = LoopMode.Off;
        private SubtitleItem? _currentLoopSubItem = null;
        private int _isTimeChangedProcessing = 0;
        private bool _isSidebarExpanded = true;
        private bool _autoCollapsedSidebar = false;
        private bool _userManuallyToggledSidebar = false;
        private bool _showRemainingTime = false;
        private int _preMuteVideoVolume = 80;
        private bool _isVideoMuted = false;
        private int _preMuteDubbingVolume = 100;
        private bool _isDubbingMuted = false;

        private string _currentVideoPath = string.Empty;
        private string _currentSubtitlePath = string.Empty;
        private bool _isDraggingTimeline = false;
        private bool _isFullScreen = false;
        private bool _hasEnded = false;
        private WindowState _previousWindowState = WindowState.Normal;
        private WindowStyle _previousWindowStyle = WindowStyle.SingleBorderWindow;
        private CancellationTokenSource? _backgroundWorkerCts;
        private Task? _backgroundWorkerTask;
        private bool _isBackgroundWorkerPaused = false;
        private SubtitleOverlayWindow? _overlayWindow;
        private string? _lastPreviewTempFile;
        private bool _wasTopmostBeforeFullscreen = false;
        private ResizeMode _previousResizeMode = ResizeMode.CanResize;
        private readonly float[] _zoomLevels = new float[] { 0.5f, 0.75f, 1.0f, 1.25f, 1.5f, 2.0f };
        private Task? _playerInitTask;
        private bool _overlayEventsHooked = false;

        // Các dịch vụ nâng cao mới (Batch Queue, Glossary, Safe App Update)
        private BatchProcessingQueue? _batchQueue;
        private GlossaryPackage _currentGlossaryPackage = new();
        private readonly SafeAppUpdateService _appUpdateService = new();

        // Quản lý Undo / Redo và chỉnh sửa phụ đề
        private readonly Stack<List<SubtitleItem>> _undoStack = new();
        private readonly Stack<List<SubtitleItem>> _redoStack = new();
        private const int MaxUndoSteps = 50;
        private List<SubtitleItem>? _preEditSnapshot;

        // Quản lý Tìm kiếm & Thay thế
        private int _findMatchIndex = -1;
        private readonly List<int> _findMatches = new();

        // Cơ chế tự động ẩn thanh điều khiển khi toàn màn hình sau 5 giây không tương tác
        private readonly System.Windows.Threading.DispatcherTimer _fullScreenAutoHideTimer;
        // Bộ đếm tự động ẩn API Key sau 15 giây hiển thị để bảo vệ an toàn
        private readonly System.Windows.Threading.DispatcherTimer _apiKeyAutoHideTimer;
        // Bộ đếm thông báo Toast trên màn hình
        private System.Windows.Threading.DispatcherTimer? _toastTimer;
        private Action? _toastActionCallback;
        private POINT _lastMouseScreenPos;
        private bool _isCursorHidden = false;

        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_MBUTTONDOWN = 0x0207;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int ShowCursor(bool bShow);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        public MainWindow()
        {
            // Dùng lại cấu hình đã nạp từ App.OnStartup để tránh đọc file & giải mã DPAPI 2 lần
            _settings = App.InitialSettings ?? SecureStorage.LoadSettings();
            _translationProvider = new OpenAICompatibleProvider();
            _translationService = new TranslationService(_translationProvider);
            _ttsEngine = new PiperTtsEngine();
            _ttsBatchService = new TtsBatchService(_ttsEngine);
            _syncEngine = new AudioSyncEngine(new WpfAudioPlayer());
            _pipelineService = new DubbingPipelineService(_translationProvider, _ttsEngine);

            // Khởi tạo bộ đếm tự ẩn thanh điều khiển (5 giây)
            _fullScreenAutoHideTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            _fullScreenAutoHideTimer.Tick += FullScreenAutoHideTimer_Tick;

            // Khởi tạo bộ đếm tự động ẩn API Key sau 15 giây
            _apiKeyAutoHideTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(15)
            };
            _apiKeyAutoHideTimer.Tick += (s, e) => HideApiKeyPlain();

            InitializeComponent();

            _batchQueue = new BatchProcessingQueue(_pipelineService);
            ProviderProfileManager.EnsureProfilesInitialized(_settings);

            DgSubtitles.ItemsSource = _subtitlesObservable;

            // Kết nối callback điều khiển âm lượng của LibVLC cho Audio Ducking
            _syncEngine.SetVideoVolumeCallback = duckedVol =>
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    if (_mediaPlayer != null)
                    {
                        _mediaPlayer.Volume = duckedVol;
                    }
                }));
            };

            _syncEngine.StatusCallback = (msg, item) =>
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    TxtStatus.Text = msg;
                }));
            };

            Loaded += MainWindow_Loaded;
            KeyDown += MainWindow_KeyDown;
            MouseMove += MainWindow_MouseMove;
            PreviewMouseDown += MainWindow_PreviewMouseDown;
            Deactivated += (s, e) =>
            {
                ShowCursorVisual();
                HideApiKeyPlain();
            };

            // Lắng nghe thông điệp hệ thống để phát hiện tương tác kể cả khi chuột nằm trên Win32 HWND của VLC
            System.Windows.Interop.ComponentDispatcher.ThreadFilterMessage += ComponentDispatcher_ThreadFilterMessage;
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                // 1. Nạp UI nhanh ngay lập tức để cửa sổ hiển thị tức thì (không bị đơ/chậm)
                LoadSettingsToUI();
                UpdateResponsiveLayout();
                CheckAndPromptResumeSession();
                UpdateWorkflowState();
                UpdateTimelinePreview();

                // Đăng ký sự kiện co giãn cho overlay (chỉ tạo cửa sổ overlay khi mở video)
                HookWindowBoundsEvents();

                // 2. Khởi tạo LibVLC, quét Cache, Voices và trạng thái mạng ở luồng nền song song
                _playerInitTask = InitializePlayerAsync();
                _ = PopulateVoiceListAsync();
                _ = UpdateCacheStatsUIAsync();
                _ = UpdateOfflineStatusUiAsync();

                await _playerInitTask;

                if (_settings.AutoCheckVlcUpdates)
                {
                    _ = CheckVlcUpdateSilentlyAsync();
                }
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Error("Lỗi khởi tạo trong MainWindow_Loaded", ex);
            }
        }

        private void HookWindowBoundsEvents()
        {
            if (_overlayEventsHooked) return;
            _overlayEventsHooked = true;

            LocationChanged += (s, e) => UpdateOverlayBounds();
            SizeChanged += (s, e) =>
            {
                UpdateResponsiveLayout();
                UpdateOverlayBounds();
            };
            StateChanged += (s, e) =>
            {
                UpdateResponsiveLayout();
                UpdateOverlayBounds();
            };
            IsVisibleChanged += (s, e) => UpdateOverlayBounds();
            VlcVideoView.SizeChanged += (s, e) => UpdateOverlayBounds();
        }

        private void InitializeSubtitleOverlay()
        {
            if (_overlayWindow != null) return;
            try
            {
                _overlayWindow = new SubtitleOverlayWindow
                {
                    Owner = this
                };
                _overlayWindow.Show();
                UpdateOverlayBounds();
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Warning("Lỗi khởi tạo cửa sổ Overlay phụ đề", ex);
            }
        }

        public void UpdateOverlayBounds()
        {
            if (_overlayWindow == null || !IsLoaded || VlcVideoView == null) return;

            if (!IsVisible || !VlcVideoView.IsVisible || WindowState == WindowState.Minimized)
            {
                _overlayWindow.Hide();
                return;
            }

            try
            {
                Point screenPoint = VlcVideoView.PointToScreen(new Point(0, 0));
                var source = PresentationSource.FromVisual(this);
                if (source?.CompositionTarget != null)
                {
                    double dpiX = source.CompositionTarget.TransformToDevice.M11;
                    double dpiY = source.CompositionTarget.TransformToDevice.M22;

                    _overlayWindow.Left = screenPoint.X / dpiX;
                    _overlayWindow.Top = screenPoint.Y / dpiY;
                    _overlayWindow.Width = Math.Max(10, VlcVideoView.ActualWidth);
                    _overlayWindow.Height = Math.Max(10, VlcVideoView.ActualHeight);
                }

                if (!_overlayWindow.IsVisible)
                {
                    _overlayWindow.Show();
                }

                _overlayWindow.Topmost = _isFullScreen || Topmost;
            }
            catch
            {
                // Xảy ra khi cửa sổ chưa được render xong hoặc đang minimize
            }
        }

        private Task<(LibVLC lib, VlcMediaPlayer mp)>? _playerCoreInitTask;
        private readonly object _playerInitSync = new();
        private bool _isClosingOrClosed = false;

        private Task<(LibVLC lib, VlcMediaPlayer mp)> GetOrStartCoreInitTask()
        {
            lock (_playerInitSync)
            {
                return _playerCoreInitTask ??= Task.Run(() =>
                {
                    App.EnsureLibVlcCoreInitialized();
                    var lib = new LibVLC("--no-sub-autodetect-file");
                    var mp = new VlcMediaPlayer(lib);
                    return (lib, mp);
                });
            }
        }

        private async Task InitializePlayerAsync()
        {
            if (_libVLC != null && _mediaPlayer != null) return;
            try
            {
                // Khởi tạo native LibVLC trên background thread để giao diện mở lên tức thì
                var (vlc, player) = await GetOrStartCoreInitTask();
                if (_isClosingOrClosed)
                {
                    try { player.Dispose(); } catch { }
                    try { vlc.Dispose(); } catch { }
                    return;
                }
                if (_libVLC != null && _mediaPlayer != null) return;

                _libVLC = vlc;
                _mediaPlayer = player;
                VlcVideoView.MediaPlayer = _mediaPlayer;

                _mediaPlayer.TimeChanged += MediaPlayer_TimeChanged;
                _mediaPlayer.LengthChanged += MediaPlayer_LengthChanged;
                _mediaPlayer.Playing += MediaPlayer_Playing;
                _mediaPlayer.Paused += MediaPlayer_Paused;
                _mediaPlayer.EndReached += MediaPlayer_EndReached;

                _mediaPlayer.Volume = (int)SliderVolume.Value;
            }
            catch (Exception ex)
            {
                ShowActionableErrorDialog(
                    "Không thể khởi tạo trình phát video LibVLC",
                    ex.Message,
                    "1. Hãy đảm bảo thư mục ứng dụng có chứa thư mục 'libvlc\\win-x64' với các tệp libvlc.dll, libvlccore.dll và thư mục plugins.\n2. Cài đặt 'Visual C++ Redistributable 2015-2022 x64' từ trang web Microsoft nếu máy chưa cài.\n3. Khởi động lại ứng dụng hoặc kiểm tra cập nhật VLC từ menu Hệ thống.");
            }
        }

        private void EnsurePlayerInitializedSync()
        {
            if (_libVLC != null && _mediaPlayer != null) return;
            try
            {
                var (vlc, player) = GetOrStartCoreInitTask().GetAwaiter().GetResult();
                if (_isClosingOrClosed)
                {
                    try { player.Dispose(); } catch { }
                    try { vlc.Dispose(); } catch { }
                    return;
                }
                if (_libVLC != null && _mediaPlayer != null) return;

                _libVLC = vlc;
                _mediaPlayer = player;
                VlcVideoView.MediaPlayer = _mediaPlayer;

                _mediaPlayer.TimeChanged += MediaPlayer_TimeChanged;
                _mediaPlayer.LengthChanged += MediaPlayer_LengthChanged;
                _mediaPlayer.Playing += MediaPlayer_Playing;
                _mediaPlayer.Paused += MediaPlayer_Paused;
                _mediaPlayer.EndReached += MediaPlayer_EndReached;

                _mediaPlayer.Volume = (int)SliderVolume.Value;
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Error("Lỗi khởi tạo đồng bộ LibVLC", ex);
            }
        }

        private void LoadSettingsToUI()
        {
            TxtApiBaseUrl.Text = _settings.BaseUrl;
            PbApiKey.Password = _settings.ApiKey;
            TxtApiKeyPlain.Text = _settings.ApiKey;
            CboModels.Text = _settings.SelectedModel;
            SliderBatchSize.Value = _settings.BatchSize;
            SliderSpeechRate.Value = _settings.SpeechRate;
            ChkAutoFitSpeechRate.IsChecked = _settings.AutoFitSpeechRate;
            SliderMaxAutoSpeed.Value = _settings.MaxAutoSpeechRate;
            if (TxtMaxAutoSpeed != null) TxtMaxAutoSpeed.Text = $"{_settings.MaxAutoSpeechRate:0.00}x";
            if (PanelMaxAutoSpeed != null) PanelMaxAutoSpeed.Visibility = _settings.AutoFitSpeechRate ? Visibility.Visible : Visibility.Collapsed;
            SliderDubbingVolume.Value = _settings.DubbingVolumePercent;
            if (SliderDubbingQuick != null) SliderDubbingQuick.Value = _settings.DubbingVolumePercent;
            if (TxtDubbingQuick != null) TxtDubbingQuick.Text = $"{_settings.DubbingVolumePercent}%";
            if (TxtDubbingVolume != null) TxtDubbingVolume.Text = $"{_settings.DubbingVolumePercent}%";

            ChkEnableDucking.IsChecked = _settings.EnableAudioDucking;
            if (PanelDuckingSlider != null)
            {
                PanelDuckingSlider.Visibility = _settings.EnableAudioDucking ? Visibility.Visible : Visibility.Collapsed;
            }

            SliderDucking.Value = _settings.OriginalAudioVolumePercent;
            SliderFontSize.Value = _settings.SubtitleFontSize;
            TxtVietnameseSubtitle.FontSize = _settings.SubtitleFontSize;

            // Nạp cấu hình vào Sync Engine
            _syncEngine.DubbingVolumePercent = _settings.DubbingVolumePercent;
            _syncEngine.EnableAudioDucking = _settings.EnableAudioDucking;
            _syncEngine.DuckingVolumePercent = _settings.OriginalAudioVolumePercent;
            _syncEngine.IsEnabled = ChkEnableDubbing.IsChecked == true;
            if (SliderDubbingQuick != null) SliderDubbingQuick.IsEnabled = _syncEngine.IsEnabled;

            // Nạp chế độ phụ đề
            CboSubtitleMode.SelectedIndex = (int)_settings.SubtitleMode;

            // Nạp cấu hình cập nhật VLC
            ChkAutoCheckVlc.IsChecked = _settings.AutoCheckVlcUpdates;
            string detectedVlc = VlcUpdateService.DetectCurrentVlcVersion(_settings.CurrentVlcVersion);
            TxtVlcVersionStatus.Text = $"Phiên bản hiện tại: v{detectedVlc}";
            BtnCheckVlcUpdate.Content = $"🔄 VLC v{detectedVlc}";

            // Nạp cấu hình Dịch thuật nâng cao & TTS
            if (TxtGlossary != null) TxtGlossary.Text = _settings.GlossaryTerms ?? "";
            if (ChkPreserveProperNouns != null) ChkPreserveProperNouns.IsChecked = _settings.PreserveProperNouns;
            if (SliderPitch != null)
            {
                SliderPitch.Value = _settings.Pitch > 0 ? _settings.Pitch : 1.0;
                if (TxtPitch != null) TxtPitch.Text = $"{SliderPitch.Value:0.00}x";
            }
            if (ChkAutoSplitLongSentences != null) ChkAutoSplitLongSentences.IsChecked = _settings.AutoSplitLongSentences;

            // Prompt template
            if (CboPromptTemplate != null)
            {
                string tpl = _settings.PromptTemplate ?? "movie";
                bool matched = false;
                for (int i = 0; i < CboPromptTemplate.Items.Count; i++)
                {
                    if (CboPromptTemplate.Items[i] is ComboBoxItem cbo && (string)cbo.Tag == tpl)
                    {
                        CboPromptTemplate.SelectedIndex = i;
                        matched = true;
                        break;
                    }
                }
                if (!matched)
                {
                    // Tùy chỉnh cá nhân
                    CboPromptTemplate.SelectedIndex = CboPromptTemplate.Items.Count - 1;
                    if (TxtCustomPromptTemplate != null)
                    {
                        TxtCustomPromptTemplate.Text = tpl;
                        TxtCustomPromptTemplate.Visibility = Visibility.Visible;
                    }
                }
            }

            // Danh sách giọng đọc Piper sẽ được quét bất đồng bộ sau khi mở cửa sổ
            if (TxtVlcVersionStatus != null)
            {
                TxtVlcVersionStatus.Text = $"Phiên bản hiện tại: v{_settings.CurrentVlcVersion}";
            }

            // Nạp cấu hình chủ đề giao diện (Dark / Light)
            bool isDarkTheme = !string.Equals(_settings.AppTheme, "Light", StringComparison.OrdinalIgnoreCase);
            if (CboThemeSelector != null)
            {
                CboThemeSelector.SelectedIndex = isDarkTheme ? 0 : 1;
            }
            if (BtnToggleTheme != null)
            {
                BtnToggleTheme.Content = isDarkTheme ? "🌙" : "☀️";
            }

            // Kiểm tra trạng thái giải mã API Key
            if (_settings.DecryptionFailed)
            {
                TxtApiTestResult.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                TxtApiTestResult.Text = "⚠️ Cảnh báo: Không thể giải mã khóa API đã lưu trước đó (do tài khoản Windows khác hoặc file thay đổi). Vui lòng dán lại API Key.";
                TxtStatus.Text = "Cần dán lại API Key (không thể giải mã key cũ).";
                Dispatcher.InvokeAsync(async () =>
                {
                    await Task.Delay(500);
                    ShowActionableErrorDialog(
                        "Không thể giải mã khóa API đã lưu (DPAPI)",
                        "Khóa API trước đó được mã hóa bằng DPAPI theo tài khoản Windows. Sự cố có thể xảy ra khi bạn đăng nhập bằng một tài khoản Windows khác hoặc tệp cấu hình bảo mật bị thay đổi.",
                        "1. Mở tab '⚙️ Cài Đặt API' ở thanh bên phải.\n2. Dán lại API Key của bạn.\n3. Bấm '💾 Lưu Cài Đặt' để hệ thống mã hóa lại an toàn.");
                });
            }
        }

        private void SaveUIToSettings()
        {
            _settings.BaseUrl = TxtApiBaseUrl.Text.Trim();
            _settings.ApiKey = TxtApiKeyPlain.Visibility == Visibility.Visible ? TxtApiKeyPlain.Text : PbApiKey.Password;
            _settings.SelectedModel = CboModels.Text.Trim();
            _settings.BatchSize = (int)SliderBatchSize.Value;
            _settings.SpeechRate = Math.Round(SliderSpeechRate.Value, 2);
            _settings.AutoFitSpeechRate = ChkAutoFitSpeechRate.IsChecked == true;
            _settings.MaxAutoSpeechRate = Math.Round(SliderMaxAutoSpeed.Value, 2);
            _settings.DubbingVolumePercent = (int)SliderDubbingVolume.Value;
            _settings.EnableAudioDucking = ChkEnableDucking.IsChecked == true;
            _settings.OriginalAudioVolumePercent = (int)SliderDucking.Value;
            _settings.SubtitleFontSize = (int)SliderFontSize.Value;
            _settings.SubtitleMode = (SubtitleDisplayMode)CboSubtitleMode.SelectedIndex;

            _syncEngine.DubbingVolumePercent = _settings.DubbingVolumePercent;
            _syncEngine.EnableAudioDucking = _settings.EnableAudioDucking;
            _syncEngine.DuckingVolumePercent = _settings.OriginalAudioVolumePercent;

            if (CboSourceLanguage.SelectedItem is ComboBoxItem item)
            {
                _settings.SourceLanguage = item.Content.ToString() ?? "Auto";
            }

            if (TxtGlossary != null)
            {
                _settings.GlossaryTerms = TxtGlossary.Text.Trim();
            }

            if (ChkPreserveProperNouns != null)
            {
                _settings.PreserveProperNouns = ChkPreserveProperNouns.IsChecked == true;
            }

            if (SliderPitch != null)
            {
                _settings.Pitch = Math.Round(SliderPitch.Value, 2);
            }

            if (ChkAutoSplitLongSentences != null)
            {
                _settings.AutoSplitLongSentences = ChkAutoSplitLongSentences.IsChecked == true;
            }

            if (CboPromptTemplate?.SelectedItem is ComboBoxItem tplItem && tplItem.Tag is string tag)
            {
                if (tag == "custom" && TxtCustomPromptTemplate != null)
                {
                    _settings.PromptTemplate = TxtCustomPromptTemplate.Text.Trim();
                }
                else
                {
                    _settings.PromptTemplate = tag;
                }
            }

            if (CboVoices?.SelectedItem is ComboBoxItem voiceItem && voiceItem.Tag is string voiceTag)
            {
                _settings.SelectedVoice = voiceTag;
            }

            if (ChkLogSubtitleContent != null) _settings.LogSubtitleContent = ChkLogSubtitleContent.IsChecked == true;
            if (ChkForceOfflineMode != null) _settings.ForceOfflineMode = ChkForceOfflineMode.IsChecked == true;

            // Cập nhật profile tương ứng trong ProviderProfileManager
            ProviderProfileManager.EnsureProfilesInitialized(_settings);
            var activeProfile = ProviderProfileManager.GetActiveProfile(_settings);
            if (activeProfile != null)
            {
                activeProfile.BaseUrl = _settings.BaseUrl;
                activeProfile.Model = _settings.SelectedModel;
                activeProfile.ApiKey = _settings.ApiKey;
                activeProfile.EncryptedApiKey = ProviderProfileManager.ProtectApiKey(_settings.ApiKey, activeProfile.Id);
                activeProfile.RequestDelayMs = _settings.RequestDelayMs;
            }

            SecureStorage.SaveSettings(_settings);
        }

        #region Media Player Events

        private void MediaPlayer_TimeChanged(object? sender, MediaPlayerTimeChangedEventArgs e)
        {
            // Throttling: Nếu tác vụ cập nhật UI trước đó chưa hoàn thành, bỏ qua tick này
            // để tránh dồn ứ hàng đợi UI và không chặn luồng gốc của LibVLC
            if (Interlocked.CompareExchange(ref _isTimeChangedProcessing, 1, 0) != 0)
            {
                return;
            }

            long timeMs = e.Time;

            try
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    try
                    {
                        if (_mediaPlayer == null || !IsLoaded) return;

                        if (!_isDraggingTimeline && _mediaPlayer.Length > 0)
                        {
                            double progress = (double)timeMs / _mediaPlayer.Length * 1000.0;
                            SliderTimeline.Value = progress;
                        }

                        var currentTs = TimeSpan.FromMilliseconds(timeMs);
                        UpdateTimeDisplay(currentTs);

                        // Lặp câu phụ đề nếu đang bật chế độ LoopSubtitle
                        if (_loopMode == LoopMode.LoopSubtitle && _subtitleTrack.Count > 0)
                        {
                            if (_currentLoopSubItem == null)
                            {
                                _currentLoopSubItem = _subtitleTrack.GetItemAtTime(currentTs);
                            }
                            else if (currentTs > _currentLoopSubItem.EndTime + TimeSpan.FromMilliseconds(250) && _mediaPlayer != null)
                            {
                                long startMs = (long)_currentLoopSubItem.StartTime.TotalMilliseconds;
                                _mediaPlayer.Time = startMs;
                                _syncEngine.OnSeek(_currentLoopSubItem.StartTime, _subtitleTrack);
                                return;
                            }
                        }

                        // 1. Cập nhật Subtitle Overlay theo thời gian
                        UpdateSubtitleOverlay(currentTs);

                        // 2. Kích hoạt Audio Sync Engine phát câu thuyết minh đồng bộ theo thời gian
                        _syncEngine.ProcessClock(currentTs, _subtitleTrack, (int)SliderVolume.Value);
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _isTimeChangedProcessing, 0);
                    }
                }));
            }
            catch
            {
                Interlocked.Exchange(ref _isTimeChangedProcessing, 0);
            }
        }

        private void MediaPlayer_LengthChanged(object? sender, MediaPlayerLengthChangedEventArgs e)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                if (_mediaPlayer != null && IsLoaded)
                {
                    UpdateTimeDisplay(TimeSpan.FromMilliseconds(_mediaPlayer.Time));
                }
            }));
        }

        private void UpdateTimeDisplay(TimeSpan currentTs)
        {
            TxtCurrentTime.Text = FormatTime(currentTs);
            if (_mediaPlayer != null && _mediaPlayer.Length > 0)
            {
                if (_showRemainingTime)
                {
                    long remainingMs = Math.Max(0, _mediaPlayer.Length - (long)currentTs.TotalMilliseconds);
                    TxtTotalTime.Text = $"-{FormatTime(TimeSpan.FromMilliseconds(remainingMs))}";
                }
                else
                {
                    TxtTotalTime.Text = FormatTime(TimeSpan.FromMilliseconds(_mediaPlayer.Length));
                }
            }
        }

        private void MediaPlayer_Playing(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                if (!IsLoaded) return;
                BtnPlayPause.Content = "⏸ Tạm dừng";
                AutomationProperties.SetName(BtnPlayPause, "Tạm dừng video (Phím Space)");
                TxtStatus.Text = "Đang phát video";
                _hasEnded = false;
                _mediaPlayer?.SetSpu(-1);
                _syncEngine.OnResume();
            }));
        }

        private void MediaPlayer_Paused(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                if (!IsLoaded) return;
                BtnPlayPause.Content = "▶ Tiếp tục";
                AutomationProperties.SetName(BtnPlayPause, "Tiếp tục phát video (Phím Space)");
                TxtStatus.Text = "Đã tạm dừng";
                _syncEngine.OnPause();
            }));
        }

        private void MediaPlayer_EndReached(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
            {
                if (!IsLoaded) return;
                if (_loopMode == LoopMode.LoopAll)
                {
                    ReplayFromBeginning();
                    return;
                }

                _hasEnded = true;
                BtnPlayPause.Content = "🔄 Phát lại";
                AutomationProperties.SetName(BtnPlayPause, "Phát lại video từ đầu (Phím Space)");
                SliderTimeline.Value = 0;
                TxtCurrentTime.Text = "00:00:00";
                TxtStatus.Text = "Đã xem hết video. Bấm 'Phát lại' để xem từ đầu.";
                BorderSubtitleOverlay.Visibility = Visibility.Collapsed;
                _overlayWindow?.HideSubtitle();
                _syncEngine.OnStop();
            }));
        }

        private static string FormatTime(TimeSpan ts)
        {
            return ts.TotalHours >= 1
                ? string.Format("{0:D2}:{1:D2}:{2:D2}", (int)ts.TotalHours, ts.Minutes, ts.Seconds)
                : string.Format("{0:D2}:{1:D2}", ts.Minutes, ts.Seconds);
        }

        private void UpdateSubtitleOverlay(TimeSpan currentTime)
        {
            if (_settings.SubtitleMode == SubtitleDisplayMode.Off || _subtitleTrack.Count == 0)
            {
                BorderSubtitleOverlay.Visibility = Visibility.Collapsed;
                _overlayWindow?.HideSubtitle();
                return;
            }

            var item = _subtitleTrack.GetItemAtTime(currentTime);
            if (item != null)
            {
                BorderSubtitleOverlay.Visibility = Visibility.Visible;
                string viText = !string.IsNullOrWhiteSpace(item.TranslatedText) ? item.TranslatedText : item.OriginalText;
                string origText = item.OriginalText;

                // Cập nhật lên Cửa sổ Overlay phụ đề nổi trên cùng (giải quyết triệt để vấn đề bị video che)
                _overlayWindow?.SetSubtitle(viText, origText, _settings.SubtitleMode, _settings.SubtitleFontSize);

                switch (_settings.SubtitleMode)
                {
                    case SubtitleDisplayMode.VietnameseOnly:
                        TxtVietnameseSubtitle.Text = viText;
                        TxtVietnameseSubtitle.FontSize = _settings.SubtitleFontSize;
                        TxtVietnameseSubtitle.Visibility = Visibility.Visible;
                        TxtOriginalSubtitle.Visibility = Visibility.Collapsed;
                        break;

                    case SubtitleDisplayMode.OriginalOnly:
                        TxtOriginalSubtitle.Text = origText;
                        TxtOriginalSubtitle.FontSize = _settings.SubtitleFontSize;
                        TxtOriginalSubtitle.Visibility = Visibility.Visible;
                        TxtVietnameseSubtitle.Visibility = Visibility.Collapsed;
                        break;

                    case SubtitleDisplayMode.Bilingual:
                        TxtVietnameseSubtitle.Text = viText;
                        TxtVietnameseSubtitle.FontSize = _settings.SubtitleFontSize;
                        TxtVietnameseSubtitle.Visibility = Visibility.Visible;

                        TxtOriginalSubtitle.Text = origText;
                        TxtOriginalSubtitle.FontSize = Math.Max(12, _settings.SubtitleFontSize - 8);
                        TxtOriginalSubtitle.Visibility = Visibility.Visible;
                        break;
                }
            }
            else
            {
                BorderSubtitleOverlay.Visibility = Visibility.Collapsed;
                _overlayWindow?.HideSubtitle();
            }
        }

        private void CboSubtitleMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CboSubtitleMode != null && IsLoaded)
            {
                _settings.SubtitleMode = (SubtitleDisplayMode)CboSubtitleMode.SelectedIndex;
                SecureStorage.SaveSettings(_settings);

                if (_mediaPlayer != null)
                {
                    UpdateSubtitleOverlay(TimeSpan.FromMilliseconds(_mediaPlayer.Time));
                }
            }
        }

        #endregion

        #region Open Media & Subtitles

        private void BtnOpenVideo_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Chọn tệp video để phát",
                Filter = "Tệp Video (*.mp4;*.mkv;*.avi;*.mov;*.wmv;*.webm;*.flv)|*.mp4;*.mkv;*.avi;*.mov;*.wmv;*.webm;*.flv|Tất cả tệp (*.*)|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                OpenVideoFile(dialog.FileName);
            }
        }

        private void OpenVideoFile(string filePath)
        {
            EnsurePlayerInitializedSync();
            InitializeSubtitleOverlay();

            if (!PathSecurityValidator.ValidateExistingFile(filePath, null, out string canonicalPath) || _mediaPlayer == null || _libVLC == null)
            {
                SafeDiagnosticLogger.Warning($"Tệp video không hợp lệ hoặc không tồn tại: {filePath}");
                return;
            }
            filePath = canonicalPath;

            _currentVideoPath = filePath;
            _hasEnded = false;
            _settings.LastOpenedVideoPath = filePath;
            SecureStorage.SaveSettings(_settings);
            TxtVideoTitle.Text = Path.GetFileName(filePath);
            BorderPlaceholder.Visibility = Visibility.Collapsed;

            // Nạp video vào LibVLC với option tắt phụ đề nội bộ để tránh hiện 2 phụ đề trùng lặp
            _mediaPlayer.Media?.Dispose();
            var media = new Media(_libVLC, filePath, FromType.FromPath);
            media.AddOption(":no-sub-autodetect-file");
            media.AddOption(":spu-track=-1");
            _mediaPlayer.Media = media;
            _mediaPlayer.Play();
            _mediaPlayer.SetSpu(-1);

            // Tự động tìm phụ đề cùng tên trong thư mục video nếu có
            string baseName = Path.Combine(Path.GetDirectoryName(filePath) ?? "", Path.GetFileNameWithoutExtension(filePath));
            string srtViPath = baseName + ".vi.srt";
            string srtStandardPath = baseName + ".srt";

            if (File.Exists(srtViPath))
            {
                LoadSubtitleFile(srtViPath);
            }
            else if (File.Exists(srtStandardPath))
            {
                LoadSubtitleFile(srtStandardPath);
            }

            // Tự nạp cache dự án cũ nếu có
            var loadRes = ProjectManager.LoadProjectState(filePath, _subtitleTrack, _settings.CustomCacheDirectory, _settings);
            if (loadRes.VideoModified)
            {
                TxtStatus.Text = "⚠️ Tệp video đã bị thay đổi kích thước/nội dung. Đang tạo bộ nhớ đệm mới.";
                MessageBox.Show(
                    "Tệp video này đã bị thay đổi kích thước hoặc nội dung kể từ lần xử lý trước.\n" +
                    "Late Media đã tạo bộ nhớ đệm mới để đảm bảo phụ đề và âm thanh không bị lệch thời gian.",
                    "Thông báo tệp video thay đổi",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            else if (loadRes.VoiceMismatch)
            {
                TxtStatus.Text = "Giọng đọc hiện tại khác với giọng đã lưu trong cache. Sẽ tạo lại thuyết minh với giọng mới.";
            }

            RefreshSubtitlesView();
            UpdateCacheStatsUI();

            TxtStatus.Text = $"Đã mở: {Path.GetFileName(filePath)}";
            UpdateWorkflowState();
            if (_subtitleTrack.Count > 0)
            {
                StartBackgroundWorkerLoop();
            }
        }

        private void BtnOpenSubtitle_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Chọn tệp phụ đề (SRT, WebVTT, ASS/SSA)",
                Filter = "Tất cả tệp phụ đề (*.srt;*.vtt;*.ass;*.ssa)|*.srt;*.vtt;*.ass;*.ssa|Phụ đề SubRip (*.srt)|*.srt|Phụ đề WebVTT (*.vtt)|*.vtt|Phụ đề ASS/SSA (*.ass;*.ssa)|*.ass;*.ssa|Tất cả tệp (*.*)|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                LoadSubtitleFile(dialog.FileName);
            }
        }

        private void LoadSubtitleFile(string filePath)
        {
            if (!PathSecurityValidator.ValidateExistingFile(filePath, null, out string canonicalPath))
            {
                SafeDiagnosticLogger.Warning($"Tệp phụ đề không hợp lệ hoặc không tồn tại: {filePath}");
                ShowToast("Tệp phụ đề không tồn tại hoặc đường dẫn không an toàn.", ToastType.Error);
                return;
            }
            filePath = canonicalPath;

            try
            {
                var parseResult = SubtitleParser.ParseFileWithDetails(filePath);
                _subtitleTrack.SetItems(parseResult.Items);
                _currentSubtitlePath = filePath;
                _settings.LastOpenedSubtitlePath = filePath;
                SecureStorage.SaveSettings(_settings);

                // Khôi phục bản dịch và trạng thái audio từ cache nếu có
                if (!string.IsNullOrEmpty(_currentVideoPath))
                {
                    var subRes = ProjectManager.LoadProjectState(_currentVideoPath, _subtitleTrack, _settings.CustomCacheDirectory, _settings, filePath);
                    if (subRes.SubtitlesModified)
                    {
                        TxtStatus.Text = "Tệp phụ đề đã được cập nhật nội dung. Đã đồng bộ lại các câu thay đổi.";
                    }
                    if (subRes.VoiceMismatch)
                    {
                        TxtStatus.Text = "Giọng đọc hiện tại khác với giọng đã lưu trong cache. Sẽ tạo lại thuyết minh với giọng mới.";
                    }
                }
                UpdateCacheStatsUI();

                // Nếu file phụ đề nạp vào là tiếng Việt (hoặc được dịch từ AI như Claude/ChatGPT):
                // Tự động gán TranslatedText = OriginalText cho các câu chưa có bản dịch
                bool isVietnameseFile = filePath.EndsWith(".vi.srt", StringComparison.OrdinalIgnoreCase) ||
                                        parseResult.Items.Any(i => SubtitleItem.ContainsVietnameseMarks(i.OriginalText));

                if (isVietnameseFile)
                {
                    foreach (var item in _subtitleTrack.Items)
                    {
                        if (string.IsNullOrWhiteSpace(item.TranslatedText))
                        {
                            item.TranslatedText = item.OriginalText;
                        }
                    }
                }

                RefreshSubtitlesView();
                string warningNote = parseResult.Warnings.Count > 0 ? $" ({parseResult.Warnings.Count} cảnh báo tự sửa)" : "";
                string overlapNote = parseResult.OverlapCount > 0 ? $" ({parseResult.OverlapCount} câu trùng lấn thời gian)" : "";

                TxtStatus.Text = isVietnameseFile
                    ? $"Đã nạp phụ đề tiếng Việt {parseResult.DetectedFormat} [{parseResult.DetectedEncoding}] ({parseResult.Items.Count} câu){warningNote}{overlapNote}. Tự động tạo thuyết minh..."
                    : $"Đã tải phụ đề {parseResult.DetectedFormat} [{parseResult.DetectedEncoding}]: {Path.GetFileName(filePath)} ({parseResult.Items.Count} câu){warningNote}{overlapNote}";

                StartBackgroundWorkerLoop();
            }
            catch (Exception ex)
            {
                ShowActionableErrorDialog(
                    "Lỗi khi đọc tệp phụ đề",
                    ex.Message,
                    "1. Kiểm tra lại đường dẫn tệp xem tệp có bị xóa hoặc đang bị khóa bởi ứng dụng khác không.\n2. Đảm bảo tệp đúng định dạng chuẩn SRT, VTT hoặc ASS/SSA.\n3. Kiểm tra mã hóa ký tự (hỗ trợ UTF-8, UTF-16, Windows-1252).");
            }
        }

        private void RefreshSubtitlesView()
        {
            ApplySubtitleFilter();
            TxtSubtitleCount.Text = $"{_subtitleTrack.Count} câu phụ đề";
            UpdateWorkflowState();
            UpdateTimelinePreview();
        }

        private void ApplySubtitleFilter()
        {
            _subtitlesObservable.Clear();
            if (_subtitleTrack == null || _subtitleTrack.Count == 0) return;

            int filterIndex = CboSubFilter?.SelectedIndex ?? 0;
            IEnumerable<SubtitleItem> items = filterIndex switch
            {
                1 => _subtitleTrack.Items.Where(i => string.IsNullOrWhiteSpace(i.TranslatedText)),
                2 => _subtitleTrack.Items.Where(i => i.ValidationWarning.Contains("⚠️") || i.ValidationWarning.Contains("⚡") || i.AudioStatus == AudioSynthesisStatus.Failed),
                3 => _subtitleTrack.Items.Where(i => i.AudioStatus != AudioSynthesisStatus.Completed),
                _ => _subtitleTrack.Items
            };

            foreach (var item in items)
            {
                _subtitlesObservable.Add(item);
            }
        }

        private void CboSubFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _subtitleTrack == null) return;
            ApplySubtitleFilter();
        }

        #region Undo / Redo System

        public void PushUndoSnapshot()
        {
            if (_subtitleTrack == null || _subtitleTrack.Count == 0) return;
            var snapshot = _subtitleTrack.CreateSnapshot();
            _undoStack.Push(snapshot);
            if (_undoStack.Count > MaxUndoSteps)
            {
                var list = _undoStack.ToList();
                list.RemoveAt(list.Count - 1);
                _undoStack.Clear();
                for (int i = list.Count - 1; i >= 0; i--) _undoStack.Push(list[i]);
            }
            _redoStack.Clear();
            UpdateUndoRedoButtons();
        }

        private void UpdateUndoRedoButtons()
        {
            bool canUndo = _undoStack.Count > 0;
            bool canRedo = _redoStack.Count > 0;
            if (BtnUndo != null) BtnUndo.IsEnabled = canUndo;
            if (BtnRedo != null) BtnRedo.IsEnabled = canRedo;
            if (CmdMenuUndo != null) CmdMenuUndo.IsEnabled = canUndo;
            if (CmdMenuRedo != null) CmdMenuRedo.IsEnabled = canRedo;
            if (MenuSubUndo != null) MenuSubUndo.IsEnabled = canUndo;
            if (MenuSubRedo != null) MenuSubRedo.IsEnabled = canRedo;
        }

        private void BtnSubtitleTools_Click(object sender, RoutedEventArgs e)
        {
            if (BtnSubtitleTools?.ContextMenu != null)
            {
                BtnSubtitleTools.ContextMenu.PlacementTarget = BtnSubtitleTools;
                BtnSubtitleTools.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                BtnSubtitleTools.ContextMenu.IsOpen = true;
            }
        }

        private void BtnUndo_Click(object sender, RoutedEventArgs e)
        {
            if (_undoStack.Count == 0) return;
            var current = _subtitleTrack.CreateSnapshot();
            _redoStack.Push(current);
            var previous = _undoStack.Pop();
            _subtitleTrack.RestoreSnapshot(previous);
            RefreshSubtitlesView();
            UpdateWorkflowState();
            UpdateUndoRedoButtons();
            ShowToast("Đã hoàn tác thao tác phụ đề gần nhất.", ToastType.Info);
        }

        private void BtnRedo_Click(object sender, RoutedEventArgs e)
        {
            if (_redoStack.Count == 0) return;
            var current = _subtitleTrack.CreateSnapshot();
            _undoStack.Push(current);
            var next = _redoStack.Pop();
            _subtitleTrack.RestoreSnapshot(next);
            RefreshSubtitlesView();
            UpdateWorkflowState();
            UpdateUndoRedoButtons();
            ShowToast("Đã làm lại thao tác vừa hoàn tác.", ToastType.Info);
        }

        #endregion

        #region Subtitle DataGrid In-line Editing

        private void DgSubtitles_BeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
        {
            _preEditSnapshot = _subtitleTrack.CreateSnapshot();
        }

        private void DgSubtitles_CellEditEnding(object? sender, DataGridCellEditEndingEventArgs e)
        {
            if (e.EditAction == DataGridEditAction.Commit && e.Row.Item is SubtitleItem item)
            {
                if (_preEditSnapshot != null)
                {
                    _undoStack.Push(_preEditSnapshot);
                    _redoStack.Clear();
                    UpdateUndoRedoButtons();
                    _preEditSnapshot = null;
                }

                if (e.Column.Header is string header && header.Contains("Bản dịch"))
                {
                    item.AudioStatus = AudioSynthesisStatus.NotStarted;
                    item.AudioFilePath = null;
                    item.ActualAudioDuration = null;
                }

                Dispatcher.InvokeAsync(() =>
                {
                    DgSubtitles.Items.Refresh();
                    UpdateWorkflowState();
                    if (!string.IsNullOrEmpty(_currentVideoPath))
                    {
                        ProjectManager.SaveProjectState(_currentVideoPath, _subtitleTrack, _settings.CustomCacheDirectory, _settings, _currentSubtitlePath);
                    }
                });
            }
        }

        #endregion

        #region Find & Replace

        private void BtnFindReplace_Click(object sender, RoutedEventArgs e)
        {
            if (PanelFindReplace == null) return;
            PanelFindReplace.Visibility = PanelFindReplace.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            if (PanelFindReplace.Visibility == Visibility.Visible)
            {
                TxtFind.Focus();
                TxtFind.SelectAll();
            }
        }

        private void BtnCloseFindReplace_Click(object sender, RoutedEventArgs e)
        {
            if (PanelFindReplace != null) PanelFindReplace.Visibility = Visibility.Collapsed;
        }

        private void TxtFind_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                BtnFindNext_Click(sender, e);
            }
        }

        private void UpdateFindMatches()
        {
            _findMatches.Clear();
            _findMatchIndex = -1;
            string query = TxtFind.Text;
            if (string.IsNullOrEmpty(query) || _subtitleTrack == null) return;

            var comparison = ChkFindMatchCase.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            bool searchOriginal = ChkFindOriginal.IsChecked == true;

            for (int i = 0; i < _subtitleTrack.Items.Count; i++)
            {
                var item = _subtitleTrack.Items[i];
                string text = searchOriginal ? item.OriginalText : item.TranslatedText;
                if (!string.IsNullOrEmpty(text) && text.IndexOf(query, comparison) >= 0)
                {
                    _findMatches.Add(i);
                }
            }
        }

        private void BtnFindNext_Click(object sender, RoutedEventArgs e)
        {
            UpdateFindMatches();
            if (_findMatches.Count == 0)
            {
                TxtFindStatus.Text = "Không tìm thấy";
                return;
            }
            _findMatchIndex = (_findMatchIndex + 1) % _findMatches.Count;
            int targetRow = _findMatches[_findMatchIndex];
            SelectAndScrollToItem(targetRow);
            TxtFindStatus.Text = $"{_findMatchIndex + 1}/{_findMatches.Count}";
        }

        private void BtnFindPrev_Click(object sender, RoutedEventArgs e)
        {
            UpdateFindMatches();
            if (_findMatches.Count == 0)
            {
                TxtFindStatus.Text = "Không tìm thấy";
                return;
            }
            _findMatchIndex = (_findMatchIndex - 1 + _findMatches.Count) % _findMatches.Count;
            int targetRow = _findMatches[_findMatchIndex];
            SelectAndScrollToItem(targetRow);
            TxtFindStatus.Text = $"{_findMatchIndex + 1}/{_findMatches.Count}";
        }

        private void SelectAndScrollToItem(int index)
        {
            if (index >= 0 && index < _subtitleTrack.Items.Count)
            {
                var item = _subtitleTrack.Items[index];
                DgSubtitles.SelectedItem = item;
                DgSubtitles.ScrollIntoView(item);
            }
        }

        private void BtnReplaceNext_Click(object sender, RoutedEventArgs e)
        {
            string query = TxtFind.Text;
            string replacement = TxtReplace.Text ?? "";
            if (string.IsNullOrEmpty(query)) return;

            if (DgSubtitles.SelectedItem is SubtitleItem selectedItem)
            {
                bool searchOriginal = ChkFindOriginal.IsChecked == true;
                string text = searchOriginal ? selectedItem.OriginalText : selectedItem.TranslatedText;
                var comparison = ChkFindMatchCase.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

                if (!string.IsNullOrEmpty(text) && text.IndexOf(query, comparison) >= 0)
                {
                    PushUndoSnapshot();
                    string newText = ReplaceFirst(text, query, replacement, comparison);
                    if (searchOriginal)
                    {
                        selectedItem.OriginalText = newText;
                    }
                    else
                    {
                        selectedItem.TranslatedText = newText;
                        selectedItem.AudioStatus = AudioSynthesisStatus.NotStarted;
                        selectedItem.AudioFilePath = null;
                    }
                    DgSubtitles.Items.Refresh();
                    ShowToast("Đã thay thế 1 vị trí.", ToastType.Success);
                }
            }
            BtnFindNext_Click(sender, e);
        }

        private void BtnReplaceAll_Click(object sender, RoutedEventArgs e)
        {
            string query = TxtFind.Text;
            string replacement = TxtReplace.Text ?? "";
            if (string.IsNullOrEmpty(query) || _subtitleTrack == null || _subtitleTrack.Count == 0) return;

            PushUndoSnapshot();
            int replacedCount = 0;
            bool searchOriginal = ChkFindOriginal.IsChecked == true;
            var comparison = ChkFindMatchCase.IsChecked == true ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

            foreach (var item in _subtitleTrack.Items)
            {
                string text = searchOriginal ? item.OriginalText : item.TranslatedText;
                if (!string.IsNullOrEmpty(text) && text.IndexOf(query, comparison) >= 0)
                {
                    string newText = text.Replace(query, replacement, comparison);
                    if (searchOriginal)
                    {
                        item.OriginalText = newText;
                    }
                    else
                    {
                        item.TranslatedText = newText;
                        item.AudioStatus = AudioSynthesisStatus.NotStarted;
                        item.AudioFilePath = null;
                    }
                    replacedCount++;
                }
            }

            DgSubtitles.Items.Refresh();
            UpdateWorkflowState();
            TxtFindStatus.Text = $"Đã thay {replacedCount} câu";
            ShowToast($"Đã thay thế thành công ở {replacedCount} câu phụ đề.", ToastType.Success);
        }

        private static string ReplaceFirst(string text, string search, string replace, StringComparison comparison)
        {
            int pos = text.IndexOf(search, comparison);
            if (pos < 0) return text;
            return text.Substring(0, pos) + replace + text.Substring(pos + search.Length);
        }

        #endregion

        #region Delay & Speed Multiplier

        private void BtnShiftDelay_Click(object sender, RoutedEventArgs e)
        {
            if (BorderDelaySpeedModal != null)
            {
                BorderDelaySpeedModal.Visibility = Visibility.Visible;
            }
        }

        private void BtnCloseDelaySpeed_Click(object sender, RoutedEventArgs e)
        {
            if (BorderDelaySpeedModal != null)
            {
                BorderDelaySpeedModal.Visibility = Visibility.Collapsed;
            }
        }

        private void BtnQuickDelay_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tagStr && int.TryParse(tagStr, out int ms))
            {
                TxtDelayOffsetMs.Text = ms.ToString();
            }
        }

        private void BtnApplyDelay_Click(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(TxtDelayOffsetMs.Text.Trim(), out int ms))
            {
                ShowToast("Vui lòng nhập số mili-giây hợp lệ (ví dụ: 500 hoặc -1000).", ToastType.Warning);
                return;
            }

            if (_subtitleTrack == null || _subtitleTrack.Count == 0)
            {
                ShowToast("Chưa có phụ đề để áp dụng delay.", ToastType.Info);
                return;
            }

            PushUndoSnapshot();
            _subtitleTrack.ShiftAll(TimeSpan.FromMilliseconds(ms));
            RefreshSubtitlesView();
            UpdateWorkflowState();
            if (!string.IsNullOrEmpty(_currentVideoPath))
            {
                ProjectManager.SaveProjectState(_currentVideoPath, _subtitleTrack, _settings.CustomCacheDirectory, _settings, _currentSubtitlePath);
            }
            ShowToast($"Đã dịch chuyển mốc thời gian phụ đề: {(ms >= 0 ? "+" : "")}{ms} ms.", ToastType.Success);
        }

        private void BtnApplySpeedMultiplier_Click(object sender, RoutedEventArgs e)
        {
            if (CboSpeedMultiplier.SelectedItem is ComboBoxItem cboItem && cboItem.Tag is string tagStr && double.TryParse(tagStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double mult))
            {
                if (_subtitleTrack == null || _subtitleTrack.Count == 0)
                {
                    ShowToast("Chưa có phụ đề để thay đổi tốc độ.", ToastType.Info);
                    return;
                }

                PushUndoSnapshot();
                _subtitleTrack.ScaleTimestamps(mult);
                RefreshSubtitlesView();
                UpdateWorkflowState();
                if (!string.IsNullOrEmpty(_currentVideoPath))
                {
                    ProjectManager.SaveProjectState(_currentVideoPath, _subtitleTrack, _settings.CustomCacheDirectory, _settings, _currentSubtitlePath);
                }
                ShowToast($"Đã co giãn thời gian phụ đề theo tỷ lệ {mult:0.000}x.", ToastType.Success);
            }
        }

        #endregion

        #region Merge & Split Subtitle Items

        private void BtnMergeItems_Click(object sender, RoutedEventArgs e)
        {
            MenuMergeSelected_Click(sender, e);
        }

        private void MenuMergeSelected_Click(object sender, RoutedEventArgs e)
        {
            var selected = DgSubtitles.SelectedItems.OfType<SubtitleItem>().ToList();
            if (selected.Count < 2)
            {
                ShowToast("Vui lòng chọn từ 2 câu trở lên trong bảng để gộp.", ToastType.Warning);
                return;
            }

            PushUndoSnapshot();
            var indices = selected.Select(s => s.Index).ToList();
            bool ok = _subtitleTrack.MergeItems(indices) != null;
            if (ok)
            {
                RefreshSubtitlesView();
                UpdateWorkflowState();
                if (!string.IsNullOrEmpty(_currentVideoPath))
                {
                    ProjectManager.SaveProjectState(_currentVideoPath, _subtitleTrack, _settings.CustomCacheDirectory, _settings, _currentSubtitlePath);
                }
                ShowToast($"Đã gộp thành công {selected.Count} câu thành một.", ToastType.Success);
            }
            else
            {
                ShowToast("Không thể gộp các câu đã chọn (chỉ được gộp các câu liên tiếp).", ToastType.Error);
            }
        }

        private void BtnSplitItem_Click(object sender, RoutedEventArgs e)
        {
            MenuSplitSelected_Click(sender, e);
        }

        private void MenuSplitSelected_Click(object sender, RoutedEventArgs e)
        {
            if (DgSubtitles.SelectedItem is not SubtitleItem selected)
            {
                ShowToast("Vui lòng chọn một câu phụ đề để tách.", ToastType.Warning);
                return;
            }

            PushUndoSnapshot();
            bool ok = _subtitleTrack.SplitItem(selected.Index) != null;
            if (ok)
            {
                RefreshSubtitlesView();
                UpdateWorkflowState();
                if (!string.IsNullOrEmpty(_currentVideoPath))
                {
                    ProjectManager.SaveProjectState(_currentVideoPath, _subtitleTrack, _settings.CustomCacheDirectory, _settings, _currentSubtitlePath);
                }
                ShowToast($"Đã tách câu #{selected.Index} làm đôi thành công.", ToastType.Success);
            }
            else
            {
                ShowToast("Không thể tách câu này (thời lượng quá ngắn hoặc nội dung trống).", ToastType.Error);
            }
        }

        #endregion

        #region Re-translation

        private async void MenuReTranslateSingle_Click(object sender, RoutedEventArgs e)
        {
            if (DgSubtitles.SelectedItem is not SubtitleItem selected) return;
            SaveUIToSettings();
            TxtStatus.Text = $"Đang dịch lại câu #{selected.Index} qua AI...";

            try
            {
                PushUndoSnapshot();
                bool ok = await _translationService.ReTranslateSingleItemAsync(_subtitleTrack, selected.Index, _settings);
                if (ok)
                {
                    selected.AudioStatus = AudioSynthesisStatus.NotStarted;
                    selected.AudioFilePath = null;
                    DgSubtitles.Items.Refresh();
                    UpdateWorkflowState();
                    ShowToast($"Đã dịch lại xong câu #{selected.Index}: \"{selected.TranslatedText}\"", ToastType.Success);
                }
                else
                {
                    ShowToast($"Không thể dịch lại câu #{selected.Index}.", ToastType.Warning);
                }
            }
            catch (Exception ex)
            {
                ShowActionableErrorDialog("Lỗi dịch lại câu phụ đề", ex.Message, "Kiểm tra kết nối mạng và khóa API Key.");
            }
        }

        private async void MenuReTranslateSelected_Click(object sender, RoutedEventArgs e)
        {
            var selected = DgSubtitles.SelectedItems.OfType<SubtitleItem>().ToList();
            if (selected.Count == 0) return;

            SaveUIToSettings();
            PushUndoSnapshot();
            TxtStatus.Text = $"Đang dịch lại {selected.Count} câu đã chọn qua AI...";

            try
            {
                var indices = selected.Select(s => s.Index).ToList();
                var progress = new Progress<TranslationProgress>(p =>
                {
                    TxtStatus.Text = p.StatusMessage;
                    DgSubtitles.Items.Refresh();
                });

                int done = await _translationService.ReTranslateSelectedItemsAsync(_subtitleTrack, indices, _settings, progress);
                foreach (var item in selected)
                {
                    item.AudioStatus = AudioSynthesisStatus.NotStarted;
                    item.AudioFilePath = null;
                }
                DgSubtitles.Items.Refresh();
                UpdateWorkflowState();
                ShowToast($"Đã dịch lại thành công {done}/{selected.Count} câu.", ToastType.Success);
            }
            catch (Exception ex)
            {
                ShowActionableErrorDialog("Lỗi dịch lại vùng chọn", ex.Message, "Kiểm tra kết nối mạng và khóa API Key.");
            }
        }

        #endregion

        #region Prompt Templates, Glossary & Dry-Run Preview

        private void CboPromptTemplate_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || TxtCustomPromptTemplate == null) return;
            if (CboPromptTemplate.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                TxtCustomPromptTemplate.Visibility = tag == "custom" ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void BtnEstimateCost_Click(object sender, RoutedEventArgs e)
        {
            if (_subtitleTrack == null || _subtitleTrack.Count == 0)
            {
                TxtTokenCostEstimate.Text = "Chưa có phụ đề để tính";
                return;
            }

            var untranslatedItems = _subtitleTrack.Items.Where(i => string.IsNullOrWhiteSpace(i.TranslatedText)).ToList();
            if (untranslatedItems.Count == 0)
            {
                TxtTokenCostEstimate.Text = "Toàn bộ câu đã được dịch (0 token cần dịch)";
                return;
            }

            string model = CboModels.Text.Trim();
            var (tokens, cost) = OpenAICompatibleProvider.EstimateTokensAndCost(untranslatedItems, model);
            TxtTokenCostEstimate.Text = $"Còn {untranslatedItems.Count} câu: ~{tokens:N0} tokens (~${cost:F4} USD)";
        }

        private void BtnDryRunPrompt_Click(object sender, RoutedEventArgs e)
        {
            SaveUIToSettings();
            var sampleItems = _subtitleTrack != null && _subtitleTrack.Count > 0
                ? _subtitleTrack.Items.Take(5).ToList()
                : new List<SubtitleItem>
                {
                    new SubtitleItem { Index = 1, OriginalText = "Hello everyone, welcome back to the channel." },
                    new SubtitleItem { Index = 2, OriginalText = "Today we are going to explore this fantastic feature." }
                };

            var (systemPrompt, userPrompt) = OpenAICompatibleProvider.GeneratePromptPreview(
                _settings.SourceLanguage,
                sampleItems,
                precedingContext: null,
                followingContext: null,
                customPromptTemplate: _settings.PromptTemplate,
                glossary: _settings.GlossaryTerms,
                preserveProperNouns: _settings.PreserveProperNouns);

            TxtPreviewSystemPrompt.Text = systemPrompt;
            TxtPreviewUserPrompt.Text = userPrompt;
            if (BorderPromptPreviewModal != null)
            {
                BorderPromptPreviewModal.Visibility = Visibility.Visible;
            }
        }

        private void BtnClosePromptPreview_Click(object sender, RoutedEventArgs e)
        {
            if (BorderPromptPreviewModal != null)
            {
                BorderPromptPreviewModal.Visibility = Visibility.Collapsed;
            }
        }

        #endregion

        #region TTS Pitch & Voice Discovery

        private void SliderPitch_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded) return;
            if (TxtPitch != null)
            {
                TxtPitch.Text = $"{e.NewValue:0.00}x";
            }
            _settings.Pitch = Math.Round(e.NewValue, 2);
        }

        private async Task PopulateVoiceListAsync()
        {
            try
            {
                var foundVoices = await Task.Run(() =>
                {
                    var list = new List<string>();
                    string voicesDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "voices");
                    if (Directory.Exists(voicesDir))
                    {
                        foreach (var file in Directory.GetFiles(voicesDir, "*.onnx", SearchOption.AllDirectories))
                        {
                            list.Add(Path.GetFileNameWithoutExtension(file));
                        }
                    }

                    // Kiểm tra thêm thư mục tools/piper/voices
                    string toolsVoicesDir = _ttsEngine is PiperTtsEngine piper ? piper.GetVoicesDirectory() : string.Empty;
                    if (!string.IsNullOrEmpty(toolsVoicesDir) && Directory.Exists(toolsVoicesDir) &&
                        !string.Equals(Path.GetFullPath(toolsVoicesDir), Path.GetFullPath(voicesDir), StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var file in Directory.GetFiles(toolsVoicesDir, "*.onnx", SearchOption.AllDirectories))
                        {
                            string name = Path.GetFileNameWithoutExtension(file);
                            if (!list.Contains(name, StringComparer.OrdinalIgnoreCase))
                            {
                                list.Add(name);
                            }
                        }
                    }
                    return list;
                });

                if (foundVoices.Count > 0 && CboVoices != null)
                {
                    CboVoices.Items.Clear();
                    foreach (var voiceName in foundVoices)
                    {
                        var item = new ComboBoxItem
                        {
                            Content = $"{voiceName} (Offline)",
                            Tag = voiceName
                        };
                        if (voiceName.Equals(_settings.SelectedVoice, StringComparison.OrdinalIgnoreCase))
                        {
                            item.IsSelected = true;
                        }
                        CboVoices.Items.Add(item);
                    }
                    if (CboVoices.SelectedIndex < 0 && CboVoices.Items.Count > 0)
                    {
                        CboVoices.SelectedIndex = 0;
                    }
                }
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Debug("Lỗi quét danh sách giọng đọc trong thư mục voices", ex);
            }
        }

        #endregion

        #region Exporting Files

        private void BtnExportMenu_Click(object sender, RoutedEventArgs e)
        {
            if (BtnExportSubtitle?.ContextMenu != null)
            {
                BtnExportSubtitle.ContextMenu.PlacementTarget = BtnExportSubtitle;
                BtnExportSubtitle.ContextMenu.IsOpen = true;
            }
            else
            {
                MenuExportViSrt_Click(sender, e);
            }
        }

        private void BtnExportSubtitle_Click(object sender, RoutedEventArgs e)
        {
            BtnExportMenu_Click(sender, e);
        }

        private void MenuExportViSrt_Click(object sender, RoutedEventArgs e)
        {
            if (_subtitleTrack == null || _subtitleTrack.Count == 0)
            {
                ShowToast("Chưa có phụ đề để xuất. Vui lòng mở tệp phụ đề trước.", ToastType.Warning);
                return;
            }

            string defaultName = !string.IsNullOrEmpty(_currentVideoPath)
                ? SubtitleParser.SanitizeFileName(Path.GetFileNameWithoutExtension(_currentVideoPath) + ".vi.srt")
                : "subtitles_vietnamese.srt";

            var dialog = new SaveFileDialog
            {
                Title = "Xuất phụ đề tiếng Việt (.srt)",
                Filter = "Phụ đề SubRip (*.srt)|*.srt",
                FileName = defaultName
            };

            if (dialog.ShowDialog() == true)
            {
                if (File.Exists(dialog.FileName))
                {
                    var res = MessageBox.Show(this, $"Tệp '{Path.GetFileName(dialog.FileName)}' đã tồn tại. Bạn có muốn ghi đè không?", "Xác nhận ghi đè", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (res != MessageBoxResult.Yes) return;
                }

                try
                {
                    SubtitleParser.SaveSrtFile(dialog.FileName, _subtitleTrack.Items, useTranslatedText: true);
                    ShowToast($"Đã xuất phụ đề tiếng Việt thành công: {Path.GetFileName(dialog.FileName)}", ToastType.Success);
                }
                catch (Exception ex)
                {
                    ShowActionableErrorDialog("Lỗi xuất phụ đề tiếng Việt", ex.Message, "Kiểm tra quyền ghi vào thư mục được chọn.");
                }
            }
        }

        private void MenuExportBilingualSrt_Click(object sender, RoutedEventArgs e)
        {
            if (_subtitleTrack == null || _subtitleTrack.Count == 0)
            {
                ShowToast("Chưa có phụ đề để xuất.", ToastType.Warning);
                return;
            }

            string defaultName = !string.IsNullOrEmpty(_currentVideoPath)
                ? SubtitleParser.SanitizeFileName(Path.GetFileNameWithoutExtension(_currentVideoPath) + ".bilingual.srt")
                : "subtitles_bilingual.srt";

            var dialog = new SaveFileDialog
            {
                Title = "Xuất phụ đề song ngữ Gốc + Việt (.srt)",
                Filter = "Phụ đề SubRip Song ngữ (*.srt)|*.srt",
                FileName = defaultName
            };

            if (dialog.ShowDialog() == true)
            {
                if (File.Exists(dialog.FileName))
                {
                    var res = MessageBox.Show(this, $"Tệp '{Path.GetFileName(dialog.FileName)}' đã tồn tại. Bạn có muốn ghi đè không?", "Xác nhận ghi đè", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (res != MessageBoxResult.Yes) return;
                }

                try
                {
                    SubtitleParser.SaveBilingualSrtFile(dialog.FileName, _subtitleTrack.Items);
                    ShowToast($"Đã xuất phụ đề song ngữ thành công: {Path.GetFileName(dialog.FileName)}", ToastType.Success);
                }
                catch (Exception ex)
                {
                    ShowActionableErrorDialog("Lỗi xuất phụ đề song ngữ", ex.Message, "Kiểm tra quyền ghi vào thư mục.");
                }
            }
        }

        private void MenuExportVtt_Click(object sender, RoutedEventArgs e)
        {
            if (_subtitleTrack == null || _subtitleTrack.Count == 0)
            {
                ShowToast("Chưa có phụ đề để xuất.", ToastType.Warning);
                return;
            }

            string defaultName = !string.IsNullOrEmpty(_currentVideoPath)
                ? SubtitleParser.SanitizeFileName(Path.GetFileNameWithoutExtension(_currentVideoPath) + ".vi.vtt")
                : "subtitles_vietnamese.vtt";

            var dialog = new SaveFileDialog
            {
                Title = "Xuất phụ đề WebVTT (.vtt)",
                Filter = "Phụ đề WebVTT (*.vtt)|*.vtt",
                FileName = defaultName
            };

            if (dialog.ShowDialog() == true)
            {
                if (File.Exists(dialog.FileName))
                {
                    var res = MessageBox.Show(this, $"Tệp '{Path.GetFileName(dialog.FileName)}' đã tồn tại. Bạn có muốn ghi đè không?", "Xác nhận ghi đè", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (res != MessageBoxResult.Yes) return;
                }

                try
                {
                    string content = SubtitleParser.ExportWebVtt(_subtitleTrack.Items, useTranslatedText: true);
                    SecureStorage.WriteFileAtomic(dialog.FileName, content, new UTF8Encoding(false));
                    ShowToast($"Đã xuất phụ đề WebVTT thành công: {Path.GetFileName(dialog.FileName)}", ToastType.Success);
                }
                catch (Exception ex)
                {
                    ShowActionableErrorDialog("Lỗi xuất phụ đề WebVTT", ex.Message, "Kiểm tra quyền ghi vào thư mục.");
                }
            }
        }

        private void MenuExportAudioTrack_Click(object sender, RoutedEventArgs e)
        {
            if (_subtitleTrack == null || _subtitleTrack.Count == 0)
            {
                ShowToast("Chưa có phụ đề và âm thanh thuyết minh để xuất track audio.", ToastType.Warning);
                return;
            }

            int audioCount = _subtitleTrack.Items.Count(i => !string.IsNullOrEmpty(i.AudioFilePath) && File.Exists(i.AudioFilePath));
            if (audioCount == 0)
            {
                ShowToast("Chưa có câu thuyết minh audio nào được tạo.", ToastType.Warning);
                return;
            }

            string defaultName = !string.IsNullOrEmpty(_currentVideoPath)
                ? SubtitleParser.SanitizeFileName(Path.GetFileNameWithoutExtension(_currentVideoPath) + ".dubbed_audio.wav")
                : "audio_track_dubbed.wav";

            var dialog = new SaveFileDialog
            {
                Title = "Xuất toàn bộ audio track thuyết minh (.wav)",
                Filter = "Tệp âm thanh WAV (*.wav)|*.wav",
                FileName = defaultName
            };

            if (dialog.ShowDialog() == true)
            {
                if (File.Exists(dialog.FileName))
                {
                    var res = MessageBox.Show(this, $"Tệp '{Path.GetFileName(dialog.FileName)}' đã tồn tại. Bạn có muốn ghi đè không?", "Xác nhận ghi đè", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (res != MessageBoxResult.Yes) return;
                }

                try
                {
                    TimeSpan totalDuration = _mediaPlayer != null && _mediaPlayer.Length > 0
                        ? TimeSpan.FromMilliseconds(_mediaPlayer.Length)
                        : (_subtitleTrack.Items.LastOrDefault()?.EndTime ?? TimeSpan.FromMinutes(5));

                    TxtStatus.Text = "Đang tổng hợp và ghép track âm thanh thuyết minh liên tục...";
                    bool ok = WavAudioHelper.ExportFullTimelineWav(_subtitleTrack, dialog.FileName, totalDuration);
                    if (ok)
                    {
                        ShowToast($"Đã xuất toàn bộ audio track thuyết minh thành công ({audioCount} câu)!", ToastType.Success);
                    }
                    else
                    {
                        ShowToast("Không thể xuất audio track (thiếu tệp WAV câu phụ đề).", ToastType.Error);
                    }
                }
                catch (Exception ex)
                {
                    ShowActionableErrorDialog("Lỗi xuất Audio Track", ex.Message, "Kiểm tra quyền ghi và dung lượng ổ đĩa.");
                }
            }
        }

        private async void MenuExportDubbedVideo_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_currentVideoPath) || !File.Exists(_currentVideoPath))
            {
                ShowToast("Vui lòng mở video trước khi xuất video thuyết minh.", ToastType.Warning);
                return;
            }

            string? ffmpegExe = WavAudioHelper.FindFfmpegExecutable();
            if (string.IsNullOrEmpty(ffmpegExe))
            {
                var choice = MessageBox.Show(this, 
                    "Không tìm thấy công cụ FFmpeg trên máy (ffmpeg.exe).\n\nBạn có muốn xuất riêng tệp Audio Track (.wav) thuyết minh để tự ghép bằng phần mềm dựng video không?", 
                    "FFmpeg chưa được cài đặt", MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (choice == MessageBoxResult.Yes)
                {
                    MenuExportAudioTrack_Click(sender, e);
                }
                return;
            }

            string defaultName = SubtitleParser.SanitizeFileName(Path.GetFileNameWithoutExtension(_currentVideoPath) + ".dubbed.mp4");
            var dialog = new SaveFileDialog
            {
                Title = "Xuất Video Kèm Thuyết Minh Tiếng Việt (.mp4)",
                Filter = "Tệp Video MP4 (*.mp4)|*.mp4",
                FileName = defaultName
            };

            if (dialog.ShowDialog() == true)
            {
                if (File.Exists(dialog.FileName))
                {
                    var res = MessageBox.Show(this, $"Tệp '{Path.GetFileName(dialog.FileName)}' đã tồn tại. Bạn có muốn ghi đè không?", "Xác nhận ghi đè", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (res != MessageBoxResult.Yes) return;
                }

                string tempWav = Path.Combine(Path.GetTempPath(), $"vietdub_timeline_{Guid.NewGuid():N}.wav");
                string tempSrt = Path.Combine(Path.GetTempPath(), $"vietdub_sub_{Guid.NewGuid():N}.srt");

                try
                {
                    TxtStatus.Text = "Đang tổng hợp track thuyết minh cho FFmpeg...";
                    TimeSpan totalDuration = _mediaPlayer != null && _mediaPlayer.Length > 0
                        ? TimeSpan.FromMilliseconds(_mediaPlayer.Length)
                        : (_subtitleTrack.Items.LastOrDefault()?.EndTime ?? TimeSpan.FromMinutes(5));

                    bool okWav = WavAudioHelper.ExportFullTimelineWav(_subtitleTrack, tempWav, totalDuration);
                    if (!okWav)
                    {
                        ShowToast("Chưa có đủ audio thuyết minh để xuất video.", ToastType.Warning);
                        return;
                    }

                    SubtitleParser.SaveSrtFile(tempSrt, _subtitleTrack.Items, useTranslatedText: true);

                    TxtStatus.Text = "FFmpeg đang ghép video và thuyết minh tiếng Việt (vui lòng đợi)...";
                    ShowToast("FFmpeg đang tiến hành xuất video thuyết minh. Quá trình có thể mất một vài phút...", ToastType.Info);

                    var (okMux, muxMsg) = await WavAudioHelper.ExportDubbedVideoWithFfmpegAsync(_currentVideoPath, tempWav, dialog.FileName, tempSrt);
                    if (okMux)
                    {
                        ShowToast($"Xuất video thuyết minh thành công: {Path.GetFileName(dialog.FileName)}!", ToastType.Success);
                        TxtStatus.Text = "Xuất video thành công.";
                    }
                    else
                    {
                        ShowToast($"FFmpeg báo lỗi: {muxMsg}", ToastType.Error);
                    }
                }
                catch (Exception ex)
                {
                    ShowActionableErrorDialog("Lỗi xuất Video FFmpeg", ex.Message, "Kiểm tra phiên bản FFmpeg và dung lượng bộ nhớ trống.");
                }
                finally
                {
                    try { if (File.Exists(tempWav)) File.Delete(tempWav); }
                    catch (Exception ex) { SafeDiagnosticLogger.Debug($"Lỗi dọn tempWav: {tempWav}", ex); }

                    try { if (File.Exists(tempSrt)) File.Delete(tempSrt); }
                    catch (Exception ex) { SafeDiagnosticLogger.Debug($"Lỗi dọn tempSrt: {tempSrt}", ex); }
                }
            }
        }

        #endregion

        public void ExportOriginalSrt()
        {
            if (_subtitleTrack.Count == 0)
            {
                ShowToast("Chưa có phụ đề để xuất. Vui lòng mở tệp phụ đề trước.", ToastType.Warning);
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Xuất tệp phụ đề gốc (SRT) để gửi AI dịch",
                Filter = "Phụ đề SubRip (*.srt)|*.srt",
                FileName = !string.IsNullOrEmpty(_currentVideoPath)
                    ? Path.GetFileNameWithoutExtension(_currentVideoPath) + ".original.srt"
                    : "subtitles_original.srt"
            };

            if (dialog.ShowDialog() == true)
            {
                try
                {
                    SubtitleParser.SaveSrtFile(dialog.FileName, _subtitleTrack.Items, useTranslatedText: false);
                    ShowToast($"Đã xuất tệp phụ đề gốc thành công: {Path.GetFileName(dialog.FileName)}", ToastType.Success, "Xuất thành công");
                }
                catch (Exception ex)
                {
                    ShowActionableErrorDialog(
                        "Lỗi khi lưu tệp phụ đề gốc",
                        ex.Message,
                        "1. Kiểm tra quyền ghi vào thư mục được chọn.\n2. Đảm bảo ổ đĩa còn dung lượng trống.\n3. Thử lưu sang một thư mục khác.");
                }
            }
        }

        private void BtnOpenWebAiGuide_Click(object sender, RoutedEventArgs e)
        {
            var guideWindow = new WebAiTranslationGuideWindow
            {
                Owner = this,
                ExportSrtRequested = () =>
                {
                    ExportOriginalSrt();
                },
                ImportSrtRequested = () =>
                {
                    BtnOpenSubtitle_Click(this, new RoutedEventArgs());
                }
            };

            guideWindow.ShowDialog();
        }

        #endregion

        #region Playback Controls

        private void BtnPlayPause_Click(object sender, RoutedEventArgs e)
        {
            if (_mediaPlayer == null) return;

            // Xử lý khi video đã chạy hết: bấm Play sẽ phát lại từ đầu
            if (_hasEnded || _mediaPlayer.State == VLCState.Ended || _mediaPlayer.State == VLCState.Stopped)
            {
                ReplayFromBeginning();
                return;
            }

            if (_mediaPlayer.IsPlaying)
            {
                _mediaPlayer.Pause();
            }
            else
            {
                _mediaPlayer.Play();
                StartBackgroundWorkerLoop();
            }
        }

        private void BtnStop_Click(object sender, RoutedEventArgs e)
        {
            if (_mediaPlayer == null) return;
            _mediaPlayer.Stop();
            _syncEngine.OnStop();
            _hasEnded = false;
            BtnPlayPause.Content = "▶ Phát";
            AutomationProperties.SetName(BtnPlayPause, "Phát video (Phím Space)");
            SliderTimeline.Value = 0;
            TxtCurrentTime.Text = "00:00:00";
            BorderSubtitleOverlay.Visibility = Visibility.Collapsed;
            _overlayWindow?.HideSubtitle();
            TxtStatus.Text = "Đã dừng phát video.";
        }

        private void ReplayFromBeginning(long startTimeMs = 0)
        {
            if (string.IsNullOrEmpty(_currentVideoPath) || !File.Exists(_currentVideoPath) || _libVLC == null || _mediaPlayer == null)
                return;

            _hasEnded = false;
            _syncEngine.OnStop();

            _mediaPlayer.Stop();
            _mediaPlayer.Media?.Dispose();

            var media = new Media(_libVLC, _currentVideoPath, FromType.FromPath);
            media.AddOption(":no-sub-autodetect-file");
            media.AddOption(":spu-track=-1");

            if (startTimeMs > 0)
            {
                double startSec = startTimeMs / 1000.0;
                media.AddOption($":start-time={startSec.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            }

            _mediaPlayer.Media = media;
            _mediaPlayer.Play();
            _mediaPlayer.SetSpu(-1);

            if (startTimeMs > 0)
            {
                _syncEngine.OnSeek(TimeSpan.FromMilliseconds(startTimeMs), _subtitleTrack);
            }

            if (ChkEnableDubbing.IsChecked == true && _subtitleTrack.Count > 0)
            {
                StartBackgroundWorkerLoop();
            }
        }

        private void BtnPrevSub_Click(object sender, RoutedEventArgs e)
        {
            if (_mediaPlayer == null || _subtitleTrack.Count == 0) return;
            var currentTime = TimeSpan.FromMilliseconds(_mediaPlayer.Time);
            var prev = _subtitleTrack.Items.LastOrDefault(i => i.StartTime < currentTime - TimeSpan.FromMilliseconds(500));
            prev ??= _subtitleTrack.Items.FirstOrDefault();
            if (prev != null)
            {
                long targetMs = (long)prev.StartTime.TotalMilliseconds;
                _mediaPlayer.Time = targetMs;
                _syncEngine.OnSeek(prev.StartTime, _subtitleTrack);
                TxtStatus.Text = $"Nhảy về câu #{prev.Index}: {prev.StartTime:mm\\:ss}";
            }
        }

        private void BtnNextSub_Click(object sender, RoutedEventArgs e)
        {
            if (_mediaPlayer == null || _subtitleTrack.Count == 0) return;
            var currentTime = TimeSpan.FromMilliseconds(_mediaPlayer.Time);
            var next = _subtitleTrack.Items.FirstOrDefault(i => i.StartTime > currentTime + TimeSpan.FromMilliseconds(300));
            if (next != null)
            {
                long targetMs = (long)next.StartTime.TotalMilliseconds;
                _mediaPlayer.Time = targetMs;
                _syncEngine.OnSeek(next.StartTime, _subtitleTrack);
                TxtStatus.Text = $"Nhảy đến câu #{next.Index}: {next.StartTime:mm\\:ss}";
            }
        }

        private void BtnRewind5_Click(object sender, RoutedEventArgs e)
        {
            if (_mediaPlayer == null) return;
            if (_hasEnded)
            {
                long startTarget = Math.Max(0, (_mediaPlayer.Length > 0 ? _mediaPlayer.Length : 0) - 5000);
                ReplayFromBeginning(startTarget);
                return;
            }

            long newTime = Math.Max(0, _mediaPlayer.Time - 5000);
            _mediaPlayer.Time = newTime;
            _syncEngine.OnSeek(TimeSpan.FromMilliseconds(newTime), _subtitleTrack);
        }

        private void BtnForward5_Click(object sender, RoutedEventArgs e)
        {
            if (_mediaPlayer == null || _mediaPlayer.Length <= 0) return;
            if (_hasEnded)
            {
                ReplayFromBeginning();
                return;
            }

            long newTime = Math.Min(_mediaPlayer.Length, _mediaPlayer.Time + 5000);
            _mediaPlayer.Time = newTime;
            _syncEngine.OnSeek(TimeSpan.FromMilliseconds(newTime), _subtitleTrack);
        }

        private void BtnRewind10_Click(object sender, RoutedEventArgs e)
        {
            if (_mediaPlayer == null) return;
            if (_hasEnded)
            {
                long startTarget = Math.Max(0, (_mediaPlayer.Length > 0 ? _mediaPlayer.Length : 0) - 10000);
                ReplayFromBeginning(startTarget);
                return;
            }

            long newTime = Math.Max(0, _mediaPlayer.Time - 10000);
            _mediaPlayer.Time = newTime;
            _syncEngine.OnSeek(TimeSpan.FromMilliseconds(newTime), _subtitleTrack);
        }

        private void BtnForward10_Click(object sender, RoutedEventArgs e)
        {
            if (_mediaPlayer == null || _mediaPlayer.Length <= 0) return;
            if (_hasEnded)
            {
                ReplayFromBeginning();
                return;
            }

            long newTime = Math.Min(_mediaPlayer.Length, _mediaPlayer.Time + 10000);
            _mediaPlayer.Time = newTime;
            _syncEngine.OnSeek(TimeSpan.FromMilliseconds(newTime), _subtitleTrack);
        }

        private void BtnLoop_Click(object sender, RoutedEventArgs e)
        {
            var nextMode = (LoopMode)(((int)_loopMode + 1) % 3);
            SetLoopMode(nextMode);
        }

        private void SetLoopMode(LoopMode mode)
        {
            _loopMode = mode;
            switch (_loopMode)
            {
                case LoopMode.Off:
                    BtnLoop.Content = "🔁";
                    BtnLoop.ToolTip = "Chế độ lặp lại (L): Đang tắt";
                    AutomationProperties.SetName(BtnLoop, "Chế độ lặp lại: Đang tắt (Phím L)");
                    _currentLoopSubItem = null;
                    TxtStatus.Text = "Đã tắt chế độ lặp lại.";
                    break;
                case LoopMode.LoopAll:
                    BtnLoop.Content = "🔁 Video";
                    BtnLoop.ToolTip = "Chế độ lặp lại (L): Đang lặp toàn bộ video";
                    AutomationProperties.SetName(BtnLoop, "Chế độ lặp lại: Đang lặp toàn bộ video (Phím L)");
                    _currentLoopSubItem = null;
                    TxtStatus.Text = "Đã bật chế độ lặp video liên tục.";
                    break;
                case LoopMode.LoopSubtitle:
                    BtnLoop.Content = "🔂 Câu";
                    BtnLoop.ToolTip = "Chế độ lặp lại (L): Đang lặp câu phụ đề hiện tại";
                    AutomationProperties.SetName(BtnLoop, "Chế độ lặp lại: Đang lặp câu phụ đề hiện tại (Phím L)");
                    if (_mediaPlayer != null)
                    {
                        _currentLoopSubItem = _subtitleTrack.GetItemAtTime(TimeSpan.FromMilliseconds(_mediaPlayer.Time));
                    }
                    TxtStatus.Text = _currentLoopSubItem != null 
                        ? $"Đang lặp lại câu #{_currentLoopSubItem.Index}: {_currentLoopSubItem.OriginalText}" 
                        : "Đã bật chế độ lặp câu phụ đề hiện tại.";
                    break;
            }
        }

        private void CboPlaybackSpeed_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _mediaPlayer == null || CboPlaybackSpeed.SelectedItem is not ComboBoxItem item) return;
            if (float.TryParse(item.Tag?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float rate))
            {
                SetPlaybackSpeed(rate);
            }
        }

        private void StepPlaybackSpeed(float delta)
        {
            if (_mediaPlayer == null) return;
            float currentRate = _mediaPlayer.Rate > 0 ? _mediaPlayer.Rate : 1.0f;
            float newRate = Math.Clamp((float)Math.Round(currentRate + delta, 2), 0.5f, 2.0f);
            SetPlaybackSpeed(newRate);
        }

        private void SetPlaybackSpeed(float rate)
        {
            if (_mediaPlayer == null) return;
            _mediaPlayer.SetRate(rate);
            _syncEngine.SetPlaybackRate(rate);

            if (CboPlaybackSpeed != null)
            {
                foreach (ComboBoxItem item in CboPlaybackSpeed.Items)
                {
                    if (float.TryParse(item.Tag?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float r) && Math.Abs(r - rate) < 0.05f)
                    {
                        CboPlaybackSpeed.SelectedItem = item;
                        break;
                    }
                }
            }

            TxtStatus.Text = $"Tốc độ phát: {rate:F2}x";
        }

        private void CboAspectRatio_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _mediaPlayer == null || CboAspectRatio.SelectedItem is not ComboBoxItem item) return;
            string? ratio = item.Tag?.ToString();
            _mediaPlayer.AspectRatio = string.IsNullOrEmpty(ratio) ? null : ratio;
            TxtStatus.Text = string.IsNullOrEmpty(ratio) ? "Tỷ lệ khung hình: Tự động (Mặc định)" : $"Tỷ lệ khung hình: {ratio}";
        }

        private void CboZoom_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _mediaPlayer == null || CboZoom.SelectedItem is not ComboBoxItem item) return;
            if (float.TryParse(item.Tag?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float scale))
            {
                _mediaPlayer.Scale = scale;
                TxtStatus.Text = scale == 0.0f ? "Thu phóng video: Vừa khung hình (Fit)" : $"Thu phóng video: {scale * 100:F0}%";
            }
        }

        private void BtnZoomIn_Click(object sender, RoutedEventArgs e)
        {
            ZoomIn();
        }

        private void BtnZoomOut_Click(object sender, RoutedEventArgs e)
        {
            ZoomOut();
        }

        private void BtnZoomReset_Click(object sender, RoutedEventArgs e)
        {
            SetZoomScale(0.0f);
        }

        private void ZoomIn()
        {
            if (_mediaPlayer == null) return;
            float currentScale = _mediaPlayer.Scale;
            if (currentScale <= 0.01f)
            {
                SetZoomScale(1.0f);
                return;
            }

            for (int i = 0; i < _zoomLevels.Length; i++)
            {
                if (_zoomLevels[i] > currentScale + 0.05f)
                {
                    SetZoomScale(_zoomLevels[i]);
                    return;
                }
            }

            SetZoomScale(Math.Min(3.0f, currentScale + 0.25f));
        }

        private void ZoomOut()
        {
            if (_mediaPlayer == null) return;
            float currentScale = _mediaPlayer.Scale;
            if (currentScale <= 0.01f)
            {
                SetZoomScale(0.75f);
                return;
            }

            for (int i = _zoomLevels.Length - 1; i >= 0; i--)
            {
                if (_zoomLevels[i] < currentScale - 0.05f)
                {
                    SetZoomScale(_zoomLevels[i]);
                    return;
                }
            }

            SetZoomScale(0.0f);
        }

        private void SetZoomScale(float scale)
        {
            if (_mediaPlayer == null) return;
            _mediaPlayer.Scale = scale;

            if (CboZoom != null)
            {
                bool found = false;
                foreach (var item in CboZoom.Items.OfType<ComboBoxItem>())
                {
                    if (float.TryParse(item.Tag?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float itemScale))
                    {
                        if (Math.Abs(itemScale - scale) < 0.05f)
                        {
                            CboZoom.SelectedItem = item;
                            found = true;
                            break;
                        }
                    }
                }

                if (!found && scale > 0.01f)
                {
                    CboZoom.SelectedIndex = -1;
                }
            }

            TxtStatus.Text = scale == 0.0f ? "Thu phóng video: Vừa khung hình (Fit)" : $"Thu phóng video: {scale * 100:F0}%";
        }

        private void BtnMuteVideo_Click(object sender, RoutedEventArgs e)
        {
            if (_mediaPlayer == null) return;
            _isVideoMuted = !_isVideoMuted;
            if (_isVideoMuted)
            {
                _preMuteVideoVolume = (int)SliderVolume.Value > 0 ? (int)SliderVolume.Value : 80;
                SliderVolume.Value = 0;
                BtnMuteVideo.Content = "🎬🔇";
                BtnMuteVideo.ToolTip = "Bật tiếng video gốc (M)";
                AutomationProperties.SetName(BtnMuteVideo, "Bật tiếng video gốc (Phím M)");
                TxtStatus.Text = "Đã tắt tiếng video gốc.";
            }
            else
            {
                SliderVolume.Value = _preMuteVideoVolume;
                BtnMuteVideo.Content = "🎬🔊";
                BtnMuteVideo.ToolTip = "Tắt tiếng video gốc (M)";
                AutomationProperties.SetName(BtnMuteVideo, "Tắt tiếng video gốc (Phím M)");
                TxtStatus.Text = $"Đã bật lại tiếng video gốc ({_preMuteVideoVolume}%).";
            }
        }

        private void BtnMuteDubbing_Click(object sender, RoutedEventArgs e)
        {
            if (SliderDubbingQuick == null) return;
            _isDubbingMuted = !_isDubbingMuted;
            if (_isDubbingMuted)
            {
                _preMuteDubbingVolume = (int)SliderDubbingQuick.Value > 0 ? (int)SliderDubbingQuick.Value : 100;
                SliderDubbingQuick.Value = 0;
                BtnMuteDubbing.Content = "🎙️🔇";
                BtnMuteDubbing.ToolTip = "Bật tiếng thuyết minh tiếng Việt (N)";
                AutomationProperties.SetName(BtnMuteDubbing, "Bật tiếng thuyết minh tiếng Việt (Phím N)");
                TxtStatus.Text = "Đã tắt tiếng thuyết minh.";
            }
            else
            {
                SliderDubbingQuick.Value = _preMuteDubbingVolume;
                BtnMuteDubbing.Content = "🎙️🔊";
                BtnMuteDubbing.ToolTip = "Tắt tiếng thuyết minh tiếng Việt (N)";
                AutomationProperties.SetName(BtnMuteDubbing, "Tắt tiếng thuyết minh tiếng Việt (Phím N)");
                TxtStatus.Text = $"Đã bật lại tiếng thuyết minh ({_preMuteDubbingVolume}%).";
            }
        }

        private void BtnSnapshot_Click(object sender, RoutedEventArgs e)
        {
            if (_mediaPlayer == null || string.IsNullOrEmpty(_currentVideoPath))
            {
                ShowToast("Vui lòng mở video trước khi chụp ảnh màn hình.", ToastType.Warning);
                return;
            }

            try
            {
                string picturesDir = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
                string snapshotFolder = Path.Combine(picturesDir, "TrinhPhatLate_Snapshots");
                if (!Directory.Exists(snapshotFolder))
                {
                    Directory.CreateDirectory(snapshotFolder);
                }

                string videoName = Path.GetFileNameWithoutExtension(_currentVideoPath);
                string fileName = $"{videoName}_{DateTime.Now:yyyyMMdd_HHmmss}.png";
                string filePath = Path.Combine(snapshotFolder, fileName);

                bool ok = _mediaPlayer.TakeSnapshot(0, filePath, 0, 0);
                if (ok)
                {
                    TxtStatus.Text = $"📸 Đã chụp ảnh và lưu tại: {fileName}";
                    ShowToast(
                        $"Đã lưu ảnh chụp: {fileName}",
                        ToastType.Success,
                        "Chụp ảnh thành công",
                        "Mở thư mục ảnh",
                        () =>
                        {
                            try
                            {
                                var psi = new System.Diagnostics.ProcessStartInfo
                                {
                                    FileName = "explorer.exe",
                                    UseShellExecute = false
                                };
                                psi.ArgumentList.Add($"/select,{filePath}");
                                using var proc = System.Diagnostics.Process.Start(psi);
                            }
                            catch (Exception ex)
                            {
                                SafeDiagnosticLogger.Warning($"Không thể mở Explorer chọn tệp: {filePath}", ex);
                            }
                        });
                }
                else
                {
                    TxtStatus.Text = "Không thể chụp ảnh từ video hiện tại.";
                    ShowToast("Không thể chụp ảnh từ khung hình video hiện tại.", ToastType.Warning);
                }
            }
            catch (Exception ex)
            {
                ShowActionableErrorDialog(
                    "Lỗi khi chụp ảnh màn hình video",
                    ex.Message,
                    "1. Đảm bảo video đang được phát hoặc đã tạm dừng đúng khung hình.\n2. Kiểm tra thư mục 'Pictures\\TrinhPhatLate_Snapshots' có quyền ghi hay không.\n3. Kiểm tra dung lượng ổ đĩa còn trống.");
            }
        }

        private void BtnAlwaysOnTop_Click(object sender, RoutedEventArgs e)
        {
            Topmost = !Topmost;
            _wasTopmostBeforeFullscreen = Topmost;
            if (Topmost)
            {
                BtnAlwaysOnTop.Background = new SolidColorBrush(Color.FromRgb(30, 58, 138));
                BtnAlwaysOnTop.Content = "📌 Đã ghim";
                BtnAlwaysOnTop.ToolTip = "Cửa sổ đang được ghim trên cùng (Bấm để bỏ ghim) (T)";
                TxtStatus.Text = "Đã ghim cửa sổ Trình Phát Late lên trên cùng.";
            }
            else
            {
                BtnAlwaysOnTop.Background = (Brush)FindResource("BgCard");
                BtnAlwaysOnTop.Content = "📌 Ghim";
                BtnAlwaysOnTop.ToolTip = "Ghim cửa sổ trên cùng (T)";
                TxtStatus.Text = "Đã bỏ ghim cửa sổ.";
            }
        }

        private void BtnToggleSidebar_Click(object sender, RoutedEventArgs e)
        {
            _userManuallyToggledSidebar = true;
            _autoCollapsedSidebar = false; // Người dùng chủ động chuyển trạng thái
            ToggleSidebar();
        }

        private void ToggleSidebar(bool? targetState = null)
        {
            if (_isFullScreen) return;

            _isSidebarExpanded = targetState ?? !_isSidebarExpanded;
            if (_isSidebarExpanded)
            {
                double width = ActualWidth > 0 ? ActualWidth : 1240;
                int minWidth = width < 700 ? 180 : 240;
                ColSidebar.Width = width < 700 ? new GridLength(width * 0.55, GridUnitType.Pixel) : new GridLength(2, GridUnitType.Star);
                ColSidebar.MinWidth = minWidth;
                ColSplitter.Width = new GridLength(5);
                SidebarBorder.Visibility = Visibility.Visible;
                MainSplitter.Visibility = Visibility.Visible;
                BtnToggleSidebar.Content = "📑";
                BtnToggleSidebar.ToolTip = "Mở rộng khung video / Ẩn bảng phụ đề bên cạnh (B)";
                TxtStatus.Text = "Đã hiện lại bảng phụ đề và cài đặt.";
            }
            else
            {
                ColSidebar.Width = new GridLength(0);
                ColSidebar.MinWidth = 0;
                ColSplitter.Width = new GridLength(0);
                SidebarBorder.Visibility = Visibility.Collapsed;
                MainSplitter.Visibility = Visibility.Collapsed;
                BtnToggleSidebar.Content = "📑";
                BtnToggleSidebar.ToolTip = "Thu nhỏ khung video / Hiện lại bảng phụ đề bên cạnh (B)";
                TxtStatus.Text = "Đã mở rộng khung video chiếm toàn bộ chiều ngang.";
            }
        }

        #region Responsive Layout

        /// <summary>
        /// Tự động co giãn và tổ chức giao diện theo 4 phân cấp màn hình:
        /// - Tier 1: >= 1150px (Desktop lớn, ví dụ 1280x780, 1920x1080)
        /// - Tier 2: 900px - 1149px (Laptop / Màn hình vừa, ví dụ 1024x768)
        /// - Tier 3: 650px - 899px (Màn hình nhỏ, ví dụ 800x600)
        /// - Tier 4: < 650px (Kích thước cực nhỏ, ví dụ 480x360 MinWidth)
        /// </summary>
        public void UpdateResponsiveLayout()
        {
            if (!IsLoaded) return;

            double width = ActualWidth;

            // 1. Điều chỉnh Top Bar & Thanh lệnh (Command Bar) gọn gàng theo kích thước
            if (width < 600)
            {
                if (TxtAppTitle != null) TxtAppTitle.Visibility = Visibility.Collapsed;
                if (BadgeAppVersion != null) BadgeAppVersion.Visibility = Visibility.Collapsed;
                if (MainCommandMenu != null) MainCommandMenu.Visibility = Visibility.Collapsed;
                if (TxtVideoTitle != null) TxtVideoTitle.Visibility = Visibility.Collapsed;
                if (BtnToggleTheme != null) BtnToggleTheme.Visibility = Visibility.Collapsed;
                if (BtnOpenVideo != null) BtnOpenVideo.Content = "📁";
                if (BtnOpenSubtitle != null) BtnOpenSubtitle.Content = "💬";
                if (BtnTopBarMore != null)
                {
                    BtnTopBarMore.Visibility = Visibility.Visible;
                    BtnTopBarMore.Content = "☰";
                }
                if (TopBarBorder != null) TopBarBorder.Padding = new Thickness(6, 4, 6, 4);
            }
            else if (width < 880)
            {
                if (TxtAppTitle != null)
                {
                    TxtAppTitle.Visibility = Visibility.Visible;
                    TxtAppTitle.Text = "Late Media";
                }
                if (BadgeAppVersion != null) BadgeAppVersion.Visibility = Visibility.Collapsed;
                if (MainCommandMenu != null) MainCommandMenu.Visibility = Visibility.Collapsed;
                if (TxtVideoTitle != null)
                {
                    TxtVideoTitle.Visibility = width < 720 ? Visibility.Collapsed : Visibility.Visible;
                    TxtVideoTitle.Margin = new Thickness(8, 0, 8, 0);
                }
                if (BtnToggleTheme != null)
                {
                    BtnToggleTheme.Visibility = Visibility.Visible;
                    BtnToggleTheme.Content = _settings.AppTheme == "Light" ? "☀️" : "🌙";
                }
                if (BtnOpenVideo != null) BtnOpenVideo.Content = "📁 Video";
                if (BtnOpenSubtitle != null) BtnOpenSubtitle.Content = "💬 Phụ Đề";
                if (BtnTopBarMore != null)
                {
                    BtnTopBarMore.Visibility = Visibility.Visible;
                    BtnTopBarMore.Content = "☰ Lệnh ▾";
                }
                if (TopBarBorder != null) TopBarBorder.Padding = new Thickness(10, 5, 10, 5);
            }
            else
            {
                // Desktop >= 880px: Hiển thị Thanh lệnh gọn gàng + 3 nút thao tác nhanh
                if (TxtAppTitle != null)
                {
                    TxtAppTitle.Visibility = Visibility.Visible;
                    TxtAppTitle.Text = "Late Media";
                }
                if (BadgeAppVersion != null) BadgeAppVersion.Visibility = width >= 1150 ? Visibility.Visible : Visibility.Collapsed;
                if (MainCommandMenu != null) MainCommandMenu.Visibility = Visibility.Visible;
                if (TxtVideoTitle != null)
                {
                    TxtVideoTitle.Visibility = Visibility.Visible;
                    TxtVideoTitle.Margin = new Thickness(16, 0, 16, 0);
                }
                if (BtnToggleTheme != null)
                {
                    BtnToggleTheme.Visibility = Visibility.Visible;
                    BtnToggleTheme.Content = _settings.AppTheme == "Light" ? "☀️" : "🌙";
                }
                if (BtnOpenVideo != null) BtnOpenVideo.Content = "📁 Mở Video";
                if (BtnOpenSubtitle != null) BtnOpenSubtitle.Content = "💬 Phụ Đề";
                if (BtnTopBarMore != null) BtnTopBarMore.Visibility = Visibility.Collapsed;
                if (TopBarBorder != null) TopBarBorder.Padding = new Thickness(14, 6, 14, 6);
            }

            // 2. Điều chỉnh Controls Bar (1 dòng gọn gàng)
            if (width < 650)
            {
                if (BtnStop != null) BtnStop.Visibility = Visibility.Collapsed;
                if (BtnRewind5 != null) BtnRewind5.Visibility = Visibility.Collapsed;
                if (BtnForward5 != null) BtnForward5.Visibility = Visibility.Collapsed;
                if (BtnLoop != null) BtnLoop.Visibility = Visibility.Collapsed;

                if (PanelSpeedControl != null) PanelSpeedControl.Visibility = Visibility.Collapsed;
                if (PanelSubModeControl != null) PanelSubModeControl.Visibility = Visibility.Collapsed;

                if (SliderVolume != null) SliderVolume.Width = 48;
                if (SliderDubbingQuick != null) SliderDubbingQuick.Width = 48;
                if (TxtVolume != null) TxtVolume.Visibility = Visibility.Collapsed;
                if (TxtDubbingQuick != null) TxtDubbingQuick.Visibility = Visibility.Collapsed;

                if (ChkEnableDubbing != null) ChkEnableDubbing.Content = "🎙️";
                if (BtnPlayPause != null) BtnPlayPause.MinWidth = 58;
                if (BtnToggleSidebar != null) BtnToggleSidebar.Content = "📑";

                if (PlayerControlsBorder != null) PlayerControlsBorder.Padding = new Thickness(6, 4, 6, 4);

                if (_isSidebarExpanded && !_isFullScreen && !_userManuallyToggledSidebar)
                {
                    _autoCollapsedSidebar = true;
                    ToggleSidebar(targetState: false);
                }
            }
            else if (width < 920)
            {
                if (BtnStop != null) BtnStop.Visibility = Visibility.Visible;
                if (BtnRewind5 != null) BtnRewind5.Visibility = Visibility.Collapsed;
                if (BtnForward5 != null) BtnForward5.Visibility = Visibility.Collapsed;
                if (BtnLoop != null) BtnLoop.Visibility = Visibility.Collapsed;

                if (PanelSpeedControl != null) PanelSpeedControl.Visibility = Visibility.Collapsed;
                if (PanelSubModeControl != null) PanelSubModeControl.Visibility = Visibility.Collapsed;

                if (SliderVolume != null) SliderVolume.Width = 56;
                if (SliderDubbingQuick != null) SliderDubbingQuick.Width = 56;
                if (TxtVolume != null) TxtVolume.Visibility = Visibility.Visible;
                if (TxtDubbingQuick != null) TxtDubbingQuick.Visibility = Visibility.Visible;

                if (ChkEnableDubbing != null) ChkEnableDubbing.Content = "Thuyết minh";
                if (BtnPlayPause != null) BtnPlayPause.MinWidth = 68;
                if (BtnToggleSidebar != null) BtnToggleSidebar.Content = "📑";

                if (PlayerControlsBorder != null) PlayerControlsBorder.Padding = new Thickness(8, 6, 8, 6);

                if (_autoCollapsedSidebar && !_isSidebarExpanded && !_isFullScreen && width >= 800)
                {
                    _autoCollapsedSidebar = false;
                    ToggleSidebar(targetState: true);
                }
            }
            else
            {
                // Desktop >= 920px: Hiển thị cân đối trên 1 hàng gọn gàng
                if (BtnStop != null) BtnStop.Visibility = Visibility.Visible;
                if (BtnRewind5 != null) BtnRewind5.Visibility = Visibility.Visible;
                if (BtnForward5 != null) BtnForward5.Visibility = Visibility.Visible;
                if (BtnLoop != null) BtnLoop.Visibility = Visibility.Visible;

                if (PanelSpeedControl != null) PanelSpeedControl.Visibility = Visibility.Visible;
                if (PanelSubModeControl != null) PanelSubModeControl.Visibility = Visibility.Visible;

                if (SliderVolume != null) SliderVolume.Width = width >= 1150 ? 64 : 54;
                if (SliderDubbingQuick != null) SliderDubbingQuick.Width = width >= 1150 ? 64 : 54;
                if (TxtVolume != null) TxtVolume.Visibility = Visibility.Visible;
                if (TxtDubbingQuick != null) TxtDubbingQuick.Visibility = Visibility.Visible;

                if (ChkEnableDubbing != null) ChkEnableDubbing.Content = "Thuyết minh";
                if (BtnPlayPause != null) BtnPlayPause.MinWidth = 72;
                if (BtnToggleSidebar != null) BtnToggleSidebar.Content = "📑";

                if (PlayerControlsBorder != null) PlayerControlsBorder.Padding = new Thickness(12, 8, 12, 8);

                if (_autoCollapsedSidebar && !_isSidebarExpanded && !_isFullScreen)
                {
                    _autoCollapsedSidebar = false;
                    ToggleSidebar(targetState: true);
                }
            }
        }

        #endregion

        #region Advanced Menu Actions

        private void BtnMoreControls_Click(object sender, RoutedEventArgs e)
        {
            if (BtnMoreControls.ContextMenu != null)
            {
                BtnMoreControls.ContextMenu.PlacementTarget = BtnMoreControls;
                BtnMoreControls.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
                BtnMoreControls.ContextMenu.IsOpen = true;
            }
        }

        private void BtnTopBarMore_Click(object sender, RoutedEventArgs e)
        {
            if (BtnTopBarMore.ContextMenu != null)
            {
                BtnTopBarMore.ContextMenu.PlacementTarget = BtnTopBarMore;
                BtnTopBarMore.ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                BtnTopBarMore.ContextMenu.IsOpen = true;
            }
        }

        private void MenuItemSpeed_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem mi && float.TryParse(mi.Tag?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float rate))
            {
                SetPlaybackSpeed(rate);
            }
        }

        private void MenuItemSubMode_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem mi && mi.Tag?.ToString() is string modeStr)
            {
                if (Enum.TryParse<SubtitleDisplayMode>(modeStr, out var mode))
                {
                    if (CboSubtitleMode != null)
                    {
                        CboSubtitleMode.SelectedIndex = (int)mode;
                    }
                    else
                    {
                        _settings.SubtitleMode = mode;
                        SecureStorage.SaveSettings(_settings);
                        if (_mediaPlayer != null)
                        {
                            UpdateSubtitleOverlay(TimeSpan.FromMilliseconds(_mediaPlayer.Time));
                        }
                    }
                }
            }
        }

        private void MenuItemLoop_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem mi && int.TryParse(mi.Tag?.ToString(), out int modeInt))
            {
                SetLoopMode((LoopMode)modeInt);
            }
        }

        private void MenuItemAspectRatio_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem mi)
            {
                string? ratio = mi.Tag?.ToString();
                if (_mediaPlayer != null)
                {
                    _mediaPlayer.AspectRatio = string.IsNullOrEmpty(ratio) ? null : ratio;
                    TxtStatus.Text = string.IsNullOrEmpty(ratio) ? "Tỷ lệ khung hình: Tự động (Mặc định)" : $"Tỷ lệ khung hình: {ratio}";
                }
                if (CboAspectRatio != null)
                {
                    foreach (ComboBoxItem item in CboAspectRatio.Items)
                    {
                        if ((item.Tag?.ToString() ?? "") == (ratio ?? ""))
                        {
                            CboAspectRatio.SelectedItem = item;
                            break;
                        }
                    }
                }
            }
        }

        private void MenuItemZoom_Click(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem mi && float.TryParse(mi.Tag?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float scale))
            {
                if (_mediaPlayer != null)
                {
                    _mediaPlayer.Scale = scale;
                    TxtStatus.Text = scale == 0 ? "Thu phóng: Vừa khung hình" : $"Thu phóng: {(int)(scale * 100)}%";
                }
                if (CboZoom != null)
                {
                    foreach (ComboBoxItem item in CboZoom.Items)
                    {
                        if (float.TryParse(item.Tag?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s) && Math.Abs(s - scale) < 0.05f)
                        {
                            CboZoom.SelectedItem = item;
                            break;
                        }
                    }
                }
            }
        }

        #endregion

        private void TxtTotalTime_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _showRemainingTime = !_showRemainingTime;
            if (_mediaPlayer != null)
            {
                UpdateTimeDisplay(TimeSpan.FromMilliseconds(_mediaPlayer.Time));
            }
        }

        private void VideoArea_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (e.Delta > 0)
            {
                SliderVolume.Value = Math.Min(100, SliderVolume.Value + 5);
            }
            else if (e.Delta < 0)
            {
                SliderVolume.Value = Math.Max(0, SliderVolume.Value - 5);
            }
            e.Handled = true;
        }

        private void SliderTimeline_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            _isDraggingTimeline = true;
            if (SliderTimeline.ActualWidth > 0 && _mediaPlayer != null && _mediaPlayer.Length > 0)
            {
                var point = e.GetPosition(SliderTimeline);
                double ratio = Math.Clamp(point.X / SliderTimeline.ActualWidth, 0.0, 1.0);
                SliderTimeline.Value = ratio * SliderTimeline.Maximum;
                long targetTime = (long)(ratio * _mediaPlayer.Length);
                TxtCurrentTime.Text = FormatTime(TimeSpan.FromMilliseconds(targetTime));
                _mediaPlayer.Time = targetTime;
                _syncEngine.OnSeek(TimeSpan.FromMilliseconds(targetTime), _subtitleTrack);
            }
        }

        private void SliderTimeline_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_mediaPlayer != null && _mediaPlayer.Length > 0)
            {
                long targetTime = (long)(SliderTimeline.Value / 1000.0 * _mediaPlayer.Length);
                if (_hasEnded)
                {
                    ReplayFromBeginning(targetTime);
                }
                else
                {
                    _mediaPlayer.Time = targetTime;
                    _syncEngine.OnSeek(TimeSpan.FromMilliseconds(targetTime), _subtitleTrack);
                    StartBackgroundWorkerLoop();
                }
            }
            _isDraggingTimeline = false;
        }

        private void SliderTimeline_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded) return;
            if (_isDraggingTimeline && _mediaPlayer != null && _mediaPlayer.Length > 0)
            {
                long previewTime = (long)(SliderTimeline.Value / 1000.0 * _mediaPlayer.Length);
                TxtCurrentTime.Text = FormatTime(TimeSpan.FromMilliseconds(previewTime));
            }
        }

        private void SliderVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded) return;
            int volume = (int)SliderVolume.Value;
            if (TxtVolume != null) TxtVolume.Text = $"{volume}%";
            if (_mediaPlayer != null)
            {
                _mediaPlayer.Volume = volume;
            }
            if (BtnMuteVideo != null)
            {
                BtnMuteVideo.Content = volume == 0 ? "🎬🔇" : "🎬🔊";
            }
        }

        private void ChkEnableDubbing_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded)
            {
                bool isEnabled = ChkEnableDubbing.IsChecked == true;
                _syncEngine.IsEnabled = isEnabled;
                if (SliderDubbingQuick != null) SliderDubbingQuick.IsEnabled = isEnabled;
                if (!_syncEngine.IsEnabled)
                {
                    _syncEngine.StopCurrentAudio();
                }
            }
        }

        private void BtnFullScreen_Click(object sender, RoutedEventArgs e)
        {
            ToggleFullScreen();
        }

        private void VideoArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                ToggleFullScreen();
                e.Handled = true;
            }
            else if (_isFullScreen)
            {
                OnFullScreenInteraction();
            }
        }

        private void MainWindow_MouseMove(object sender, MouseEventArgs e)
        {
            if (_isFullScreen)
            {
                OnFullScreenInteraction();
            }
        }

        private void MainWindow_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_isFullScreen)
            {
                OnFullScreenInteraction();
            }
        }

        private void ComponentDispatcher_ThreadFilterMessage(ref System.Windows.Interop.MSG msg, ref bool handled)
        {
            if (!_isFullScreen) return;

            if (msg.message == WM_MOUSEMOVE)
            {
                if (GetCursorPos(out POINT pt))
                {
                    if (Math.Abs(pt.X - _lastMouseScreenPos.X) > 2 || Math.Abs(pt.Y - _lastMouseScreenPos.Y) > 2)
                    {
                        _lastMouseScreenPos = pt;
                        OnFullScreenInteraction();
                    }
                }
            }
            else if (msg.message == WM_LBUTTONDOWN || msg.message == WM_RBUTTONDOWN || 
                     msg.message == WM_MBUTTONDOWN || msg.message == WM_MOUSEWHEEL || 
                     msg.message == WM_KEYDOWN || msg.message == WM_SYSKEYDOWN)
            {
                OnFullScreenInteraction();
            }
        }

        private void OnFullScreenInteraction()
        {
            if (!_isFullScreen) return;

            ShowCursorVisual();

            if (PlayerControlsBorder.Visibility != Visibility.Visible)
            {
                PlayerControlsBorder.Visibility = Visibility.Visible;
            }

            _fullScreenAutoHideTimer.Stop();
            _fullScreenAutoHideTimer.Start();
        }

        private void FullScreenAutoHideTimer_Tick(object? sender, EventArgs e)
        {
            if (!_isFullScreen)
            {
                _fullScreenAutoHideTimer.Stop();
                return;
            }

            // Đang hover trên thanh điều khiển -> không ẩn để người dùng thao tác
            if (PlayerControlsBorder.IsMouseOver)
            {
                return;
            }

            // Đang kéo tua video -> không ẩn
            if (_isDraggingTimeline)
            {
                return;
            }

            // Đang mở danh sách dropdown của các ComboBox trên thanh điều khiển -> không ẩn
            if (IsAnyPlayerComboBoxOpen())
            {
                return;
            }

            // Sau 5 giây không tương tác: Ẩn thanh công cụ và ẩn con trỏ chuột
            PlayerControlsBorder.Visibility = Visibility.Collapsed;
            HideCursorVisual();
            _fullScreenAutoHideTimer.Stop();
        }

        private bool IsAnyPlayerComboBoxOpen()
        {
            return (CboSubtitleMode?.IsDropDownOpen == true) ||
                   (CboPlaybackSpeed?.IsDropDownOpen == true) ||
                   (CboAspectRatio?.IsDropDownOpen == true) ||
                   (CboZoom?.IsDropDownOpen == true);
        }

        private void HideCursorVisual()
        {
            if (!_isCursorHidden)
            {
                _isCursorHidden = true;
                Mouse.OverrideCursor = Cursors.None;
                try
                {
                    int safety = 0;
                    while (ShowCursor(false) >= 0 && ++safety < 20) { }
                }
                catch (Exception ex)
                {
                    SafeDiagnosticLogger.Debug("Lỗi ẩn con trỏ chuột bằng Win32 API", ex);
                }
            }
        }

        private void ShowCursorVisual()
        {
            if (_isCursorHidden)
            {
                _isCursorHidden = false;
                Mouse.OverrideCursor = null;
                try
                {
                    int safety = 0;
                    while (ShowCursor(true) < 0 && ++safety < 20) { }
                }
                catch (Exception ex)
                {
                    SafeDiagnosticLogger.Debug("Lỗi hiện con trỏ chuột bằng Win32 API", ex);
                }
            }
        }

        private void ToggleFullScreen()
        {
            if (!_isFullScreen)
            {
                _previousWindowState = WindowState;
                _previousWindowStyle = WindowStyle;
                _previousResizeMode = ResizeMode;
                _wasTopmostBeforeFullscreen = Topmost;

                // 1. Phóng to toàn màn hình không viền, che phủ hoàn toàn thanh tác vụ Taskbar của Windows
                WindowState = WindowState.Normal;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                Topmost = true;
                WindowState = WindowState.Maximized;

                // 2. Ẩn thanh Header trên cùng, Workflow và thanh Status dưới cùng
                TopBarBorder.Visibility = Visibility.Collapsed;
                RowTopBar.Height = new GridLength(0);
                BorderWorkflowWizard.Visibility = Visibility.Collapsed;
                RowWorkflow.Height = new GridLength(0);
                BottomStatusBar.Visibility = Visibility.Collapsed;
                RowStatusBar.Height = new GridLength(0);

                // 3. Ẩn toàn bộ tab cài đặt / danh sách phụ đề bên cạnh và đường chia Splitter
                SidebarBorder.Visibility = Visibility.Collapsed;
                MainSplitter.Visibility = Visibility.Collapsed;
                ColSidebar.Width = new GridLength(0);
                ColSidebar.MinWidth = 0;
                ColSplitter.Width = new GridLength(0);

                _isFullScreen = true;
                BtnFullScreen.Content = "🗗 Thu nhỏ";
                BtnFullScreen.ToolTip = "Thoát toàn màn hình (F11 / Esc / Double-click)";
                TxtStatus.Text = "Đang xem Toàn màn hình (Nhấn F11 hoặc Esc để thu nhỏ).";

                // Bắt đầu đếm 5 giây để tự động ẩn thanh công cụ nếu không có tương tác
                GetCursorPos(out _lastMouseScreenPos);
                _fullScreenAutoHideTimer.Stop();
                _fullScreenAutoHideTimer.Start();
            }
            else
            {
                // Khôi phục cửa sổ bình thường và phục hồi thanh Taskbar
                Topmost = _wasTopmostBeforeFullscreen;
                ResizeMode = _previousResizeMode;
                WindowStyle = _previousWindowStyle;
                WindowState = _previousWindowState;

                // Dừng timer tự ẩn và khôi phục thanh điều khiển, con trỏ chuột
                _fullScreenAutoHideTimer.Stop();
                ShowCursorVisual();
                PlayerControlsBorder.Visibility = Visibility.Visible;

                // Hiện lại Header, Workflow và Status
                TopBarBorder.Visibility = Visibility.Visible;
                RowTopBar.Height = new GridLength(50);
                BorderWorkflowWizard.Visibility = Visibility.Visible;
                RowWorkflow.Height = GridLength.Auto;
                BottomStatusBar.Visibility = Visibility.Visible;
                RowStatusBar.Height = new GridLength(30);

                // Hiện lại Sidebar và Splitter nếu người dùng trước đó mở
                if (_isSidebarExpanded)
                {
                    SidebarBorder.Visibility = Visibility.Visible;
                    MainSplitter.Visibility = Visibility.Visible;
                    ColSidebar.Width = new GridLength(2, GridUnitType.Star);
                    ColSidebar.MinWidth = 350;
                    ColSplitter.Width = new GridLength(5);
                }

                _isFullScreen = false;
                BtnFullScreen.Content = "⛶";
                BtnFullScreen.ToolTip = "Toàn màn hình (F11 / Double-click)";
                TxtStatus.Text = "Đã thoát chế độ toàn màn hình.";
            }

            Dispatcher.InvokeAsync(() => UpdateOverlayBounds(), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void MainWindow_KeyDown(object sender, KeyEventArgs e)
        {
            if (_isFullScreen)
            {
                OnFullScreenInteraction();
            }

            // Tránh bắt phím tắt khi người dùng đang nhập văn bản trong TextBox hoặc PasswordBox
            if (e.OriginalSource is TextBox || e.OriginalSource is PasswordBox)
            {
                return;
            }

            if (e.Key == Key.F11 || e.Key == Key.F)
            {
                ToggleFullScreen();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                if (BorderDelaySpeedModal != null && BorderDelaySpeedModal.Visibility == Visibility.Visible)
                {
                    BorderDelaySpeedModal.Visibility = Visibility.Collapsed;
                    e.Handled = true;
                    return;
                }

                if (BorderPromptPreviewModal != null && BorderPromptPreviewModal.Visibility == Visibility.Visible)
                {
                    BorderPromptPreviewModal.Visibility = Visibility.Collapsed;
                    e.Handled = true;
                    return;
                }

                if (PanelFindReplace != null && PanelFindReplace.Visibility == Visibility.Visible)
                {
                    PanelFindReplace.Visibility = Visibility.Collapsed;
                    e.Handled = true;
                    return;
                }

                if (BorderToast != null && BorderToast.Visibility == Visibility.Visible)
                {
                    _toastTimer?.Stop();
                    BorderToast.Visibility = Visibility.Collapsed;
                    e.Handled = true;
                    return;
                }

                if (_isFullScreen)
                {
                    ToggleFullScreen();
                    e.Handled = true;
                }
            }
            else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                if (e.Key == Key.Z)
                {
                    BtnUndo_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                }
                else if (e.Key == Key.Y)
                {
                    BtnRedo_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                }
                else if (e.Key == Key.F)
                {
                    BtnFindReplace_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                }
                else if (e.Key == Key.M)
                {
                    BtnMergeItems_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                }
                else if (e.Key == Key.D)
                {
                    BtnSplitItem_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                }
            }
            else if (e.Key == Key.Space)
            {
                BtnPlayPause_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.S)
            {
                BtnStop_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.M)
            {
                BtnMuteVideo_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.N)
            {
                BtnMuteDubbing_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.B)
            {
                ToggleSidebar();
                e.Handled = true;
            }
            else if (e.Key == Key.T)
            {
                BtnAlwaysOnTop_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.P)
            {
                BtnSnapshot_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.L)
            {
                BtnLoop_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.C)
            {
                int nextMode = (CboSubtitleMode.SelectedIndex + 1) % 4;
                CboSubtitleMode.SelectedIndex = nextMode;
                e.Handled = true;
            }
            else if (e.Key == Key.D)
            {
                ChkEnableDubbing.IsChecked = ChkEnableDubbing.IsChecked != true;
                e.Handled = true;
            }
            else if (e.Key == Key.Left)
            {
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                {
                    BtnPrevSub_Click(this, new RoutedEventArgs());
                }
                else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    BtnRewind10_Click(this, new RoutedEventArgs());
                }
                else
                {
                    BtnRewind5_Click(this, new RoutedEventArgs());
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Right)
            {
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                {
                    BtnNextSub_Click(this, new RoutedEventArgs());
                }
                else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    BtnForward10_Click(this, new RoutedEventArgs());
                }
                else
                {
                    BtnForward5_Click(this, new RoutedEventArgs());
                }
                e.Handled = true;
            }
            else if (e.Key == Key.Up)
            {
                SliderVolume.Value = Math.Min(100, SliderVolume.Value + 5);
                e.Handled = true;
            }
            else if (e.Key == Key.Down)
            {
                SliderVolume.Value = Math.Max(0, SliderVolume.Value - 5);
                e.Handled = true;
            }
            else if (e.Key == Key.OemOpenBrackets) // Phím [
            {
                StepPlaybackSpeed(-0.25f);
                e.Handled = true;
            }
            else if (e.Key == Key.OemCloseBrackets) // Phím ]
            {
                StepPlaybackSpeed(0.25f);
                e.Handled = true;
            }
            else if (e.Key == Key.Back || e.Key == Key.D0 || e.Key == Key.NumPad0)
            {
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                {
                    SetZoomScale(0.0f);
                }
                else
                {
                    SetPlaybackSpeed(1.0f);
                }
                e.Handled = true;
            }
            else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && (e.Key == Key.OemPlus || e.Key == Key.Add))
            {
                ZoomIn();
                e.Handled = true;
            }
            else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && (e.Key == Key.OemMinus || e.Key == Key.Subtract))
            {
                ZoomOut();
                e.Handled = true;
            }
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[]? files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0)
                {
                    string[] videoExts = { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".flv", ".ts", ".m4v" };
                    string[] subExts = { ".srt", ".vtt", ".ass", ".ssa" };

                    string? videoFile = files.FirstOrDefault(f => videoExts.Contains(Path.GetExtension(f).ToLowerInvariant()));
                    string? subFile = files.FirstOrDefault(f => subExts.Contains(Path.GetExtension(f).ToLowerInvariant()));

                    if (videoFile != null)
                    {
                        OpenVideoFile(videoFile);
                    }

                    if (subFile != null)
                    {
                        LoadSubtitleFile(subFile);
                    }
                    else if (videoFile == null && files.Length > 0)
                    {
                        // Fallback: nếu không khớp extension thông dụng, thử mở theo logic cũ
                        string file = files[0];
                        string ext = Path.GetExtension(file).ToLowerInvariant();
                        if (subExts.Contains(ext))
                        {
                            LoadSubtitleFile(file);
                        }
                        else
                        {
                            OpenVideoFile(file);
                        }
                    }
                }
            }
        }

        #endregion

        private void DgSubtitles_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (DgSubtitles.SelectedItem is SubtitleItem item && _mediaPlayer != null)
            {
                if (_hasEnded)
                {
                    ReplayFromBeginning((long)item.StartTime.TotalMilliseconds);
                }
                else
                {
                    _mediaPlayer.Time = (long)item.StartTime.TotalMilliseconds;
                    _syncEngine.OnSeek(item.StartTime, _subtitleTrack);
                    StartBackgroundWorkerLoop();
                }
            }
        }

        #region Sequential Background Dubbing & Translation

        private void StartBackgroundWorkerLoop()
        {
            if (_subtitleTrack.Count == 0 || string.IsNullOrEmpty(_currentVideoPath))
                return;

            if (_backgroundWorkerTask != null && !_backgroundWorkerTask.IsCompleted)
            {
                return; // Đã đang chạy dưới nền
            }

            _backgroundWorkerCts = new CancellationTokenSource();
            var ct = _backgroundWorkerCts.Token;

            _backgroundWorkerTask = Task.Run(async () =>
            {
                var progress = new Progress<PipelineProgress>(p =>
                {
                    if (_isClosingOrClosed || Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
                        return;

                    _ = Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_isClosingOrClosed) return;
                        if (TxtBackgroundWorkerStatus != null)
                        {
                            TxtBackgroundWorkerStatus.Text = p.Message;
                        }

                        if (ProgressBackgroundWorker != null)
                        {
                            ProgressBackgroundWorker.Value = Math.Max(p.SubtitleProgressPercent, p.TtsProgressPercent);
                        }

                        if (TxtBackgroundWorkerStats != null && _subtitleTrack.Count > 0)
                        {
                            int doneSubs = _subtitleTrack.Items.Count(i => !string.IsNullOrWhiteSpace(i.TranslatedText));
                            int doneTts = _subtitleTrack.Items.Count(i => i.AudioStatus == AudioSynthesisStatus.Completed);
                            TxtBackgroundWorkerStats.Text = $"Dịch {doneSubs}/{_subtitleTrack.Count} | TTS {doneTts}/{_subtitleTrack.Count}";

                            if (BtnRetryFailed != null)
                            {
                                bool hasFailed = _subtitleTrack.Items.Any(i => i.AudioStatus == AudioSynthesisStatus.Failed);
                                BtnRetryFailed.Visibility = hasFailed ? Visibility.Visible : Visibility.Collapsed;
                            }
                        }

                        DgSubtitles.Items.Refresh();
                    }));
                });

                while (!ct.IsCancellationRequested && !_isClosingOrClosed)
                {
                    try
                    {
                        if (_isBackgroundWorkerPaused)
                        {
                            await Task.Delay(1000, ct);
                            continue;
                        }

                        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
                        {
                            break;
                        }

                        bool hasSubtitles = false;
                        TimeSpan currentPos = TimeSpan.Zero;
                        string videoPath = string.Empty;

                        await Dispatcher.InvokeAsync(() =>
                        {
                            if (_isClosingOrClosed) return;
                            SaveUIToSettings();
                            if (_subtitleTrack.Count > 0 && !string.IsNullOrEmpty(_currentVideoPath))
                            {
                                hasSubtitles = true;
                                videoPath = _currentVideoPath;
                                currentPos = TimeSpan.FromMilliseconds(Math.Max(0, _mediaPlayer?.Time ?? 0));
                            }
                        });

                        if (_isClosingOrClosed || ct.IsCancellationRequested)
                        {
                            break;
                        }

                        if (!hasSubtitles || string.IsNullOrEmpty(videoPath))
                        {
                            await Task.Delay(2000, ct);
                            continue;
                        }

                        bool didWork = await _pipelineService.RunSequentialBackgroundStepAsync(
                            videoPath,
                            _subtitleTrack,
                            currentPos,
                            _settings,
                            progress,
                            ct);

                        if (didWork)
                        {
                            // Giãn cách nhẹ giữa các lần gọi API/TTS để an toàn RPM và CPU
                            int delay = Math.Max(500, Math.Min(_settings.RequestDelayMs, 2500));
                            await Task.Delay(delay, ct);
                        }
                        else
                        {
                            // Nếu cửa sổ đang ẩn chạy ngầm và mọi câu đã hoàn tất -> hiện lại cửa sổ thông báo cho người dùng
                            if (!Dispatcher.HasShutdownStarted && !Dispatcher.HasShutdownFinished)
                            {
                                _ = Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    if (!_isClosingOrClosed && !IsVisible)
                                    {
                                        Show();
                                        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
                                        Activate();
                                        _overlayWindow?.Show();
                                        ShowToast("Đã hoàn tất tiến trình xử lý chạy nền!", ToastType.Success);
                                    }
                                }));
                            }
                            // Toàn bộ các câu đã được dịch và tạo TTS xong, nghỉ 3 giây trước khi kiểm tra lại
                            await Task.Delay(3000, ct);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        if (_isClosingOrClosed || ct.IsCancellationRequested || Dispatcher.HasShutdownStarted)
                        {
                            break;
                        }
                        // Lỗi mạng hoặc API tạm thời: thông báo nhẹ nhàng và thử lại sau 6 giây
                        _ = Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!_isClosingOrClosed && TxtBackgroundWorkerStatus != null)
                            {
                                string safeMsg = SecureStorage.SanitizeSecret(ex.Message, _settings.ApiKey);
                                TxtBackgroundWorkerStatus.Text = $"Lỗi mạng/API: {safeMsg} (Tự thử lại sau...)";
                            }
                        }));
                        await Task.Delay(6000, ct);
                    }
                }
            }, ct);
        }

        private void StopBackgroundWorker()
        {
            var cts = _backgroundWorkerCts;
            _backgroundWorkerCts = null;
            try
            {
                cts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                try { cts?.Dispose(); } catch { }
            }
        }

        private void BtnToggleBackgroundWorker_Click(object sender, RoutedEventArgs e)
        {
            _isBackgroundWorkerPaused = !_isBackgroundWorkerPaused;
            if (_isBackgroundWorkerPaused)
            {
                BtnToggleBackgroundWorker.Content = "▶ Tiếp tục ngầm";
                TxtBackgroundWorkerStatus.Text = "Đã tạm dừng tự động dịch & tạo thuyết minh ngầm.";
            }
            else
            {
                BtnToggleBackgroundWorker.Content = "⏸ Tạm dừng ngầm";
                TxtBackgroundWorkerStatus.Text = "Đang tiếp tục tự động dịch & tạo thuyết minh ngầm...";
                StartBackgroundWorkerLoop();
            }
        }

        private void BtnRestartDubbing_Click(object sender, RoutedEventArgs e)
        {
            if (_subtitleTrack.Count == 0 || string.IsNullOrEmpty(_currentVideoPath))
            {
                ShowToast("Chưa có video hoặc phụ đề để làm mới.", ToastType.Warning);
                return;
            }

            var confirm = MessageBox.Show(
                "Bạn có muốn xóa toàn bộ bản dịch và âm thanh hiện tại của video này để tự động dịch và thuyết minh lại từ đầu không?",
                "Xác nhận làm mới",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            StopBackgroundWorker();

            foreach (var item in _subtitleTrack.Items)
            {
                item.TranslatedText = string.Empty;
                item.AudioStatus = AudioSynthesisStatus.NotStarted;
                item.AudioFilePath = null;
            }

            ProjectManager.ClearProjectCache(_currentVideoPath, _settings.CustomCacheDirectory);
            DgSubtitles.Items.Refresh();
            _isBackgroundWorkerPaused = false;
            BtnToggleBackgroundWorker.Content = "⏸ Tạm dừng ngầm";
            TxtBackgroundWorkerStatus.Text = "Đã làm mới! Đang bắt đầu xử lý lại từ đầu...";
            ProgressBackgroundWorker.Value = 0;
            TxtBackgroundWorkerStats.Text = $"0/{_subtitleTrack.Count} câu";

            StartBackgroundWorkerLoop();
        }

        private async void BtnRetryFailed_Click(object sender, RoutedEventArgs e)
        {
            if (_subtitleTrack.Count == 0 || string.IsNullOrEmpty(_currentVideoPath)) return;

            SaveUIToSettings();
            BtnRetryFailed.IsEnabled = false;
            TxtStatus.Text = "Đang thử lại các câu thuyết minh bị lỗi...";

            try
            {
                var progress = new Progress<TtsProgress>(p =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        TxtStatus.Text = p.StatusMessage;
                        DgSubtitles.Items.Refresh();
                    });
                });

                int recovered = await _ttsBatchService.RetryFailedItemsAsync(
                    _currentVideoPath,
                    _subtitleTrack,
                    _settings,
                    progress);

                DgSubtitles.Items.Refresh();
                bool stillHasFailed = _subtitleTrack.Items.Any(i => i.AudioStatus == AudioSynthesisStatus.Failed);
                BtnRetryFailed.Visibility = stillHasFailed ? Visibility.Visible : Visibility.Collapsed;
                TxtStatus.Text = $"Đã khôi phục thành công {recovered} câu thuyết minh.";
            }
            catch (Exception ex)
            {
                TxtStatus.Text = $"Lỗi khi thử lại: {ex.Message}";
            }
            finally
            {
                BtnRetryFailed.IsEnabled = true;
            }
        }

        private void MenuPlaySingleAudio_Click(object sender, RoutedEventArgs e)
        {
            if (DgSubtitles.SelectedItem is SubtitleItem item && !string.IsNullOrEmpty(item.AudioFilePath) && File.Exists(item.AudioFilePath))
            {
                try
                {
                    _previewPlayer.Open(new Uri(item.AudioFilePath));
                    _previewPlayer.Volume = Math.Clamp(_settings.DubbingVolumePercent / 100.0, 0.0, 1.0);
                    _previewPlayer.Play();
                    TxtStatus.Text = $"Đang phát âm thanh câu #{item.Index}...";
                }
                catch (Exception ex)
                {
                    TxtStatus.Text = $"Không thể phát âm thanh câu #{item.Index}: {ex.Message}";
                }
            }
            else
            {
                ShowToast("Câu này chưa có tệp âm thanh thuyết minh.", ToastType.Info);
            }
        }

        private async void MenuRetrySingleAudio_Click(object sender, RoutedEventArgs e)
        {
            if (DgSubtitles.SelectedItem is SubtitleItem item && !string.IsNullOrEmpty(_currentVideoPath))
            {
                string? text = item.GetVietnameseDubbingText(_settings.SourceLanguage);
                if (string.IsNullOrWhiteSpace(text))
                {
                    ShowToast("Câu này chưa có bản dịch tiếng Việt để tạo giọng đọc.", ToastType.Warning);
                    return;
                }

                SaveUIToSettings();
                TxtStatus.Text = $"Đang tạo lại thuyết minh cho câu #{item.Index}...";

                bool ok = await _ttsBatchService.RetrySingleItemAsync(_currentVideoPath, item, _subtitleTrack, _settings);
                DgSubtitles.Items.Refresh();

                if (ok)
                {
                    TxtStatus.Text = $"Đã tạo xong thuyết minh câu #{item.Index}!";
                }
                else
                {
                    TxtStatus.Text = $"Tạo thuyết minh câu #{item.Index} thất bại.";
                }

                bool hasFailed = _subtitleTrack.Items.Any(i => i.AudioStatus == AudioSynthesisStatus.Failed);
                BtnRetryFailed.Visibility = hasFailed ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void MenuRetryAllFailed_Click(object sender, RoutedEventArgs e)
        {
            BtnRetryFailed_Click(sender, e);
        }

        private void MenuClearSingleAudio_Click(object sender, RoutedEventArgs e)
        {
            if (DgSubtitles.SelectedItem is SubtitleItem item)
            {
                if (!string.IsNullOrEmpty(item.AudioFilePath) && File.Exists(item.AudioFilePath))
                {
                    try { File.Delete(item.AudioFilePath); }
                    catch (Exception ex) { SafeDiagnosticLogger.Debug($"Lỗi xóa file âm thanh câu #{item.Index}", ex); }
                }
                item.AudioFilePath = null;
                item.AudioStatus = AudioSynthesisStatus.Pending;
                DgSubtitles.Items.Refresh();
                if (!string.IsNullOrEmpty(_currentVideoPath))
                {
                    ProjectManager.SaveProjectState(_currentVideoPath, _subtitleTrack, _settings.CustomCacheDirectory);
                }
                TxtStatus.Text = $"Đã xóa âm thanh câu #{item.Index}.";
            }
        }

        #endregion

        #region Piper TTS Voice Test

        private async void BtnTestVoiceSample_Click(object sender, RoutedEventArgs e)
        {
            string sample = TxtVoiceSampleText.Text.Trim();
            if (string.IsNullOrEmpty(sample)) sample = "Xin chào, đây là giọng đọc tiếng Việt.";

            SaveUIToSettings();
            BtnTestVoiceSample.IsEnabled = false;
            TxtStatus.Text = "Đang tạo thử giọng nói tiếng Việt...";

            try
            {
                // Dọn dẹp file temp trước đó nếu có
                if (!string.IsNullOrEmpty(_lastPreviewTempFile) && File.Exists(_lastPreviewTempFile))
                {
                    try
                    {
                        _previewPlayer.Close();
                        File.Delete(_lastPreviewTempFile);
                    }
                    catch (Exception ex)
                    {
                        SafeDiagnosticLogger.Debug("Lỗi dọn tệp preview tạm cũ", ex);
                    }
                }

                string tempWav = Path.Combine(Path.GetTempPath(), $"vietdub_sample_{Guid.NewGuid():N}.wav");
                await _ttsEngine.SynthesizeAsync(sample, tempWav, _settings.SelectedVoice, _settings.SpeechRate);

                if (File.Exists(tempWav))
                {
                    _lastPreviewTempFile = tempWav;
                    _previewPlayer.Open(new Uri(tempWav));
                    _previewPlayer.Volume = Math.Clamp(_settings.DubbingVolumePercent / 100.0, 0.0, 1.0);
                    _previewPlayer.Play();
                    TxtStatus.Text = "Đang phát âm thanh thử nghiệm.";
                }
            }
            catch (Exception ex)
            {
                ShowActionableErrorDialog(
                    "Lỗi tạo âm thanh thử nghiệm Piper TTS",
                    ex.Message,
                    "1. Đảm bảo tệp piper.exe tồn tại trong thư mục 'piper/' hoặc PATH hệ thống.\n2. Đảm bảo mô hình giọng đọc (.onnx và .onnx.json) nằm trong thư mục 'voices/'.\n3. Kiểm tra quyền truy cập thư mục tạm trên Windows.\n4. Thử giảm bớt độ dài câu văn mẫu hoặc chọn giọng đọc khác.");
                TxtStatus.Text = "Lỗi thử giọng đọc.";
            }
            finally
            {
                BtnTestVoiceSample.IsEnabled = true;
            }
        }

        #endregion

        #region API Settings Actions

        private void BtnOpenApiKeyGuide_Click(object sender, RoutedEventArgs e)
        {
            var guideWindow = new ApiKeyGuideWindow
            {
                Owner = this
            };

            if (guideWindow.ShowDialog() == true)
            {
                if (!string.IsNullOrEmpty(guideWindow.AppliedBaseUrl))
                {
                    TxtApiBaseUrl.Text = guideWindow.AppliedBaseUrl;
                }

                if (!string.IsNullOrEmpty(guideWindow.AppliedModel))
                {
                    CboModels.Text = guideWindow.AppliedModel;
                }

                if (!string.IsNullOrEmpty(guideWindow.AppliedKeyHint))
                {
                    TxtKeyFormatHint.Text = $"💡 {guideWindow.AppliedKeyHint}";
                }

                // Tự động chuyển chọn tương ứng trên ComboBox Preset
                if (guideWindow.AppliedProviderName?.Contains("Gemini") == true)
                {
                    SelectPresetByTag("gemini");
                }
                else if (guideWindow.AppliedProviderName?.Contains("Groq") == true)
                {
                    SelectPresetByTag("groq");
                }
                else if (guideWindow.AppliedProviderName?.Contains("OpenRouter") == true)
                {
                    SelectPresetByTag("openrouter");
                }
                else if (guideWindow.AppliedProviderName?.Contains("Cloudflare") == true)
                {
                    SelectPresetByTag("cloudflare");
                }

                // Focus vào ô nhập API Key để người dùng dán key vào ngay
                if (TxtApiKeyPlain.Visibility == Visibility.Visible)
                {
                    TxtApiKeyPlain.Focus();
                    TxtApiKeyPlain.SelectAll();
                }
                else
                {
                    PbApiKey.Focus();
                }

                TxtStatus.Text = $"Đã áp dụng mẫu {guideWindow.AppliedProviderName}! Hãy dán API Key vào và bấm 'Lưu Cài Đặt'.";
            }
        }

        private void SelectPresetByTag(string tag)
        {
            if (CboPresetProvider == null) return;
            foreach (var item in CboPresetProvider.Items.OfType<ComboBoxItem>())
            {
                if (item.Tag?.ToString() == tag)
                {
                    CboPresetProvider.SelectedItem = item;
                    break;
                }
            }
        }

        private void CboPresetProvider_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || CboPresetProvider.SelectedItem is not ComboBoxItem item) return;
            string? tag = item.Tag?.ToString();

            switch (tag)
            {
                case "gemini":
                    TxtApiBaseUrl.Text = "https://generativelanguage.googleapis.com/v1beta/openai/";
                    CboModels.Text = "gemini-3.8-flash";
                    TxtKeyFormatHint.Text = "💡 Dạng Key mẫu Google Gemini: Bắt đầu bằng AIzaSy... (khoảng 39 ký tự). Model đề xuất: gemini-3.8-flash.";
                    break;

                case "groq":
                    TxtApiBaseUrl.Text = "https://api.groq.com/openai/v1";
                    CboModels.Text = "llama-3.3-70b-versatile";
                    TxtKeyFormatHint.Text = "💡 Dạng Key mẫu GroqCloud: Bắt đầu bằng gsk_... (khoảng 56 ký tự).";
                    break;

                case "openrouter":
                    TxtApiBaseUrl.Text = "https://openrouter.ai/api/v1";
                    CboModels.Text = "google/gemini-flash-1.5";
                    TxtKeyFormatHint.Text = "💡 Dạng Key mẫu OpenRouter: Bắt đầu bằng sk-or-v1-...";
                    break;

                case "cloudflare":
                    TxtApiBaseUrl.Text = "https://api.cloudflare.com/client/v4/accounts/{ACCOUNT_ID}/ai/v1";
                    CboModels.Text = "@cf/meta/llama-3.1-8b-instruct";
                    TxtKeyFormatHint.Text = "💡 Dạng Key mẫu Cloudflare: Token Bearer 40 ký tự. Lưu ý thay {ACCOUNT_ID} bằng Account ID của bạn.";
                    break;

                case "openai":
                    TxtApiBaseUrl.Text = "https://api.openai.com/v1";
                    CboModels.Text = "gpt-4o-mini";
                    TxtKeyFormatHint.Text = "💡 Dạng Key mẫu OpenAI: Bắt đầu bằng sk-proj-...";
                    break;

                case "ollama":
                    TxtApiBaseUrl.Text = "http://localhost:11434/v1";
                    CboModels.Text = "qwen2.5:7b";
                    PbApiKey.Password = "";
                    TxtApiKeyPlain.Text = "";
                    TxtKeyFormatHint.Text = "💡 Ollama Local chạy hoàn toàn offline trên máy tính, không cần API Key.";
                    break;

                case "custom":
                    TxtApiBaseUrl.Text = "http://localhost:8000/v1";
                    CboModels.Text = "default";
                    TxtKeyFormatHint.Text = "💡 Máy chủ tương thích OpenAI nội bộ hoặc proxy riêng.";
                    break;
            }

            // Đồng bộ với ProviderProfileManager và DPAPI Key
            if (!string.IsNullOrEmpty(tag))
            {
                ProviderProfileManager.EnsureProfilesInitialized(_settings);
                var matchedProfile = _settings.ProviderProfiles.FirstOrDefault(p =>
                    p.Name.Contains(tag, StringComparison.OrdinalIgnoreCase) ||
                    p.ProviderType.ToString().Equals(tag, StringComparison.OrdinalIgnoreCase));

                if (matchedProfile != null)
                {
                    _settings.ActiveProfileId = matchedProfile.Id;
                    if (!string.IsNullOrEmpty(matchedProfile.ApiKey))
                    {
                        PbApiKey.Password = matchedProfile.ApiKey;
                        TxtApiKeyPlain.Text = matchedProfile.ApiKey;
                    }
                }
            }
        }

        private void BtnQuickOpenKeyUrl_Click(object sender, RoutedEventArgs e)
        {
            string? tag = (CboPresetProvider.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            string url = tag switch
            {
                "gemini" => "https://aistudio.google.com/app/apikey",
                "groq" => "https://console.groq.com/keys",
                "openrouter" => "https://openrouter.ai/keys",
                "cloudflare" => "https://dash.cloudflare.com/",
                "openai" => "https://platform.openai.com/api-keys",
                _ => "https://aistudio.google.com/app/apikey"
            };

            try
            {
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                    (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                     !uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new ArgumentException("Liên kết không hợp lệ.");
                }

                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = uri.AbsoluteUri,
                    UseShellExecute = true
                };
                using var proc = System.Diagnostics.Process.Start(psi);
                TxtStatus.Text = $"Đang mở trình duyệt web lấy Key: {url}";
            }
            catch (Exception ex)
            {
                ShowToast($"Không thể mở trình duyệt: {ex.Message}. Địa chỉ: {url}", ToastType.Warning, "Lỗi mở liên kết");
            }
        }

        private void HideApiKeyPlain()
        {
            _apiKeyAutoHideTimer.Stop();
            if (TxtApiKeyPlain.Visibility == Visibility.Visible)
            {
                PbApiKey.Password = TxtApiKeyPlain.Text;
                TxtApiKeyPlain.Visibility = Visibility.Collapsed;
                PbApiKey.Visibility = Visibility.Visible;
                BtnToggleShowApiKey.Content = "👁️ Hiện";
                BtnToggleShowApiKey.ToolTip = "Hiện API Key (có cảnh báo và tự động ẩn)";
            }
        }

        private void BtnToggleShowApiKey_Click(object sender, RoutedEventArgs e)
        {
            if (TxtApiKeyPlain.Visibility == Visibility.Visible)
            {
                HideApiKeyPlain();
            }
            else
            {
                var confirm = MessageBox.Show(
                    "Cảnh báo bảo mật: Khóa API là thông tin riêng tư nhạy cảm. Bạn có chắc chắn muốn hiển thị trực tiếp trên màn hình không?\n\n(Để đảm bảo an toàn, khóa sẽ tự động ẩn lại sau 15 giây).",
                    "Cảnh báo hiển thị API Key",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);

                if (confirm != MessageBoxResult.Yes) return;

                TxtApiKeyPlain.Text = PbApiKey.Password;
                PbApiKey.Visibility = Visibility.Collapsed;
                TxtApiKeyPlain.Visibility = Visibility.Visible;
                BtnToggleShowApiKey.Content = "🔒 Ẩn";
                BtnToggleShowApiKey.ToolTip = "Ẩn ngay API Key";

                _apiKeyAutoHideTimer.Stop();
                _apiKeyAutoHideTimer.Start();
            }
        }

        private async void BtnTestApi_Click(object sender, RoutedEventArgs e)
        {
            SaveUIToSettings();
            BtnTestApi.IsEnabled = false;
            TxtApiTestResult.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11)); // Cam
            TxtApiTestResult.Text = "Đang kết nối thử tới API...";

            try
            {
                var validation = ApiEndpointValidator.ValidateUrl(_settings.BaseUrl);
                if (!validation.IsValid)
                {
                    TxtApiTestResult.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68)); // Đỏ
                    TxtApiTestResult.Text = $"✗ Lỗi URL: {validation.ErrorMessage}";
                    return;
                }

                bool success = await _translationProvider.TestConnectionAsync(_settings.BaseUrl, _settings.ApiKey, _settings.SelectedModel);
                if (success)
                {
                    TxtApiTestResult.Foreground = new SolidColorBrush(Color.FromRgb(16, 185, 129)); // Xanh lá
                    string note = validation.WarningMessage != null ? $"\n{validation.WarningMessage}" : "";
                    TxtApiTestResult.Text = $"✓ Kết nối thành công! API hoạt động tốt.{note}";
                }
                else
                {
                    TxtApiTestResult.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68)); // Đỏ
                    TxtApiTestResult.Text = "✗ Kết nối thất bại. Hãy kiểm tra lại Base URL, API Key hoặc Model.";
                }
            }
            catch (ApiAuthenticationException)
            {
                TxtApiTestResult.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                TxtApiTestResult.Text = $"✗ Lỗi xác thực (401/403): Khóa API Key không chính xác hoặc tài khoản không có quyền truy cập model này.";
            }
            catch (ApiRateLimitException)
            {
                TxtApiTestResult.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                TxtApiTestResult.Text = $"✗ Lỗi giới hạn tốc độ (Rate Limit 429): API bị quá tải hoặc hết quota tạm thời.";
            }
            catch (ApiProtocolException protoEx)
            {
                TxtApiTestResult.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                TxtApiTestResult.Text = $"✗ Lỗi giao thức bảo mật: {protoEx.Message}";
            }
            catch (Exception ex)
            {
                string safeMsg = SecureStorage.SanitizeSecret(ex.Message, _settings.ApiKey);
                TxtApiTestResult.Foreground = new SolidColorBrush(Color.FromRgb(239, 68, 68));
                TxtApiTestResult.Text = $"✗ Lỗi: {safeMsg}";
            }
            finally
            {
                BtnTestApi.IsEnabled = true;
            }
        }

        private async void BtnScanModels_Click(object sender, RoutedEventArgs e)
        {
            SaveUIToSettings();
            BtnScanModels.IsEnabled = false;
            TxtStatus.Text = "Đang quét danh sách model từ API...";

            try
            {
                var models = await _translationProvider.GetAvailableModelsAsync(_settings.BaseUrl, _settings.ApiKey);
                if (models.Count > 0)
                {
                    CboModels.ItemsSource = models;
                    CboModels.IsDropDownOpen = true;
                    TxtStatus.Text = $"Đã tìm thấy {models.Count} model.";
                }
                else
                {
                    ShowToast("Endpoint này không trả về danh sách model tự động. Bạn vẫn có thể tự gõ tên model vào ô.", ToastType.Info);
                    TxtStatus.Text = "Không quét được model tự động.";
                }
            }
            catch (Exception ex)
            {
                string safeMsg = SecureStorage.SanitizeSecret(ex.Message, _settings.ApiKey);
                ShowActionableErrorDialog(
                    "Lỗi khi quét danh sách mô hình từ API",
                    safeMsg,
                    "1. Kiểm tra lại Base URL xem đã chính xác chưa (ví dụ https://generativelanguage.googleapis.com/v1beta/openai cho Gemini).\n2. Kiểm tra lại API Key xem có còn hạn mức hoặc hợp lệ không.\n3. Bạn có thể tự gõ tên model vào ô Model ID mà không cần quét tự động.");
            }
            finally
            {
                BtnScanModels.IsEnabled = true;
            }
        }

        private void BtnSaveSettings_Click(object sender, RoutedEventArgs e)
        {
            SaveUIToSettings();
            ShowToast("Đã lưu cấu hình an toàn vào hệ thống (Windows DPAPI)!", ToastType.Success);
            TxtStatus.Text = "Đã lưu cài đặt.";
        }

        private void SliderBatchSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded) return;
            if (TxtBatchSize != null) TxtBatchSize.Text = ((int)SliderBatchSize.Value).ToString();
        }

        private void SliderSpeechRate_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded) return;
            if (TxtSpeechRate != null) TxtSpeechRate.Text = $"{SliderSpeechRate.Value:F1}x";
        }

        private void ChkAutoFitSpeechRate_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            _settings.AutoFitSpeechRate = ChkAutoFitSpeechRate.IsChecked == true;
            if (PanelMaxAutoSpeed != null)
            {
                PanelMaxAutoSpeed.Visibility = _settings.AutoFitSpeechRate ? Visibility.Visible : Visibility.Collapsed;
            }
            SecureStorage.SaveSettings(_settings);
        }

        private void SliderMaxAutoSpeed_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded) return;
            if (TxtMaxAutoSpeed != null) TxtMaxAutoSpeed.Text = $"{SliderMaxAutoSpeed.Value:0.00}x";
            _settings.MaxAutoSpeechRate = Math.Round(SliderMaxAutoSpeed.Value, 2);
            SecureStorage.SaveSettings(_settings);
        }

        private void SliderDubbingQuick_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded || _settings == null) return;
            int vol = (int)SliderDubbingQuick.Value;
            if (TxtDubbingQuick != null) TxtDubbingQuick.Text = $"{vol}%";
            if (SliderDubbingVolume != null && (int)SliderDubbingVolume.Value != vol)
            {
                SliderDubbingVolume.Value = vol;
            }
            if (TxtDubbingVolume != null) TxtDubbingVolume.Text = $"{vol}%";
            _settings.DubbingVolumePercent = vol;
            if (_syncEngine != null)
            {
                _syncEngine.DubbingVolumePercent = vol;
            }
        }

        private void SliderDubbingVolume_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded || _settings == null) return;
            int vol = (int)SliderDubbingVolume.Value;
            if (TxtDubbingVolume != null) TxtDubbingVolume.Text = $"{vol}%";
            if (SliderDubbingQuick != null && (int)SliderDubbingQuick.Value != vol)
            {
                SliderDubbingQuick.Value = vol;
            }
            if (TxtDubbingQuick != null) TxtDubbingQuick.Text = $"{vol}%";
            _settings.DubbingVolumePercent = vol;
            if (_syncEngine != null)
            {
                _syncEngine.DubbingVolumePercent = vol;
            }
        }

        private void ChkEnableDucking_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded || _settings == null) return;
            bool enable = ChkEnableDucking.IsChecked == true;
            _settings.EnableAudioDucking = enable;
            if (_syncEngine != null)
            {
                _syncEngine.EnableAudioDucking = enable;
            }
            if (PanelDuckingSlider != null)
            {
                PanelDuckingSlider.Visibility = enable ? Visibility.Visible : Visibility.Collapsed;
            }
            SecureStorage.SaveSettings(_settings);
        }

        private void SliderDucking_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded) return;
            int ducking = (int)SliderDucking.Value;
            if (TxtDucking != null) TxtDucking.Text = $"{ducking}%";
            _settings.OriginalAudioVolumePercent = ducking;
            if (_syncEngine != null)
            {
                _syncEngine.DuckingVolumePercent = ducking;
            }
        }

        private void SliderFontSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!IsLoaded || _settings == null) return;
            int size = (int)SliderFontSize.Value;
            if (TxtFontSize != null) TxtFontSize.Text = $"{size}px";
            _settings.SubtitleFontSize = size;
            if (_mediaPlayer != null)
            {
                UpdateSubtitleOverlay(TimeSpan.FromMilliseconds(_mediaPlayer.Time));
            }
        }

        private void BtnClearCache_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_currentVideoPath))
            {
                ShowToast("Chưa mở video nào để xóa bộ nhớ đệm.", ToastType.Warning);
                return;
            }

            var result = MessageBox.Show(
                "Bạn có chắc chắn muốn xóa toàn bộ bản dịch và âm thanh đã lưu của video này?\n(Tệp video gốc tuyệt đối không bị ảnh hưởng)",
                "Xác nhận xóa bộ nhớ đệm",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                _syncEngine.OnStop();
                ProjectManager.ClearProjectCache(_currentVideoPath, _settings.CustomCacheDirectory);
                foreach (var item in _subtitleTrack.Items)
                {
                    item.TranslatedText = string.Empty;
                    item.AudioStatus = AudioSynthesisStatus.Pending;
                    item.AudioFilePath = null;
                }
                DgSubtitles.Items.Refresh();
                BorderSubtitleOverlay.Visibility = Visibility.Collapsed;
                _overlayWindow?.HideSubtitle();
                UpdateCacheStatsUI();
                ShowToast("Đã xóa bộ nhớ đệm của video này thành công.", ToastType.Success);
                TxtStatus.Text = "Đã xóa bộ nhớ đệm dự án.";
            }
        }

        private void BtnOpenCacheManager_Click(object sender, RoutedEventArgs e)
        {
            var window = new CacheManagerWindow(_settings.CustomCacheDirectory)
            {
                Owner = this
            };
            window.ShowDialog();
            UpdateCacheStatsUI();
        }

        private void BtnQuickCleanupCache_Click(object sender, RoutedEventArgs e)
        {
            var confirm = MessageBox.Show(
                "Bạn có muốn dọn dẹp các thư mục bộ nhớ đệm cũ không được mở trong hơn 30 ngày qua không?",
                "Xác nhận dọn dẹp",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            int cleaned = ProjectManager.CleanupOldCaches(TimeSpan.FromDays(30), 5L * 1024 * 1024 * 1024, _settings.CustomCacheDirectory);
            UpdateCacheStatsUI();
            ShowToast($"Đã dọn dẹp {cleaned} thư mục bộ nhớ đệm cũ (>30 ngày).", ToastType.Success);
        }

        private void UpdateCacheStatsUI()
        {
            _ = UpdateCacheStatsUIAsync();
        }

        private async Task UpdateCacheStatsUIAsync()
        {
            try
            {
                string videoPath = _currentVideoPath;
                string customCacheDir = _settings.CustomCacheDirectory;

                var (currentText, totalText) = await Task.Run(() =>
                {
                    string curText = "Dung lượng cache video hiện tại: Chưa mở video";
                    if (!string.IsNullOrEmpty(videoPath))
                    {
                        string projectDir = ProjectManager.GetProjectDirectory(videoPath, customCacheDir);
                        long currentBytes = ProjectManager.GetDirectorySize(projectDir);
                        curText = $"Dung lượng cache video hiện tại: {ProjectCacheInfo.FormatBytes(currentBytes)} ({Path.GetFileName(videoPath)})";
                    }

                    // Chỉ gọi GetAllProjectCaches 1 lần duy nhất thay vì 2 lần
                    var allCaches = ProjectManager.GetAllProjectCaches(customCacheDir);
                    long totalBytes = allCaches.Sum(c => c.TotalSizeBytes);
                    string totText = $"Tổng bộ nhớ đệm hệ thống: {ProjectCacheInfo.FormatBytes(totalBytes)} ({allCaches.Count} dự án)";
                    return (curText, totText);
                });

                if (TxtCurrentVideoCacheInfo != null) TxtCurrentVideoCacheInfo.Text = currentText;
                if (TxtTotalCacheInfo != null) TxtTotalCacheInfo.Text = totalText;
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Debug("Lỗi cập nhật hiển thị kích thước bộ nhớ đệm", ex);
            }
        }

        #endregion

        #region VLC Engine Updates

        private async Task CheckVlcUpdateSilentlyAsync()
        {
            // Trì hoãn 2.5 giây để tránh làm chậm tiến trình mở ứng dụng
            await Task.Delay(2500);

            try
            {
                string currentVersion = VlcUpdateService.DetectCurrentVlcVersion(_settings.CurrentVlcVersion);
                var updateInfo = await _vlcUpdateService.CheckForUpdatesAsync(currentVersion);

                if (updateInfo.HasUpdate)
                {
                    Dispatcher.Invoke(() =>
                    {
                        PromptUserForVlcUpdate(updateInfo);
                    });
                }
            }
            catch
            {
                // Kiểm tra ngầm nếu gặp lỗi mạng thì bỏ qua, không làm gián đoạn người dùng
            }
        }

        private async void PromptUserForVlcUpdate(VlcUpdateInfo info)
        {
            string sizeInfo = !string.IsNullOrEmpty(info.FormattedDownloadSize) ? $"\n• Dung lượng tải về: {info.FormattedDownloadSize}" : "";
            string notesInfo = !string.IsNullOrEmpty(info.ReleaseNotes) ? $"\n• Ghi chú phát hành: {info.ReleaseNotes}" : "";

            var result = MessageBox.Show(
                $"Đã có bản cập nhật LibVLC chính thức từ VideoLAN:\n\n" +
                $"• Phiên bản hiện tại: v{info.CurrentVersion}\n" +
                $"• Phiên bản mới: v{info.LatestVersion}" +
                $"{sizeInfo}" +
                $"{notesInfo}\n\n" +
                "Bạn có muốn tải và chuẩn bị cập nhật phiên bản mới này không?\n" +
                "(Gói sẽ được xác minh mã băm SHA-512, phòng chống Zip Slip và tự động sao lưu phiên bản cũ trước khi thay thế).",
                "Cập nhật VLC Engine",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                await PerformVlcUpdateAsync(info);
            }
        }

        private async void BtnCheckVlcUpdate_Click(object sender, RoutedEventArgs e)
        {
            BtnCheckVlcUpdate.IsEnabled = false;
            BtnCheckVlcUpdateTab.IsEnabled = false;
            BtnCheckVlcUpdate.Content = "⏳ Đang kiểm tra...";
            TxtStatus.Text = "Đang kiểm tra bản cập nhật VLC mới nhất từ VideoLAN...";

            try
            {
                string currentVersion = VlcUpdateService.DetectCurrentVlcVersion(_settings.CurrentVlcVersion);
                var updateInfo = await _vlcUpdateService.CheckForUpdatesAsync(currentVersion);

                if (updateInfo.HasUpdate)
                {
                    PromptUserForVlcUpdate(updateInfo);
                }
                else if (!string.IsNullOrEmpty(updateInfo.LatestVersion))
                {
                    ShowToast($"Bạn đang sử dụng phiên bản LibVLC mới nhất (v{currentVersion}) từ VideoLAN.", ToastType.Success);
                    TxtStatus.Text = $"VLC đang ở phiên bản mới nhất: v{currentVersion}";
                }
                else
                {
                    ShowActionableErrorDialog(
                        "Không thể kiểm tra bản cập nhật VLC",
                        updateInfo.StatusMessage,
                        "1. Kiểm tra kết nối Internet của máy tính.\n2. Đảm bảo máy tính có thể kết nối tới api.nuget.org.\n3. Kiểm tra cài đặt tường lửa hoặc mạng nội bộ.");
                    TxtStatus.Text = "Không thể kiểm tra cập nhật VLC.";
                }
            }
            catch (Exception ex)
            {
                ShowActionableErrorDialog(
                    "Lỗi khi kiểm tra cập nhật VLC",
                    ex.Message,
                    "1. Kiểm tra kết nối mạng Internet.\n2. Thử lại sau ít phút.");
                TxtStatus.Text = "Lỗi kiểm tra cập nhật VLC.";
            }
            finally
            {
                string currentVersion = VlcUpdateService.DetectCurrentVlcVersion(_settings.CurrentVlcVersion);
                BtnCheckVlcUpdate.Content = $"🔄 VLC v{currentVersion}";
                BtnCheckVlcUpdate.IsEnabled = true;
                BtnCheckVlcUpdateTab.IsEnabled = true;
            }
        }

        private async Task PerformVlcUpdateAsync(VlcUpdateInfo info)
        {
            string latestVersion = info.LatestVersion;
            BtnCheckVlcUpdate.IsEnabled = false;
            BtnCheckVlcUpdateTab.IsEnabled = false;
            PanelTaskProgress.Visibility = Visibility.Visible;
            TxtTaskProgress.Text = $"Đang tải gói cập nhật VLC v{latestVersion} ({info.FormattedDownloadSize}) từ VideoLAN...";
            TxtStatus.Text = $"Đang tải VLC v{latestVersion}...";

            var progress = new Progress<double>(percent =>
            {
                ProgressTask.Value = percent;
                TxtTaskProgress.Text = $"Đang tải gói cập nhật VLC v{latestVersion} ({percent:F0}%)...";
            });

            try
            {
                string targetDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "libvlc", "win-x64");
                bool success = await _vlcUpdateService.DownloadAndExtractUpdateAsync(
                    latestVersion,
                    targetDir,
                    progress,
                    info.ExpectedSha512);

                if (success)
                {
                    _settings.CurrentVlcVersion = latestVersion;
                    SecureStorage.SaveSettings(_settings);

                    TxtVlcVersionStatus.Text = $"Phiên bản hiện tại: v{latestVersion}";
                    BtnCheckVlcUpdate.Content = $"🔄 VLC v{latestVersion}";

                    var restart = MessageBox.Show(
                        $"Đã tải và chuẩn bị bản cập nhật VLC v{latestVersion} thành công!\n" +
                        "(Gói nhị phân x64 đã được xác minh toàn vẹn và đưa vào thư mục chờ an toàn).\n\n" +
                        "Bạn có muốn khởi động lại ứng dụng ngay bây giờ để áp dụng thư viện mới không?",
                        "Cập nhật VLC thành công",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Information);

                    if (restart == MessageBoxResult.Yes)
                    {
                        RestartApplication();
                        return;
                    }
                    else
                    {
                        TxtStatus.Text = $"VLC v{latestVersion} sẽ tự động được áp dụng trong lần mở ứng dụng tiếp theo.";
                    }
                }
            }
            catch (Exception ex)
            {
                ShowActionableErrorDialog(
                    "Lỗi khi tải hoặc xác minh bản cập nhật VLC",
                    ex.Message,
                    "1. Kiểm tra kết nối mạng trong quá trình tải gói NuGet.\n2. Đảm bảo ổ đĩa còn dung lượng trống.\n3. Ứng dụng đã tự động bảo toàn phiên bản cũ không bị ảnh hưởng.");
                TxtStatus.Text = "Cập nhật VLC thất bại.";
            }
            finally
            {
                PanelTaskProgress.Visibility = Visibility.Collapsed;
                BtnCheckVlcUpdate.IsEnabled = true;
                BtnCheckVlcUpdateTab.IsEnabled = true;
            }
        }

        private void ChkAutoCheckVlc_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            _settings.AutoCheckVlcUpdates = ChkAutoCheckVlc.IsChecked == true;
            SecureStorage.SaveSettings(_settings);
        }

        #endregion

        #region Theme Management

        private void BtnToggleTheme_Click(object sender, RoutedEventArgs e)
        {
            bool isDark = !string.Equals(_settings.AppTheme, "Light", StringComparison.OrdinalIgnoreCase);
            ApplyAppTheme(isDark ? AppTheme.Light : AppTheme.Dark);
        }

        private void CboThemeSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CboThemeSelector?.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                if (Enum.TryParse<AppTheme>(tag, out var chosenTheme))
                {
                    bool isCurrentDark = !string.Equals(_settings.AppTheme, "Light", StringComparison.OrdinalIgnoreCase);
                    AppTheme currentTheme = isCurrentDark ? AppTheme.Dark : AppTheme.Light;
                    if (chosenTheme != currentTheme)
                    {
                        ApplyAppTheme(chosenTheme);
                    }
                }
            }
        }

        private void ApplyAppTheme(AppTheme theme)
        {
            _settings.AppTheme = theme.ToString();
            ThemeManager.ApplyTheme(theme);

            if (BtnToggleTheme != null)
            {
                BtnToggleTheme.Content = theme == AppTheme.Dark ? "🌙" : "☀️";
            }

            if (CboThemeSelector != null && CboThemeSelector.SelectedIndex != (int)theme)
            {
                CboThemeSelector.SelectedIndex = (int)theme;
            }

            SecureStorage.SaveSettings(_settings);
            UpdateWorkflowState();
            ShowToast($"Đã chuyển sang giao diện {(theme == AppTheme.Dark ? "Tối (Dark)" : "Sáng (Light)")}", ToastType.Info);
        }

        #endregion

        #region Session Resume

        private void CheckAndPromptResumeSession()
        {
            if (!string.IsNullOrEmpty(_settings.LastOpenedVideoPath) &&
                File.Exists(_settings.LastOpenedVideoPath) &&
                string.IsNullOrEmpty(_currentVideoPath))
            {
                if (BorderResumePrompt != null)
                {
                    BorderResumePrompt.Visibility = Visibility.Visible;
                    string videoName = Path.GetFileName(_settings.LastOpenedVideoPath);
                    string posInfo = _settings.LastPlaybackPositionMs > 0 ? $" (vị trí: {FormatTime(TimeSpan.FromMilliseconds(_settings.LastPlaybackPositionMs))})" : "";
                    if (TxtResumeProjectName != null)
                    {
                        TxtResumeProjectName.Text = $"Tệp video: {videoName}{posInfo}";
                    }
                }
            }
            else
            {
                if (BorderResumePrompt != null)
                {
                    BorderResumePrompt.Visibility = Visibility.Collapsed;
                }
            }
        }

        private void BtnResumeLastProject_Click(object sender, RoutedEventArgs e)
        {
            if (BorderResumePrompt != null)
            {
                BorderResumePrompt.Visibility = Visibility.Collapsed;
            }

            if (!string.IsNullOrEmpty(_settings.LastOpenedVideoPath) && File.Exists(_settings.LastOpenedVideoPath))
            {
                string videoPath = _settings.LastOpenedVideoPath;
                string subPath = _settings.LastOpenedSubtitlePath ?? string.Empty;
                long resumePos = _settings.LastPlaybackPositionMs;

                OpenVideoFile(videoPath);

                if (!string.IsNullOrEmpty(subPath) && File.Exists(subPath) && _subtitleTrack.Count == 0)
                {
                    LoadSubtitleFile(subPath);
                }

                if (resumePos > 0 && _mediaPlayer != null)
                {
                    Dispatcher.InvokeAsync(async () =>
                    {
                        await Task.Delay(500);
                        if (_mediaPlayer != null && _mediaPlayer.IsSeekable)
                        {
                            _mediaPlayer.Time = resumePos;
                            UpdateTimeDisplay(TimeSpan.FromMilliseconds(resumePos));
                        }
                    });
                }

                ShowToast($"Đã tiếp tục dự án: {Path.GetFileName(videoPath)}", ToastType.Success);
            }
            else
            {
                ShowToast("Không tìm thấy tệp video của dự án gần nhất.", ToastType.Warning);
            }
        }

        private void BtnDismissResume_Click(object sender, RoutedEventArgs e)
        {
            if (BorderResumePrompt != null)
            {
                BorderResumePrompt.Visibility = Visibility.Collapsed;
            }

            _settings.LastOpenedVideoPath = string.Empty;
            _settings.LastOpenedSubtitlePath = string.Empty;
            _settings.LastPlaybackPositionMs = 0;
            SecureStorage.SaveSettings(_settings);
        }

        #endregion

        #region Workflow Wizard & Gating

        private void Step1_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            BtnOpenVideo_Click(sender, null!);
        }

        private void Step2_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            BtnOpenSubtitle_Click(sender, null!);
        }

        private void Step3_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (MainTabs != null)
            {
                MainTabs.SelectedIndex = 0; // Tab 1: Phụ Đề & Dịch
            }
        }

        private void Step4_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (MainTabs != null)
            {
                MainTabs.SelectedIndex = 2; // Tab 3: Thuyết Minh (TTS)
            }
        }

        private void Step5_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!string.IsNullOrEmpty(_currentVideoPath) && _mediaPlayer != null)
            {
                if (!_mediaPlayer.IsPlaying)
                {
                    BtnPlayPause_Click(sender, null!);
                }
            }
            else
            {
                ShowToast("Vui lòng mở video và chuẩn bị phụ đề để xem hoặc xuất kết quả.", ToastType.Info);
            }
        }

        public void UpdateWorkflowState()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(UpdateWorkflowState);
                return;
            }

            try
            {
                bool hasVideo = !string.IsNullOrEmpty(_currentVideoPath) && File.Exists(_currentVideoPath);
                int total = _subtitleTrack.Count;
                bool hasSubtitles = total > 0;
                int translated = hasSubtitles ? _subtitleTrack.Items.Count(i => !string.IsNullOrWhiteSpace(i.TranslatedText)) : 0;
                int missingTrans = total - translated;
                int audioReady = hasSubtitles ? _subtitleTrack.Items.Count(i => i.AudioStatus == AudioSynthesisStatus.Completed || (!string.IsNullOrEmpty(i.AudioFilePath) && File.Exists(i.AudioFilePath))) : 0;
                int failed = hasSubtitles ? _subtitleTrack.Items.Count(i => i.AudioStatus == AudioSynthesisStatus.Failed) : 0;

                var brushSuccess = (Brush)Application.Current.FindResource("AccentSuccess");
                var brushPrimary = (Brush)Application.Current.FindResource("AccentPrimary");
                var brushWarning = (Brush)Application.Current.FindResource("AccentWarning");
                var brushMuted = (Brush)Application.Current.FindResource("TextMuted");

                // Step 1: Video
                if (TxtStep1Badge != null && StepBorder1 != null)
                {
                    if (hasVideo)
                    {
                        TxtStep1Badge.Text = "✓";
                        TxtStep1Badge.Background = brushSuccess;
                        StepBorder1.BorderBrush = brushSuccess;
                        StepBorder1.BorderThickness = new Thickness(1.5);
                    }
                    else
                    {
                        TxtStep1Badge.Text = "1";
                        TxtStep1Badge.Background = brushPrimary;
                        StepBorder1.BorderBrush = Brushes.Transparent;
                        StepBorder1.BorderThickness = new Thickness(0);
                    }
                }

                // Step 2: Subtitle
                if (TxtStep2Badge != null && StepBorder2 != null)
                {
                    if (hasSubtitles)
                    {
                        TxtStep2Badge.Text = "✓";
                        TxtStep2Badge.Background = brushSuccess;
                        StepBorder2.BorderBrush = brushSuccess;
                        StepBorder2.BorderThickness = new Thickness(1.5);
                    }
                    else if (hasVideo)
                    {
                        TxtStep2Badge.Text = "2";
                        TxtStep2Badge.Background = brushPrimary;
                        StepBorder2.BorderBrush = Brushes.Transparent;
                        StepBorder2.BorderThickness = new Thickness(0);
                    }
                    else
                    {
                        TxtStep2Badge.Text = "2";
                        TxtStep2Badge.Background = brushMuted;
                        StepBorder2.BorderBrush = Brushes.Transparent;
                        StepBorder2.BorderThickness = new Thickness(0);
                    }
                }

                // Step 3: Translation
                if (TxtStep3Badge != null && StepBorder3 != null)
                {
                    if (hasSubtitles && translated == total && total > 0)
                    {
                        TxtStep3Badge.Text = "✓";
                        TxtStep3Badge.Background = brushSuccess;
                        StepBorder3.BorderBrush = brushSuccess;
                        StepBorder3.BorderThickness = new Thickness(1.5);
                    }
                    else if (hasSubtitles && translated > 0)
                    {
                        TxtStep3Badge.Text = "3";
                        TxtStep3Badge.Background = brushWarning;
                        StepBorder3.BorderBrush = brushWarning;
                        StepBorder3.BorderThickness = new Thickness(1.5);
                    }
                    else if (hasSubtitles)
                    {
                        TxtStep3Badge.Text = "3";
                        TxtStep3Badge.Background = brushPrimary;
                        StepBorder3.BorderBrush = Brushes.Transparent;
                        StepBorder3.BorderThickness = new Thickness(0);
                    }
                    else
                    {
                        TxtStep3Badge.Text = "3";
                        TxtStep3Badge.Background = brushMuted;
                        StepBorder3.BorderBrush = Brushes.Transparent;
                        StepBorder3.BorderThickness = new Thickness(0);
                    }
                }

                // Step 4: TTS Dubbing
                if (TxtStep4Badge != null && StepBorder4 != null)
                {
                    if (hasSubtitles && audioReady == total && total > 0)
                    {
                        TxtStep4Badge.Text = "✓";
                        TxtStep4Badge.Background = brushSuccess;
                        StepBorder4.BorderBrush = brushSuccess;
                        StepBorder4.BorderThickness = new Thickness(1.5);
                    }
                    else if (hasSubtitles && audioReady > 0)
                    {
                        TxtStep4Badge.Text = "4";
                        TxtStep4Badge.Background = brushWarning;
                        StepBorder4.BorderBrush = brushWarning;
                        StepBorder4.BorderThickness = new Thickness(1.5);
                    }
                    else if (translated > 0)
                    {
                        TxtStep4Badge.Text = "4";
                        TxtStep4Badge.Background = brushPrimary;
                        StepBorder4.BorderBrush = Brushes.Transparent;
                        StepBorder4.BorderThickness = new Thickness(0);
                    }
                    else
                    {
                        TxtStep4Badge.Text = "4";
                        TxtStep4Badge.Background = brushMuted;
                        StepBorder4.BorderBrush = Brushes.Transparent;
                        StepBorder4.BorderThickness = new Thickness(0);
                    }
                }

                // Step 5: Preview & Export
                if (TxtStep5Badge != null && StepBorder5 != null)
                {
                    if (hasVideo && hasSubtitles && audioReady > 0)
                    {
                        TxtStep5Badge.Text = "✓";
                        TxtStep5Badge.Background = brushSuccess;
                        StepBorder5.BorderBrush = brushSuccess;
                        StepBorder5.BorderThickness = new Thickness(1.5);
                    }
                    else if (hasSubtitles && translated > 0)
                    {
                        TxtStep5Badge.Text = "5";
                        TxtStep5Badge.Background = brushPrimary;
                        StepBorder5.BorderBrush = Brushes.Transparent;
                        StepBorder5.BorderThickness = new Thickness(0);
                    }
                    else
                    {
                        TxtStep5Badge.Text = "5";
                        TxtStep5Badge.Background = brushMuted;
                        StepBorder5.BorderBrush = Brushes.Transparent;
                        StepBorder5.BorderThickness = new Thickness(0);
                    }
                }

                // Stats Text
                if (TxtWorkflowStats != null)
                {
                    if (total == 0)
                    {
                        TxtWorkflowStats.Text = "Sẵn sàng: 0 câu | Đã dịch: 0 | Đã tạo audio: 0";
                    }
                    else
                    {
                        string failedInfo = failed > 0 ? $" (lỗi: {failed})" : "";
                        TxtWorkflowStats.Text = $"Tổng: {total} câu | Đã dịch: {translated}/{total} (còn {missingTrans}) | Âm thanh: {audioReady}/{total}{failedInfo}";
                    }
                }

                // Gating Buttons
                if (BtnPlayPause != null) BtnPlayPause.IsEnabled = hasVideo;
                if (BtnStop != null) BtnStop.IsEnabled = hasVideo;
                if (SliderTimeline != null) SliderTimeline.IsEnabled = hasVideo;
                if (BtnRewind5 != null) BtnRewind5.IsEnabled = hasVideo;
                if (BtnForward5 != null) BtnForward5.IsEnabled = hasVideo;
                if (BtnSnapshot != null) BtnSnapshot.IsEnabled = hasVideo;

                if (BtnPrevSub != null) BtnPrevSub.IsEnabled = hasSubtitles;
                if (BtnNextSub != null) BtnNextSub.IsEnabled = hasSubtitles;
                if (BtnExportSubtitle != null) BtnExportSubtitle.IsEnabled = hasSubtitles && translated > 0;
                if (BtnToggleBackgroundWorker != null) BtnToggleBackgroundWorker.IsEnabled = hasSubtitles;
                if (BtnRestartDubbing != null) BtnRestartDubbing.IsEnabled = hasSubtitles;
            }
            catch (Exception ex)
            {
                SafeDiagnosticLogger.Debug("Lỗi cập nhật gating giao diện", ex);
            }
        }

        #endregion

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                // Kiểm tra nếu tiến trình dịch & thuyết minh ngầm đang chạy
                bool isWorkerActive = _backgroundWorkerTask != null &&
                                      !_backgroundWorkerTask.IsCompleted &&
                                      !_isBackgroundWorkerPaused &&
                                      _subtitleTrack.Count > 0;

                if (isWorkerActive)
                {
                    string status = TxtBackgroundWorkerStats?.Text ?? "Đang có tiến trình dịch hoặc thuyết minh chạy ngầm.";
                    var confirmDialog = new ClosingWorkflowConfirmationWindow(status)
                    {
                        Owner = this
                    };

                    bool? result = confirmDialog.ShowDialog();
                    if (result != true || confirmDialog.Choice == CloseActionChoice.Cancel)
                    {
                        e.Cancel = true;
                        return;
                    }

                    if (confirmDialog.Choice == CloseActionChoice.RunInBackground)
                    {
                        e.Cancel = true;
                        WindowState = WindowState.Minimized;
                        ShowToast("Tiến trình đang tiếp tục chạy ngầm. Bấm mở lại ứng dụng bất cứ lúc nào.", ToastType.Info);
                        return;
                    }

                    if (confirmDialog.Choice == CloseActionChoice.SaveAndExit)
                    {
                        StopBackgroundWorker();
                        if (!string.IsNullOrEmpty(_currentVideoPath) && _subtitleTrack.Count > 0)
                        {
                            ProjectManager.SaveProjectState(_currentVideoPath, _subtitleTrack, _settings.CustomCacheDirectory, _settings, _currentSubtitlePath);
                        }
                    }
                    else if (confirmDialog.Choice == CloseActionChoice.DiscardAndExit)
                    {
                        StopBackgroundWorker();
                    }
                }

                try
                {
                    _overlayWindow?.Close();
                }
                catch (Exception ex)
                {
                    SafeDiagnosticLogger.Debug("Lỗi đóng overlayWindow", ex);
                }

                StopBackgroundWorker();

                System.Windows.Interop.ComponentDispatcher.ThreadFilterMessage -= ComponentDispatcher_ThreadFilterMessage;
                _fullScreenAutoHideTimer.Stop();
                _apiKeyAutoHideTimer.Stop();
                ShowCursorVisual();

                _syncEngine.Dispose();

                try
                {
                    _previewPlayer.Close();
                    if (!string.IsNullOrEmpty(_lastPreviewTempFile) && File.Exists(_lastPreviewTempFile))
                    {
                        File.Delete(_lastPreviewTempFile);
                    }
                }
                catch (Exception ex)
                {
                    SafeDiagnosticLogger.Debug("Lỗi dọn previewPlayer hoặc file temp khi đóng app", ex);
                }

                // Lưu trạng thái phiên làm việc gần nhất để hỗ trợ resume
                if (!string.IsNullOrEmpty(_currentVideoPath))
                {
                    _settings.LastOpenedVideoPath = _currentVideoPath;
                    _settings.LastOpenedSubtitlePath = _currentSubtitlePath;
                    _settings.LastPlaybackPositionMs = _mediaPlayer?.Time ?? 0;
                    SecureStorage.SaveSettings(_settings);

                    if (_subtitleTrack.Count > 0)
                    {
                        ProjectManager.SaveProjectState(_currentVideoPath, _subtitleTrack, _settings.CustomCacheDirectory, _settings, _currentSubtitlePath);
                    }
                }

                _isClosingOrClosed = true;
                if (Application.Current != null)
                {
                    Application.Current.ShutdownMode = ShutdownMode.OnMainWindowClose;
                }

                var mpToDispose = _mediaPlayer;
                var vlcToDispose = _libVLC;
                _mediaPlayer = null;
                _libVLC = null;

                if (VlcVideoView != null)
                {
                    VlcVideoView.MediaPlayer = null;
                }

                if (mpToDispose != null)
                {
                    mpToDispose.TimeChanged -= MediaPlayer_TimeChanged;
                    mpToDispose.LengthChanged -= MediaPlayer_LengthChanged;
                    mpToDispose.Playing -= MediaPlayer_Playing;
                    mpToDispose.Paused -= MediaPlayer_Paused;
                    mpToDispose.EndReached -= MediaPlayer_EndReached;
                }

                if (mpToDispose != null || vlcToDispose != null)
                {
                    var disposeTask = Task.Run(() =>
                    {
                        try
                        {
                            mpToDispose?.Stop();
                            mpToDispose?.Media?.Dispose();
                            mpToDispose?.Dispose();
                        }
                        catch { }

                        try
                        {
                            vlcToDispose?.Dispose();
                        }
                        catch { }
                    });
                    disposeTask.Wait(1500);
                }
            }
            catch
            {
                // Bỏ qua lỗi dọn dẹp khi tắt app
            }

            base.OnClosing(e);
        }

        protected override void OnClosed(EventArgs e)
        {
            _isClosingOrClosed = true;
            base.OnClosed(e);
            Application.Current?.Shutdown();
        }

        #region Toast Notification & Actionable Error Dialog

        public void ShowToast(string message, ToastType type = ToastType.Info, string? title = null, string? actionText = null, Action? actionCallback = null)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (BorderToast == null) return;

                TxtToastMessage.Text = message;
                TxtToastTitle.Text = title ?? (type switch
                {
                    ToastType.Success => "Thành công",
                    ToastType.Warning => "Cảnh báo",
                    ToastType.Error => "Lỗi",
                    _ => "Thông báo"
                });

                TxtToastIcon.Text = type switch
                {
                    ToastType.Success => "✅",
                    ToastType.Warning => "⚠️",
                    ToastType.Error => "❌",
                    _ => "ℹ️"
                };

                BorderToast.BorderBrush = type switch
                {
                    ToastType.Success => new SolidColorBrush(Color.FromRgb(16, 185, 129)), // #10B981
                    ToastType.Warning => new SolidColorBrush(Color.FromRgb(245, 158, 11)), // #F59E0B
                    ToastType.Error => new SolidColorBrush(Color.FromRgb(239, 68, 68)),    // #EF4444
                    _ => new SolidColorBrush(Color.FromRgb(56, 189, 248))                 // #38BDF8
                };

                if (!string.IsNullOrEmpty(actionText) && actionCallback != null)
                {
                    BtnToastAction.Content = actionText;
                    BtnToastAction.Visibility = Visibility.Visible;
                    _toastActionCallback = actionCallback;
                }
                else
                {
                    BtnToastAction.Visibility = Visibility.Collapsed;
                    _toastActionCallback = null;
                }

                BorderToast.Visibility = Visibility.Visible;

                _toastTimer?.Stop();
                _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
                _toastTimer.Tick += (s, e) =>
                {
                    _toastTimer.Stop();
                    BorderToast.Visibility = Visibility.Collapsed;
                };
                _toastTimer.Start();
            }));
        }

        private void BtnToastClose_Click(object sender, RoutedEventArgs e)
        {
            _toastTimer?.Stop();
            BorderToast.Visibility = Visibility.Collapsed;
        }

        private void BtnToastAction_Click(object sender, RoutedEventArgs e)
        {
            _toastTimer?.Stop();
            BorderToast.Visibility = Visibility.Collapsed;
            _toastActionCallback?.Invoke();
        }

        public void ShowActionableErrorDialog(string title, string cause, string actionableSteps)
        {
            ActionableErrorWindow.Show(this, title, cause, actionableSteps);
        }

        #endregion

        #region New Advanced Features (Project Workspace, Timeline Preview, Quality Checker, Batch Queue, Glossary, Safe Logging, Offline Mode)

        public void UpdateTimelinePreview()
        {
            if (CanvasTimelinePreview == null || _subtitleTrack == null || _subtitleTrack.Count == 0)
            {
                CanvasTimelinePreview?.Children.Clear();
                return;
            }

            double width = CanvasTimelinePreview.ActualWidth;
            double height = CanvasTimelinePreview.ActualHeight > 0 ? CanvasTimelinePreview.ActualHeight : 7;
            if (width <= 0) return;

            long totalMs = _mediaPlayer != null && _mediaPlayer.Length > 0
                ? _mediaPlayer.Length
                : (long)_subtitleTrack.Items.Last().EndTime.TotalMilliseconds;

            if (totalMs <= 0) return;

            CanvasTimelinePreview.Children.Clear();

            foreach (var item in _subtitleTrack.Items)
            {
                double left = (item.StartTime.TotalMilliseconds / totalMs) * width;
                double rectWidth = Math.Max(2, ((item.EndTime - item.StartTime).TotalMilliseconds / totalMs) * width);

                var rect = new System.Windows.Shapes.Rectangle
                {
                    Width = rectWidth,
                    Height = height,
                    RadiusX = 1,
                    RadiusY = 1,
                    Tag = item,
                    Cursor = Cursors.Hand
                };

                // Màu sắc trực quan theo trạng thái
                if (item.AudioStatus == AudioSynthesisStatus.Completed)
                {
                    rect.Fill = new SolidColorBrush(Color.FromRgb(16, 185, 129)); // Green
                }
                else if (item.AudioStatus == AudioSynthesisStatus.Failed)
                {
                    rect.Fill = new SolidColorBrush(Color.FromRgb(239, 68, 68)); // Red
                }
                else if (item.AudioStatus == AudioSynthesisStatus.Processing)
                {
                    rect.Fill = new SolidColorBrush(Color.FromRgb(56, 189, 248)); // Light blue
                }
                else if (!string.IsNullOrWhiteSpace(item.TranslatedText))
                {
                    rect.Fill = new SolidColorBrush(Color.FromRgb(245, 158, 11)); // Amber
                }
                else
                {
                    rect.Fill = new SolidColorBrush(Color.FromRgb(100, 116, 139)); // Gray
                }

                rect.ToolTip = $"#{item.Index} [{FormatTime(item.StartTime)} -> {FormatTime(item.EndTime)}]\n{item.OriginalText}\n{item.TranslatedText}";

                rect.MouseLeftButtonDown += (s, e) =>
                {
                    e.Handled = true;
                    if (_mediaPlayer != null && _mediaPlayer.IsSeekable)
                    {
                        _mediaPlayer.Time = (long)item.StartTime.TotalMilliseconds;
                        UpdateTimeDisplay(item.StartTime);
                    }
                };

                Canvas.SetLeft(rect, left);
                Canvas.SetTop(rect, 0);
                CanvasTimelinePreview.Children.Add(rect);
            }
        }

        private void CanvasTimelinePreview_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateTimelinePreview();
        }

        private void CanvasTimelinePreview_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (CanvasTimelinePreview == null || _mediaPlayer == null || _mediaPlayer.Length <= 0) return;

            double clickX = e.GetPosition(CanvasTimelinePreview).X;
            double width = CanvasTimelinePreview.ActualWidth;
            if (width <= 0) return;

            double ratio = Math.Clamp(clickX / width, 0.0, 1.0);
            long targetMs = (long)(ratio * _mediaPlayer.Length);

            if (_mediaPlayer.IsSeekable)
            {
                _mediaPlayer.Time = targetMs;
                UpdateTimeDisplay(TimeSpan.FromMilliseconds(targetMs));
            }
        }

        private void BtnProjectMenu_Click(object sender, RoutedEventArgs e)
        {
            if (BtnProjectMenu.ContextMenu != null)
            {
                BtnProjectMenu.ContextMenu.PlacementTarget = BtnProjectMenu;
                BtnProjectMenu.ContextMenu.IsOpen = true;
            }
        }

        private async void MenuOpenProject_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Mở gói dự án Late Media (.vdp)",
                Filter = "Gói Dự Án Late Media (*.vdp)|*.vdp|Tất cả tệp (*.*)|*.*"
            };

            if (dialog.ShowDialog() == true)
            {
                try
                {
                    var state = await ProjectWorkspaceService.ImportProjectPackageAsync(
                        dialog.FileName,
                        _subtitleTrack,
                        _settings.CustomCacheDirectory);

                    _currentVideoPath = state.VideoPath;
                    _currentSubtitlePath = state.SubtitlePath;
                    if (state.Glossary != null) _currentGlossaryPackage = state.Glossary;

                    if (File.Exists(_currentVideoPath))
                    {
                        OpenVideoFile(_currentVideoPath);
                    }

                    RefreshSubtitlesView();

                    if (state.LastPlaybackPositionMs > 0 && _mediaPlayer != null)
                    {
                        _ = Dispatcher.InvokeAsync(async () =>
                        {
                            await Task.Delay(500);
                            if (_mediaPlayer != null && _mediaPlayer.IsSeekable)
                            {
                                _mediaPlayer.Time = state.LastPlaybackPositionMs;
                                UpdateTimeDisplay(TimeSpan.FromMilliseconds(state.LastPlaybackPositionMs));
                            }
                        });
                    }

                    _settings.LastOpenedProjectPath = dialog.FileName;
                    SecureStorage.SaveSettings(_settings);

                    ShowToast($"Đã nạp gói dự án thành công: {Path.GetFileName(dialog.FileName)}", ToastType.Success);
                }
                catch (Exception ex)
                {
                    ShowActionableErrorDialog("Lỗi mở gói dự án", ex.Message, "Kiểm tra tệp .vdp có bị hỏng hoặc tệp video gốc còn tồn tại trên máy tính.");
                }
            }
        }

        private async void MenuSaveProject_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_currentVideoPath))
            {
                ShowToast("Chưa có video nào đang mở để lưu dự án.", ToastType.Warning);
                return;
            }

            var dialog = new SaveFileDialog
            {
                Title = "Lưu gói dự án Late Media (.vdp)",
                Filter = "Gói Dự Án Late Media (*.vdp)|*.vdp",
                FileName = $"{Path.GetFileNameWithoutExtension(_currentVideoPath)}_project.vdp"
            };

            if (dialog.ShowDialog() == true)
            {
                try
                {
                    long currentPos = _mediaPlayer?.Time ?? 0;
                    await ProjectWorkspaceService.ExportProjectPackageAsync(
                        dialog.FileName,
                        _currentVideoPath,
                        _subtitleTrack,
                        _settings,
                        _currentGlossaryPackage,
                        currentPos);

                    _settings.LastOpenedProjectPath = dialog.FileName;
                    SecureStorage.SaveSettings(_settings);

                    ShowToast($"Đã lưu gói dự án thành công: {Path.GetFileName(dialog.FileName)}", ToastType.Success);
                }
                catch (Exception ex)
                {
                    ShowActionableErrorDialog("Lỗi lưu gói dự án", ex.Message, "Kiểm tra quyền ghi thư mục và dung lượng ổ cứng.");
                }
            }
        }

        private void BtnCheckQuality_Click(object sender, RoutedEventArgs e)
        {
            if (_subtitleTrack == null || _subtitleTrack.Count == 0)
            {
                ShowToast("Vui lòng mở phụ đề trước khi kiểm tra chất lượng.", ToastType.Warning);
                return;
            }

            var report = SubtitleQualityChecker.CheckQuality(_subtitleTrack, _settings.MaxAutoSpeechRate);
            var win = new SubtitleQualityReportWindow(report) { Owner = this };
            if (win.ShowDialog() == true && win.SelectedSubtitleIndex.HasValue)
            {
                int targetIndex = win.SelectedSubtitleIndex.Value;
                var found = _subtitlesObservable.FirstOrDefault(i => i.Index == targetIndex);
                if (found != null)
                {
                    DgSubtitles.SelectedItem = found;
                    DgSubtitles.ScrollIntoView(found);

                    if (_mediaPlayer != null && _mediaPlayer.IsSeekable)
                    {
                        _mediaPlayer.Time = (long)found.StartTime.TotalMilliseconds;
                        UpdateTimeDisplay(found.StartTime);
                    }
                }
            }
        }

        private void BtnGlossary_Click(object sender, RoutedEventArgs e)
        {
            var win = new GlossaryCharacterWindow(_currentGlossaryPackage) { Owner = this };
            if (win.ShowDialog() == true)
            {
                _currentGlossaryPackage = win.ResultPackage;
                _settings.GlossaryTerms = GlossaryManager.BuildPromptInstructions(_currentGlossaryPackage);
                if (TxtGlossary != null)
                {
                    TxtGlossary.Text = _settings.GlossaryTerms;
                }
                SecureStorage.SaveSettings(_settings);
                ShowToast("Đã cập nhật hồ sơ nhân vật và từ điển thuật ngữ thành công!", ToastType.Success);
            }
        }

        private void BtnBatchProcessing_Click(object sender, RoutedEventArgs e)
        {
            if (_batchQueue == null)
            {
                _batchQueue = new BatchProcessingQueue(_pipelineService);
            }

            var win = new BatchProcessingWindow(_batchQueue, _settings) { Owner = this };
            win.Show();
        }

        private void BtnOfflineStatus_Click(object sender, RoutedEventArgs e)
        {
            _settings.ForceOfflineMode = !_settings.ForceOfflineMode;
            if (ChkForceOfflineMode != null)
            {
                ChkForceOfflineMode.IsChecked = _settings.ForceOfflineMode;
            }
            UpdateOfflineStatusUi();
            ShowToast(
                _settings.ForceOfflineMode ? "Đã bật Chế độ ngoại tuyến (Offline)" : "Đã chuyển sang Chế độ trực tuyến",
                ToastType.Info);
        }

        private void ChkForceOfflineMode_Changed(object sender, RoutedEventArgs e)
        {
            _settings.ForceOfflineMode = ChkForceOfflineMode.IsChecked == true;
            UpdateOfflineStatusUi();
        }

        private void UpdateOfflineStatusUi()
        {
            _ = UpdateOfflineStatusUiAsync();
        }

        private async Task UpdateOfflineStatusUiAsync()
        {
            bool isOffline = await Task.Run(() => OfflineModeService.IsOffline(_settings));
            if (BtnOfflineStatus != null)
            {
                if (isOffline)
                {
                    BtnOfflineStatus.Content = "🟠 Ngoại tuyến";
                    BtnOfflineStatus.Background = new SolidColorBrush(Color.FromRgb(124, 45, 18));
                    BtnOfflineStatus.ToolTip = "Đang ở Chế độ ngoại tuyến: Video, phụ đề và Piper TTS chạy offline. Bấm để chuyển sang Trực tuyến.";
                }
                else
                {
                    BtnOfflineStatus.Content = "🟢 Trực tuyến";
                    BtnOfflineStatus.Background = new SolidColorBrush(Color.FromRgb(6, 78, 59));
                    BtnOfflineStatus.ToolTip = "Kết nối mạng hoạt động bình thường. Bấm để bật Chế độ ngoại tuyến.";
                }
            }
            string offlineHeader = isOffline
                ? "🟠 Đang ngoại tuyến (Bấm để bật Trực tuyến)"
                : "🟢 Đang trực tuyến (Bấm để bật Ngoại tuyến)";
            if (MenuItemOfflineStatus != null)
            {
                MenuItemOfflineStatus.Header = offlineHeader;
            }
            if (CmdMenuOfflineStatus != null)
            {
                CmdMenuOfflineStatus.Header = offlineHeader;
            }
        }

        private async void BtnExportDiagnosticBundle_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Xuất gói chẩn đoán hệ thống an toàn (Diagnostics)",
                Filter = "Gói Chẩn Đoán Late Media (*.zip)|*.zip",
                FileName = $"LateMedia_Diagnostics_{DateTime.Now:yyyyMMdd_HHmmss}.zip"
            };

            if (dialog.ShowDialog() == true)
            {
                try
                {
                    await SafeDiagnosticLogger.ExportDiagnosticBundleAsync(dialog.FileName, _settings);
                    ShowToast($"Đã xuất gói chẩn đoán an toàn: {Path.GetFileName(dialog.FileName)}", ToastType.Success);
                }
                catch (Exception ex)
                {
                    ShowActionableErrorDialog("Lỗi xuất gói chẩn đoán", ex.Message, "Kiểm tra quyền ghi thư mục lưu.");
                }
            }
        }

        private static void RestartApplication()
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
            {
                // Trì hoãn 1 giây ngầm để đảm bảo ứng dụng hiện tại shutdown hoàn toàn và giải phóng khóa file DLL
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
                };
                psi.Environment["VIETDUB_RESTART_EXE"] = exePath;
                psi.ArgumentList.Add("/d");
                psi.ArgumentList.Add("/c");
                psi.ArgumentList.Add("timeout /t 1 /nobreak > nul & start \"\" \"%VIETDUB_RESTART_EXE%\"");
                using var restartProc = System.Diagnostics.Process.Start(psi);
            }
            Application.Current.Shutdown();
        }

        private async void BtnCheckAppUpdate_Click(object sender, RoutedEventArgs e)
        {
            ShowToast("Đang kiểm tra bản cập nhật ứng dụng...", ToastType.Info);
            try
            {
                string manifestUrl = AppConstants.OfficialUpdateManifestUrl;
                var result = await _appUpdateService.CheckForUpdatesAsync(AppConstants.CurrentAppVersion, manifestUrl);

                if (result.HasUpdate && result.Manifest != null)
                {
                    var msg = $"Đã có bản cập nhật Late Media v{result.LatestVersion}!\n\n" +
                              $"Ghi chú phát hành:\n{result.Manifest.ReleaseNotes}\n\n" +
                              "Bản cập nhật đã được xác thực chữ ký số RSA-SHA256 và mã SHA-256.\n" +
                              "Bạn có muốn tải xuống và cài đặt ngay không?";
                    var answer = MessageBox.Show(msg, "Cập Nhật Ứng Dụng", MessageBoxButton.YesNo, MessageBoxImage.Information);
                    if (answer != MessageBoxResult.Yes) return;

                    ShowToast($"Đang tải bản cập nhật v{result.LatestVersion}...", ToastType.Info);
                    var progress = new Progress<double>(p => TxtStatus.Text = $"Đang tải bản cập nhật v{result.LatestVersion}: {p:F0}%");
                    bool staged = await _appUpdateService.StageUpdateAsync(result.Manifest, AppDomain.CurrentDomain.BaseDirectory, progress);
                    if (staged)
                    {
                        var restart = MessageBox.Show(
                            $"Đã tải và xác minh toàn vẹn Late Media v{result.LatestVersion} thành công.\n\nKhởi động lại ngay để áp dụng bản cập nhật?",
                            "Sẵn Sàng Cập Nhật",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Question);
                        if (restart == MessageBoxResult.Yes)
                        {
                            RestartApplication();
                        }
                        else
                        {
                            TxtStatus.Text = $"Bản cập nhật v{result.LatestVersion} sẽ được áp dụng khi mở ứng dụng lần tới.";
                        }
                    }
                }
                else
                {
                    ShowToast(result.StatusMessage, result.StatusMessage.Contains("từ chối") ? ToastType.Warning : ToastType.Success);
                }
            }
            catch (Exception ex)
            {
                ShowToast($"Không thể kiểm tra hoặc tải cập nhật: {ex.Message}", ToastType.Warning);
            }
        }

        #endregion
    }
}
