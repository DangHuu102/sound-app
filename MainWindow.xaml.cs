using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using YoutubeExplode;
using YoutubeExplode.Common;
using YoutubeExplode.Playlists;
using YoutubeExplode.Videos;
using YoutubeExplode.Videos.Streams;

namespace soundapp
{
    public enum RepeatMode
    {
        Off = 0,
        All = 1,
        One = 2
    }

    public partial class MainWindow : Window
    {
        private IWavePlayer? _waveOut;
        private MMDevice? _activeWasapiDevice;
        private MediaFoundationReader? _mfReader;
        private VarispeedSampleProvider? _varispeedProvider;
        private AudioDspPipeline? _dspPipeline;

        private readonly YoutubeClient _youtube = new();
        private Forms.NotifyIcon _notifyIcon = null!;
        private System.Drawing.Icon? _customTrayIcon;

        private string? _soundFilePath;
        private string? _currentThumbnailUrl;
        private string? _currentYoutubeUrl;
        private string? _currentSourceUrl;
        private string _currentSongTitle = "Chưa có bài hát đang phát";
        private string _currentArtistName = "Sound Studio";
        private string _currentCodecLabel = "DSP 32-bit";

        private AudioDeviceService? _audioService;
        private bool _isUpdatingSlider = false;
        private bool _isSyncingAppVolume = false;
        private bool _isPopulatingOutputDevices = false;
        private float _appVolume = 1.0f;
        private float _preMuteAppVolume = 1.0f;
        private bool _isAppMuted = false;

        private bool _isPlaying = false;
        private bool _isManualStop = false;
        private RepeatMode _repeatMode = RepeatMode.Off;
        private bool _isDiscoverLoading = false;
        private bool _isOpeningMiniPlayer = false;
        private bool _isAiSearchMode = false;
        private bool _isFocusMode = false;
        private bool _hasRecordedCompleteSignal = false;
        private int _currentTrackSessionUid = 0;
        private string _libraryFilter = "all"; // all | playlist | favorites
        private string _activeStageTab = "discover"; // discover | lyrics | library | queue | audiolab | local

        // Real-time 10-band DSP Equalizer state
        private bool _eqEnabled = true;
        private string _activeEqPresetKey = "flat";
        private readonly float[] _eqGainsDb = new float[10];
        private readonly Slider[] _eqSliders = new Slider[10];
        private readonly TextBlock[] _eqValueLabels = new TextBlock[10];
        private readonly Dictionary<string, Button> _eqPresetButtons = new(StringComparer.OrdinalIgnoreCase);
        private bool _isUpdatingEqUi = true;
        private bool _isUpdatingSpatialUi = true;
        private bool _isPaintingEqCurve = false;
        private float _preAmpDb = 0f;
        private float _stereoWidth = 1.0f;
        private float _balance = 0f;
        private float _playbackSpeed = 1.0f;
        private float _reverbMix = 0.0f;
        private bool _loudnessNormEnabled = false;
        private bool _crossfeedEnabled = false;
        private bool _pauseOnDeviceUnplug = true;
        private string _inspectedTrackSource = "";
        private int _playlistSortMode = 0; // 0 = Mặc định, 1 = Tên A-Z, 2 = Nghệ sĩ A-Z

        // A-B Section Loop & Gapless Next-Track Stream Preloader
        private TimeSpan? _abLoopStart;
        private TimeSpan? _abLoopEnd;
        private string? _prefetchedNextUrl;
        private int _prefetchInFlight = 0;
        private int _autoHealAttempts = 0;

        // Global Hardware Media Keys + Rich System Tray Controls + Session Resume
        private GlobalMediaKeyService? _mediaKeyService;
        private Forms.ToolStripMenuItem? _trayNowPlayingItem;
        private Forms.ToolStripMenuItem? _trayPlayPauseItem;
        private Forms.ToolStripMenuItem? _trayMuteItem;
        private double _pendingResumePositionSeconds = 0.0;
        private int _seekTickSaveCounter = 0;
        private CancellationTokenSource? _localScanCts;

        // Real-time 20-bar FFT Visualizer (3 Studio Modes) & Ambient Palette
        private const int SpectrumBarCount = 20;
        private readonly Border[] _fftBars = new Border[SpectrumBarCount];
        private readonly Border[] _fftPeakCaps = new Border[SpectrumBarCount];
        private readonly float[] _fftValues = new float[SpectrumBarCount];
        private readonly float[] _fftPeakHolds = new float[SpectrumBarCount];
        private int _visualizerMode = 0; // 0 = Cột phổ, 1 = Sóng đối xứng, 2 = Đỉnh rơi Peak-Hold LED
        private readonly float[] _miniPulse5 = new float[5];
        private string _lastBannerPlaylistName = "";
        private bool _isRestoringQueue = false;
        private ImageSource? _taskbarPlayIcon;
        private ImageSource? _taskbarPauseIcon;
        private AmbientPalette _currentAmbient = AmbientPalette.Default;
        private readonly DispatcherTimer _visualizerTimer = new()
        {
            Interval = TimeSpan.FromMilliseconds(33) // ~30 FPS mượt, nhẹ CPU
        };

        // Synced Lyrics state
        private List<LyricLine> _currentLyrics = new();
        private bool _currentLyricsSynced = false;
        private int _activeLyricIndex = -1;
        private double _lyricsOffsetSeconds = 0.0;
        private CancellationTokenSource? _lyricsCts;

        // Sleep Timer state
        private DateTime? _sleepTimerTargetUtc = null;
        private bool _sleepAfterCurrentTrack = false;
        private bool _isSleepFadingOut = false;

        // Filterable backing lists
        private List<DisplayTrackRow> _allHomeRows = new();
        private List<DisplayTrackRow> _activePlaylistRows = new();
        private List<DisplayTrackRow> _allLocalVaultRows = new();

        private CancellationTokenSource? _playCts;
        private CancellationTokenSource? _searchCts;
        private CancellationTokenSource? _toastCts;
        private CancellationTokenSource? _confirmCts;
        private CancellationTokenSource? _downloadCts;
        private CancellationTokenSource? _pauseFadeCts;
        private long _playRequestId;
        private int _currentSessionUserId = -1;

        private bool _confirmingClearHistory = false;
        private int? _confirmingDeletePlaylistId = null;

        private readonly ObservableCollection<TrackItem> _queueItems = new();
        private readonly Stack<TrackItem> _previousTracks = new();
        private LibraryItem? _activeLibraryItem;
        private MiniPlayerWindow? _miniPlayer;

        private readonly DispatcherTimer _seekTimer = new()
        {
            Interval = TimeSpan.FromMilliseconds(200)
        };
        private bool _isDraggingSeek = false;
        private bool _isUpdatingSeekFromTimer = false;

        public event Action? PlaybackStateChanged;
        public event Action<TimeSpan, TimeSpan>? PlaybackPositionChanged;
        public event Action<string>? ActiveLyricLineChanged;
        public event Action<float[]>? AudioPulseChanged;

        public bool IsPlaying => _isPlaying;
        public bool HasCurrentTrack => !string.IsNullOrEmpty(_currentSourceUrl);
        public bool IsCurrentTrackFavorited => HasCurrentTrack && DatabaseManager.IsFavorite(_currentSourceUrl);
        public string CurrentTrackTitle => _currentSongTitle;
        public string CurrentArtist => _currentArtistName;
        public string CurrentThumbnailUrl => _currentThumbnailUrl ?? "";
        public string CurrentActiveLyricText { get; private set; } = "";
        public int CurrentAppVolumePercent => _isAppMuted ? 0 : (int)Math.Round(_appVolume * 100);
        public TimeSpan CurrentPosition
        {
            get
            {
                try { return _mfReader?.CurrentTime ?? TimeSpan.Zero; }
                catch { return TimeSpan.Zero; }
            }
        }
        public TimeSpan TotalDuration
        {
            get
            {
                try { return _mfReader?.TotalTime ?? TimeSpan.Zero; }
                catch { return TimeSpan.Zero; }
            }
        }

        public MainWindow()
        {
            InitializeComponent();
            DatabaseManager.InitializeDatabase();
            DatabaseManager.InitializePlaylists();

            BuildFftSpectrumBars();
            BuildAudioLabEqControls();
            _isUpdatingEqUi = false;
            _isUpdatingSpatialUi = false;
            LoadPersistedAudioPrefs();

            _queueItems.CollectionChanged += (_, _) =>
            {
                UpdateQueueEmptyState();
                PersistQueueForUser();
            };
            QueueList.ItemsSource = _queueItems;
            UpdateQueueEmptyState();

            LoadHistory();
            RefreshLibraryList();
            RefreshLocalVault();
            ResetNowPlayingMetadata();
            UpdateTrackActionStates();
            ApplyAmbientPalette(AmbientPalette.Default);

            _seekTimer.Tick += SeekTimer_Tick;
            _visualizerTimer.Tick += VisualizerTimer_Tick;
            PlaybackStateChanged += SyncVisualizerTimerState;
            PlaybackStateChanged += UpdateTrayPlaybackStatus;
            PlaybackStateChanged += UpdateTaskbarPlaybackState;

            SourceInitialized += (_, _) => InitGlobalMediaKeys();
            Loaded += (_, _) =>
            {
                var files = App.ConsumeStartupAudioFiles();
                if (files.Length > 0)
                    LoadDroppedAudioFiles(files);
            };

            InitTaskbarThumbButtons();
            SetupTrayIcon();
            InitAudioDevice();
            try { Microsoft.Win32.SystemEvents.PowerModeChanged += OnSystemPowerModeChanged; } catch { }
            RestoreWindowGeometry();
            UpdateUserUI();
            RestoreSavedQueueForCurrentUser();
            RestoreLastTrackSession();
        }

        private void RestoreWindowGeometry()
        {
            if (App.BypassSingleInstanceForTests) return;
            try
            {
                var work = SystemParameters.WorkArea;
                if (double.TryParse(DatabaseManager.GetUserPref("win_w", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double w) &&
                    double.TryParse(DatabaseManager.GetUserPref("win_h", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double h))
                {
                    Width = Math.Clamp(w, MinWidth, Math.Max(MinWidth, work.Width));
                    Height = Math.Clamp(h, MinHeight, Math.Max(MinHeight, work.Height));
                }
                if (string.Equals(DatabaseManager.GetUserPref("win_max", "false"), "true", StringComparison.OrdinalIgnoreCase))
                    WindowState = WindowState.Maximized;
            }
            catch { }
        }

        private void SaveWindowGeometry()
        {
            if (App.BypassSingleInstanceForTests) return;
            try
            {
                bool isMax = WindowState == WindowState.Maximized;
                double w = isMax ? RestoreBounds.Width : ActualWidth;
                double h = isMax ? RestoreBounds.Height : ActualHeight;
                if (w >= MinWidth && h >= MinHeight)
                {
                    DatabaseManager.SetUserPref("win_w", Math.Round(w).ToString(CultureInfo.InvariantCulture));
                    DatabaseManager.SetUserPref("win_h", Math.Round(h).ToString(CultureInfo.InvariantCulture));
                }
                DatabaseManager.SetUserPref("win_max", isMax ? "true" : "false");
            }
            catch { }
        }

        private void OnSystemPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
        {
            if (e.Mode == Microsoft.Win32.PowerModes.Suspend)
            {
                SafeUiAsync(() =>
                {
                    SaveCurrentTrackSessionSnapshot();
                    if (_isPlaying)
                    {
                        _waveOut?.Pause();
                        _isPlaying = false;
                        PlayPauseBtn.Tag = "paused";
                        YoutubeStatusText.Text = "TẠM DỪNG (NGỦ MÁY)";
                        _seekTimer.Stop();
                        NotifyPlaybackStateChanged();
                    }
                });
            }
            else if (e.Mode == Microsoft.Win32.PowerModes.Resume)
            {
                SafeUiAsync(() =>
                {
                    _audioService?.RefreshCurrentDevice();
                    PopulateOutputDevicesComboBox();
                });
            }
        }

        private void CurrentArtistText_Click(object sender, MouseButtonEventArgs e)
        {
            SearchArtistTracks(_currentArtistName);
        }

        private void SearchArtistTracks(string? artistName)
        {
            string clean = (artistName ?? "").Trim();
            if (string.IsNullOrWhiteSpace(clean) ||
                string.Equals(clean, "Sound Studio", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(clean, "Nhạc trên máy", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(clean, "Unknown Artist", StringComparison.OrdinalIgnoreCase))
                return;

            SwitchStageTab("discover");
            if (YoutubeUrlTextBox != null) YoutubeUrlTextBox.Text = clean;
            _ = SearchTracksToTableAsync(clean);
            ShowNotification($"Đang khám phá bài hát của '{clean}'...", "info");
        }

        public void BringToForegroundFromExternalSignal()
        {
            RestoreMainWindowFromTray();
            Topmost = true;
            Topmost = false;
            Focus();
        }

        private void InitTaskbarThumbButtons()
        {
            try
            {
                ImageSource MakeIcon(string resourceKey)
                {
                    var geo = (Geometry)Application.Current.FindResource(resourceKey);
                    var drawing = new GeometryDrawing(Brushes.White, null, geo);
                    var img = new DrawingImage(drawing);
                    img.Freeze();
                    return img;
                }

                _taskbarPlayIcon = MakeIcon("IconPlay");
                _taskbarPauseIcon = MakeIcon("IconPause");
                if (TaskbarPrevBtn != null) TaskbarPrevBtn.ImageSource = MakeIcon("IconSkipPrev");
                if (TaskbarPlayPauseBtn != null) TaskbarPlayPauseBtn.ImageSource = _taskbarPlayIcon;
                if (TaskbarNextBtn != null) TaskbarNextBtn.ImageSource = MakeIcon("IconSkipNext");
            }
            catch { }
        }

        private void UpdateTaskbarPlaybackState()
        {
            try
            {
                if (TaskbarPlayPauseBtn != null)
                {
                    TaskbarPlayPauseBtn.ImageSource = _isPlaying ? _taskbarPauseIcon : _taskbarPlayIcon;
                    TaskbarPlayPauseBtn.Description = _isPlaying ? "Tạm dừng" : "Phát tiếp";
                }

                if (AppTaskbarInfo != null)
                {
                    if (_isPlaying)
                    {
                        AppTaskbarInfo.ProgressState = TaskbarItemProgressState.Normal;
                        AppTaskbarInfo.Description = $"▶ {_currentSongTitle} — {_currentArtistName}";
                    }
                    else if (HasCurrentTrack)
                    {
                        AppTaskbarInfo.ProgressState = TaskbarItemProgressState.Paused;
                        AppTaskbarInfo.Description = $"⏸ {_currentSongTitle} — {_currentArtistName}";
                    }
                    else
                    {
                        AppTaskbarInfo.ProgressState = TaskbarItemProgressState.None;
                        AppTaskbarInfo.Description = "Sound Studio 3.2 — Spatial Audio & AI DJ";
                    }
                }

                Title = _isPlaying
                    ? $"▶ {_currentSongTitle} — {_currentArtistName} | Sound Studio"
                    : (HasCurrentTrack ? $"⏸ {_currentSongTitle} | Sound Studio" : "Sound Studio — Spatial Audio & AI DJ");
            }
            catch { }
        }

        private void TaskbarPrev_Click(object? sender, EventArgs e) => PlayPreviousTrack();
        private void TaskbarPlayPause_Click(object? sender, EventArgs e) => TogglePlayPause();
        private void TaskbarNext_Click(object? sender, EventArgs e) => PlayNextTrack();

        private void RestoreSavedQueueForCurrentUser()
        {
            try
            {
                _isRestoringQueue = true;
                var saved = DatabaseManager.LoadQueueForUser();
                _queueItems.Clear();
                foreach (var item in saved)
                    _queueItems.Add(item);
            }
            catch { }
            finally
            {
                _isRestoringQueue = false;
                UpdateQueueEmptyState();
            }
        }

        private void PersistQueueForUser(int? userIdOverride = null)
        {
            if (_isRestoringQueue) return;
            try
            {
                DatabaseManager.SaveQueueForUser(_queueItems, userIdOverride);
            }
            catch { }
        }

        private void SafeUiAsync(Action action)
        {
            try
            {
                if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                _ = Dispatcher.InvokeAsync(action);
            }
            catch { }
        }

        private void InitGlobalMediaKeys()
        {
            try
            {
                _mediaKeyService = new GlobalMediaKeyService();
                _mediaKeyService.PlayPausePressed += () => SafeUiAsync(TogglePlayPause);
                _mediaKeyService.NextPressed += () => SafeUiAsync(PlayNextTrack);
                _mediaKeyService.PreviousPressed += () => SafeUiAsync(PlayPreviousTrack);
                _mediaKeyService.StopPressed += () => SafeUiAsync(() =>
                {
                    if (_isPlaying) TogglePlayPause();
                });
                _mediaKeyService.Attach(this);
            }
            catch { }
        }

        // =====================================================================
        // AUDIO PREFS PERSISTENCE, FFT SPECTRUM & 10-BAND DSP EQUALIZER UI
        // =====================================================================
        private void BuildFftSpectrumBars()
        {
            FftBarsHost.Children.Clear();
            var brush = (Brush)Application.Current.FindResource("BrandGradientBrush");
            var peakBrush = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
            peakBrush.Freeze();

            for (int i = 0; i < SpectrumBarCount; i++)
            {
                var cell = new Grid();
                var bar = new Border
                {
                    Width = 6,
                    Height = 4,
                    CornerRadius = new CornerRadius(3),
                    Background = brush,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Opacity = 0.88
                };
                var cap = new Border
                {
                    Width = 6,
                    Height = 2.5,
                    CornerRadius = new CornerRadius(1.2),
                    Background = peakBrush,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Visibility = Visibility.Collapsed
                };
                cell.Children.Add(bar);
                cell.Children.Add(cap);
                _fftBars[i] = bar;
                _fftPeakCaps[i] = cap;
                FftBarsHost.Children.Add(cell);
            }
        }

        private void CycleVisualizerMode_Click(object sender, MouseButtonEventArgs e)
        {
            _visualizerMode = (_visualizerMode + 1) % 3;
            ApplyVisualizerModeLayout();
            DatabaseManager.SetUserPref("viz_mode", _visualizerMode.ToString(CultureInfo.InvariantCulture));
            string modeName = _visualizerMode switch
            {
                1 => "Sóng Đối Xứng (Mirrored Pulse)",
                2 => "Đỉnh Rơi Studio (Peak-Hold LED)",
                _ => "Cột Phổ 20-Band (Spectrum Bars)"
            };
            ShowNotification($"Kiểu phổ âm thanh FFT: {modeName}", "info");
        }

        private void ApplyVisualizerModeLayout()
        {
            var align = _visualizerMode == 1 ? VerticalAlignment.Center : VerticalAlignment.Bottom;
            var capVis = _visualizerMode == 2 ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < SpectrumBarCount; i++)
            {
                if (_fftBars[i] != null) _fftBars[i].VerticalAlignment = align;
                if (_fftPeakCaps[i] != null) _fftPeakCaps[i].Visibility = capVis;
                _fftPeakHolds[i] = 0f;
            }
        }

        private void BuildAudioLabEqControls()
        {
            RebuildEqPresetChips();

            EqBandsHost.Children.Clear();
            var sliderStyle = (Style)Application.Current.FindResource("VerticalEqSlider");
            var monoFont = new FontFamily("Cascadia Mono, Consolas, Segoe UI");

            for (int i = 0; i < 10; i++)
            {
                int bandIdx = i;
                var col = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(2, 0, 2, 0)
                };

                var dbTxt = new TextBlock
                {
                    Text = "0.0",
                    FontFamily = monoFont,
                    FontSize = 10.5,
                    Foreground = (Brush)Application.Current.FindResource("StudioCyanBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 6)
                };

                var slider = new Slider
                {
                    Style = sliderStyle,
                    Minimum = -12,
                    Maximum = 12,
                    Value = _eqGainsDb[bandIdx],
                    ToolTip = $"{AudioDspPipeline.BandFrequencies[bandIdx]:0} Hz (Nhấp đúp để đặt về 0 dB)"
                };
                slider.ValueChanged += (_, e) => OnEqBandSliderChanged(bandIdx, (float)e.NewValue);
                slider.MouseDoubleClick += (_, _) => slider.Value = 0;

                var freqBadge = new Border
                {
                    Background = new SolidColorBrush(Color.FromRgb(0x18, 0x1F, 0x30)),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(6, 2, 6, 2),
                    Margin = new Thickness(0, 8, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = AudioDspPipeline.BandLabels[bandIdx],
                        FontFamily = monoFont,
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = (Brush)Application.Current.FindResource("TextSecondaryBrush")
                    }
                };

                col.Children.Add(dbTxt);
                col.Children.Add(slider);
                col.Children.Add(freqBadge);

                _eqValueLabels[bandIdx] = dbTxt;
                _eqSliders[bandIdx] = slider;
                EqBandsHost.Children.Add(col);
            }
        }

        private void RebuildEqPresetChips()
        {
            if (EqPresetsHost == null) return;
            EqPresetsHost.Children.Clear();
            _eqPresetButtons.Clear();
            var chipStyle = (Style)Application.Current.FindResource("FilterChipBtn");

            foreach (var preset in AudioDspPipeline.Presets)
            {
                var btn = new Button
                {
                    Content = preset.Name,
                    Style = chipStyle,
                    Tag = string.Equals(preset.Key, _activeEqPresetKey, StringComparison.OrdinalIgnoreCase) ? "active" : null,
                    ToolTip = preset.Description,
                    Margin = new Thickness(0, 0, 8, 8)
                };
                string key = preset.Key;
                btn.Click += (_, _) => ApplyEqPreset(key, savePref: true);
                _eqPresetButtons[key] = btn;
                EqPresetsHost.Children.Add(btn);
            }

            // Cấu hình EQ cá nhân do người dùng tự lưu (tách biệt theo từng tài khoản)
            var customPresets = DatabaseManager.GetCustomEqPresets();
            foreach (var cp in customPresets)
            {
                string customKey = $"user_{cp.Id}";
                var btn = new Button
                {
                    Content = $"★ {cp.Name}",
                    Style = chipStyle,
                    Tag = string.Equals(customKey, _activeEqPresetKey, StringComparison.OrdinalIgnoreCase) ? "active" : null,
                    ToolTip = $"Cấu hình cá nhân '{cp.Name}' (Pre-Amp {cp.PreAmpDb:+0.0;-0.0} dB, M/S {(int)Math.Round(cp.StereoWidth * 100)}%) — Chuột phải để xóa",
                    Margin = new Thickness(0, 0, 8, 8)
                };
                var captured = cp;
                btn.Click += (_, _) => ApplyCustomEqPreset(captured);
                btn.MouseRightButtonUp += (_, ev) =>
                {
                    ev.Handled = true;
                    var cm = new ContextMenu();
                    var delItem = new MenuItem { Header = $"Xóa cấu hình '{captured.Name}'" };
                    delItem.Click += (_, _) =>
                    {
                        DatabaseManager.DeleteCustomEqPreset(captured.Id);
                        if (_activeEqPresetKey == customKey) _activeEqPresetKey = "custom";
                        RebuildEqPresetChips();
                        ShowNotification($"Đã xóa cấu hình EQ cá nhân '{captured.Name}'.", "info");
                    };
                    cm.Items.Add(delItem);
                    cm.PlacementTarget = btn;
                    cm.Placement = PlacementMode.Bottom;
                    cm.IsOpen = true;
                };
                _eqPresetButtons[customKey] = btn;
                EqPresetsHost.Children.Add(btn);
            }
        }

        private void ApplyCustomEqPreset(CustomEqPresetItem cp)
        {
            var parts = (cp.GainsCsv ?? "").Split(',');
            if (parts.Length == 10)
            {
                for (int i = 0; i < 10; i++)
                {
                    if (float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float g))
                        _eqGainsDb[i] = Math.Clamp(g, -12f, 12f);
                }
            }
            _activeEqPresetKey = $"user_{cp.Id}";
            _preAmpDb = Math.Clamp(cp.PreAmpDb, -6f, 6f);
            _stereoWidth = Math.Clamp(cp.StereoWidth, 0f, 1.6f);

            if (_dspPipeline != null)
            {
                _dspPipeline.SetAllBandGains(_eqGainsDb);
                _dspPipeline.PreAmpDb = _preAmpDb;
                _dspPipeline.StereoWidth = _stereoWidth;
            }
            SyncSpatialUiFromState();
            SyncEqUiFromState();
            SaveEqPrefs();
            DatabaseManager.SetUserPref("preamp", _preAmpDb.ToString("0.0", CultureInfo.InvariantCulture));
            DatabaseManager.SetUserPref("width", _stereoWidth.ToString("0.00", CultureInfo.InvariantCulture));
            ShowNotification($"Đã nạp cấu hình EQ cá nhân '★ {cp.Name}'!", "info");
        }

        private void SaveCustomEqBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new CreatePlaylistDialog { Owner = this };
            dlg.ConfigureAsPrompt(
                "Lưu cấu hình EQ cá nhân",
                "Lưu toàn bộ 10 dải tần EQ + Pre-Amp + Độ rộng không gian hiện tại",
                "Tên cấu hình âm thanh",
                "VD: Tai nghe Sony XM5, Loa phòng ngủ, EDM Bass...",
                "Lưu cấu hình");

            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.PlaylistName))
            {
                var res = DatabaseManager.SaveCustomEqPreset(dlg.PlaylistName, _eqGainsDb, _preAmpDb, _stereoWidth);
                if (res.Ok)
                {
                    var latest = DatabaseManager.GetCustomEqPresets()
                        .FirstOrDefault(p => string.Equals(p.Name, dlg.PlaylistName.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (latest != null) _activeEqPresetKey = $"user_{latest.Id}";
                    RebuildEqPresetChips();
                    SaveEqPrefs();
                }
                ShowNotification(res.Message, res.Ok ? "info" : "warning");
            }
        }

        private void LoadPersistedAudioPrefs()
        {
            if (float.TryParse(DatabaseManager.GetUserPref("volume", "1"), NumberStyles.Float, CultureInfo.InvariantCulture, out float savedVol))
            {
                _appVolume = Math.Clamp(savedVol, 0f, 1f);
                _preMuteAppVolume = _appVolume > 0.05f ? _appVolume : 0.8f;
                _isAppMuted = _appVolume <= 0.001f;
                _isSyncingAppVolume = true;
                AppVolumeSlider.Value = _appVolume;
                AppVolumePopupSlider.Value = _appVolume;
                string vStr = $"{(int)Math.Round(_appVolume * 100)}%";
                InlineVolumePercentText.Text = vStr;
                AppVolumePercentText.Text = vStr;
                MuteBtn.Tag = _isAppMuted ? "muted" : null;
                _isSyncingAppVolume = false;
            }

            if (int.TryParse(DatabaseManager.GetUserPref("repeat_mode", "0"), out int rep) && rep >= 0 && rep <= 2)
            {
                _repeatMode = (RepeatMode)rep;
                UpdateRepeatButtonVisual();
            }

            if (int.TryParse(DatabaseManager.GetUserPref("viz_mode", "0"), out int viz) && viz >= 0 && viz <= 2)
            {
                _visualizerMode = viz;
                ApplyVisualizerModeLayout();
            }

            _eqEnabled = !string.Equals(DatabaseManager.GetUserPref("eq_enabled", "true"), "false", StringComparison.OrdinalIgnoreCase);
            _isUpdatingEqUi = true;
            EqEnabledCheckBox.IsChecked = _eqEnabled;
            _isUpdatingEqUi = false;

            string savedPreset = DatabaseManager.GetUserPref("eq_preset", "flat");
            string savedGains = DatabaseManager.GetUserPref("eq_gains", "");
            bool loadedCustomGains = false;
            if (!string.IsNullOrWhiteSpace(savedGains))
            {
                var parts = savedGains.Split(',');
                if (parts.Length == 10)
                {
                    for (int i = 0; i < 10; i++)
                    {
                        if (float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float g))
                            _eqGainsDb[i] = Math.Clamp(g, -12f, 12f);
                    }
                    _activeEqPresetKey = savedPreset;
                    loadedCustomGains = true;
                }
            }

            if (float.TryParse(DatabaseManager.GetUserPref("preamp", "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out float savedPre))
                _preAmpDb = Math.Clamp(savedPre, -6f, 6f);
            if (float.TryParse(DatabaseManager.GetUserPref("width", "1"), NumberStyles.Float, CultureInfo.InvariantCulture, out float savedWidth))
                _stereoWidth = Math.Clamp(savedWidth, 0f, 1.6f);
            if (float.TryParse(DatabaseManager.GetUserPref("balance", "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out float savedBal))
                _balance = Math.Clamp(savedBal, -1f, 1f);
            if (float.TryParse(DatabaseManager.GetUserPref("speed", "1"), NumberStyles.Float, CultureInfo.InvariantCulture, out float savedSpd))
                _playbackSpeed = Math.Clamp(savedSpd, 0.75f, 1.50f);
            if (float.TryParse(DatabaseManager.GetUserPref("reverb", "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out float savedRev))
                _reverbMix = Math.Clamp(savedRev, 0f, 0.60f);
            _loudnessNormEnabled = string.Equals(DatabaseManager.GetUserPref("loudnorm", "false"), "true", StringComparison.OrdinalIgnoreCase);
            _crossfeedEnabled = string.Equals(DatabaseManager.GetUserPref("crossfeed", "false"), "true", StringComparison.OrdinalIgnoreCase);
            _pauseOnDeviceUnplug = !string.Equals(DatabaseManager.GetUserPref("pause_unplug", "true"), "false", StringComparison.OrdinalIgnoreCase);
            bool savedAutoRec = string.Equals(DatabaseManager.GetUserPref("auto_recommend", "false"), "true", StringComparison.OrdinalIgnoreCase);

            SyncSpatialUiFromState();
            if (AutoRecommendCheckBox != null)
            {
                _isUpdatingSpatialUi = true;
                AutoRecommendCheckBox.IsChecked = savedAutoRec;
                _isUpdatingSpatialUi = false;
            }

            if (loadedCustomGains)
                SyncEqUiFromState();
            else
                ApplyEqPreset(savedPreset, savePref: false);
        }

        private void SyncSpatialUiFromState()
        {
            if (PreAmpSlider == null || StereoWidthSlider == null || BalanceSlider == null) return;
            _isUpdatingSpatialUi = true;
            PreAmpSlider.Value = _preAmpDb;
            StereoWidthSlider.Value = _stereoWidth;
            BalanceSlider.Value = _balance;
            if (PlaybackSpeedSlider != null) PlaybackSpeedSlider.Value = _playbackSpeed;
            if (ReverbMixSlider != null) ReverbMixSlider.Value = _reverbMix;
            if (LoudnessNormCheckBox != null) LoudnessNormCheckBox.IsChecked = _loudnessNormEnabled;
            if (CrossfeedCheckBox != null) CrossfeedCheckBox.IsChecked = _crossfeedEnabled;
            if (PauseOnUnplugCheckBox != null) PauseOnUnplugCheckBox.IsChecked = _pauseOnDeviceUnplug;
            UpdateSpatialLabels();
            _isUpdatingSpatialUi = false;
        }

        private void CrossfeedCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingSpatialUi || CrossfeedCheckBox == null) return;
            _crossfeedEnabled = CrossfeedCheckBox.IsChecked == true;
            if (_dspPipeline != null)
                _dspPipeline.HeadphoneCrossfeedEnabled = _crossfeedEnabled;
            UpdateSignalPathDisplay();
            DatabaseManager.SetUserPref("crossfeed", _crossfeedEnabled ? "true" : "false");
            ShowNotification(
                _crossfeedEnabled
                    ? "Đã bật Crossfeed Tai nghe (Bauer BS2B 700Hz — Giảm mỏi tai)."
                    : "Đã tắt Crossfeed Tai nghe.",
                "info");
        }

        private void PauseOnUnplugCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingSpatialUi || PauseOnUnplugCheckBox == null) return;
            _pauseOnDeviceUnplug = PauseOnUnplugCheckBox.IsChecked == true;
            DatabaseManager.SetUserPref("pause_unplug", _pauseOnDeviceUnplug ? "true" : "false");
            ShowNotification(
                _pauseOnDeviceUnplug
                    ? "Đã bật Anti-Blast: Tự động tạm dừng khi rút tai nghe."
                    : "Đã tắt Anti-Blast: Tự động phát tiếp ra loa ngoài khi rút tai nghe.",
                "info");
        }

        private void AutoRecommendCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingSpatialUi || AutoRecommendCheckBox == null) return;
            bool enabled = AutoRecommendCheckBox.IsChecked == true;
            DatabaseManager.SetUserPref("auto_recommend", enabled ? "true" : "false");
            ShowNotification(
                enabled
                    ? "Đã bật Tự động gợi ý AI khi hàng chờ sắp hết."
                    : "Đã tắt Tự động gợi ý AI.",
                "info");
        }

        private async void StereoTestBtn_Click(object sender, RoutedEventArgs e)
        {
            if (StereoTestBtn != null) StereoTestBtn.IsEnabled = false;
            ShowNotification("Đang kiểm tra kênh: Loa TRÁI (440Hz) → Loa PHẢI (554Hz)...", "info");
            try
            {
                await StereoTestService.PlayLeftRightTestAsync(_audioService);
            }
            finally
            {
                if (StereoTestBtn != null) StereoTestBtn.IsEnabled = true;
            }
        }

        private void StudioFxSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingSpatialUi || PlaybackSpeedSlider == null || ReverbMixSlider == null) return;
            _playbackSpeed = (float)Math.Clamp(PlaybackSpeedSlider.Value, 0.75, 1.50);
            _reverbMix = (float)Math.Clamp(ReverbMixSlider.Value, 0.0, 0.60);

            if (_varispeedProvider != null) _varispeedProvider.Speed = _playbackSpeed;
            if (_dspPipeline != null) _dspPipeline.ReverbMix = _reverbMix;

            UpdateSpatialLabels();
            UpdateSignalPathDisplay();
            DatabaseManager.SetUserPref("speed", _playbackSpeed.ToString("0.00", CultureInfo.InvariantCulture));
            DatabaseManager.SetUserPref("reverb", _reverbMix.ToString("0.00", CultureInfo.InvariantCulture));
        }

        private void ApplyStudioFxPreset_Click(object sender, RoutedEventArgs e)
        {
            string mode = (sender as FrameworkElement)?.Tag?.ToString() ?? "normal";
            switch (mode)
            {
                case "slowed":
                    _playbackSpeed = 0.85f;
                    _reverbMix = 0.28f;
                    ShowNotification("Đã bật hiệu ứng Slowed + Reverb (0.85x + Vang phòng 28%)!", "info");
                    break;
                case "nightcore":
                    _playbackSpeed = 1.20f;
                    _reverbMix = 0.0f;
                    ShowNotification("Đã bật hiệu ứng Nightcore / Sped-Up (1.20x)!", "info");
                    break;
                case "hall":
                    _playbackSpeed = 1.00f;
                    _reverbMix = 0.38f;
                    ShowNotification("Đã bật không gian Concert Hall (Stereo Reverb 38%)!", "info");
                    break;
                default:
                    _playbackSpeed = 1.00f;
                    _reverbMix = 0.0f;
                    ShowNotification("Đã khôi phục tốc độ chuẩn 1.00x (tắt Reverb).", "info");
                    break;
            }

            if (_varispeedProvider != null) _varispeedProvider.Speed = _playbackSpeed;
            if (_dspPipeline != null) _dspPipeline.ReverbMix = _reverbMix;
            SyncSpatialUiFromState();
            UpdateSignalPathDisplay();
            DatabaseManager.SetUserPref("speed", _playbackSpeed.ToString("0.00", CultureInfo.InvariantCulture));
            DatabaseManager.SetUserPref("reverb", _reverbMix.ToString("0.00", CultureInfo.InvariantCulture));
        }

        private void UpdateSpatialLabels()
        {
            if (PreAmpValueText != null)
                PreAmpValueText.Text = _preAmpDb >= 0 ? $"+{_preAmpDb:0.0} dB" : $"{_preAmpDb:0.0} dB";

            if (StereoWidthValueText != null)
            {
                int pct = (int)Math.Round(_stereoWidth * 100);
                string tag = pct <= 5 ? "Mono" : (pct >= 115 ? "3D" : "Chuẩn");
                StereoWidthValueText.Text = $"{pct}% ({tag})";
            }

            if (BalanceValueText != null)
            {
                int bpct = (int)Math.Round(_balance * 100);
                BalanceValueText.Text = Math.Abs(bpct) <= 2 ? "Giữa (0)" : (bpct < 0 ? $"Trái {Math.Abs(bpct)}%" : $"Phải {bpct}%");
            }

            if (PlaybackSpeedValueText != null)
            {
                string tag = MathF.Abs(_playbackSpeed - 1f) < 0.015f
                    ? "Chuẩn"
                    : (_playbackSpeed < 1f ? "Slowed" : "Sped-Up");
                PlaybackSpeedValueText.Text = $"{_playbackSpeed:0.00}x ({tag})";
            }

            if (ReverbMixValueText != null)
            {
                int rpct = (int)Math.Round(_reverbMix * 100);
                ReverbMixValueText.Text = rpct <= 1 ? "0% (Tắt)" : $"{rpct}% (Hall)";
            }

            if (LoudnessGainText != null)
            {
                if (!_loudnessNormEnabled)
                {
                    LoudnessGainText.Text = "Đang tắt";
                    LoudnessGainText.Foreground = (Brush)Application.Current.FindResource("TextSecondaryBrush");
                }
                else
                {
                    float gDb = _dspPipeline?.CurrentAutoGainDb ?? 0f;
                    LoudnessGainText.Text = gDb >= 0 ? $"Auto: +{gDb:0.0} dB" : $"Auto: {gDb:0.0} dB";
                    LoudnessGainText.Foreground = new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99));
                }
            }
        }

        private void LoudnessNormCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingSpatialUi || LoudnessNormCheckBox == null) return;
            _loudnessNormEnabled = LoudnessNormCheckBox.IsChecked == true;
            if (_dspPipeline != null)
                _dspPipeline.LoudnessNormalizationEnabled = _loudnessNormEnabled;
            UpdateSpatialLabels();
            UpdateSignalPathDisplay();
            DatabaseManager.SetUserPref("loudnorm", _loudnessNormEnabled ? "true" : "false");
            ShowNotification(
                _loudnessNormEnabled
                    ? "Đã bật Tự động cân bằng âm lượng (RMS -14 dBFS)."
                    : "Đã tắt Tự động cân bằng âm lượng.",
                "info");
        }

        private void EqCurveHost_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateEqResponseCurve();

        private void EqCurveHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (EqCurveHost == null || !_eqEnabled) return;
            if (e.ClickCount == 2)
            {
                ApplyEqPointFromCursor(e.GetPosition(EqCurveHost), resetBandToZero: true);
                e.Handled = true;
                return;
            }
            _isPaintingEqCurve = true;
            EqCurveHost.CaptureMouse();
            ApplyEqPointFromCursor(e.GetPosition(EqCurveHost), resetBandToZero: false);
            e.Handled = true;
        }

        private void EqCurveHost_MouseMove(object sender, MouseEventArgs e)
        {
            if (!_isPaintingEqCurve || EqCurveHost == null) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                _isPaintingEqCurve = false;
                EqCurveHost.ReleaseMouseCapture();
                return;
            }
            ApplyEqPointFromCursor(e.GetPosition(EqCurveHost), resetBandToZero: false);
        }

        private void EqCurveHost_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isPaintingEqCurve || EqCurveHost == null) return;
            _isPaintingEqCurve = false;
            EqCurveHost.ReleaseMouseCapture();
            e.Handled = true;
        }

        private void ApplyEqPointFromCursor(Point pt, bool resetBandToZero)
        {
            double w = EqCurveHost.ActualWidth;
            double h = EqCurveHost.ActualHeight;
            if (w <= 20 || h <= 16) return;

            int bandIdx = Math.Clamp((int)Math.Floor(pt.X / (w / 10.0)), 0, 9);
            float newGain;
            if (resetBandToZero)
            {
                newGain = 0f;
            }
            else
            {
                double padY = 9.0;
                double usableH = Math.Max(10.0, h - 2.0 * padY);
                double norm = 1.0 - Math.Clamp((pt.Y - padY) / usableH, 0.0, 1.0);
                newGain = (float)Math.Round(norm * 24.0 - 12.0, 1);
            }

            if (_eqSliders[bandIdx] != null)
                _eqSliders[bandIdx].Value = newGain;
        }

        public void UpdateEqResponseCurve()
        {
            if (EqCurveHost == null || EqCurveStrokePath == null || EqCurveFillPath == null || EqCurveNodesCanvas == null)
                return;

            double w = EqCurveHost.ActualWidth > 40 ? EqCurveHost.ActualWidth : 640;
            double h = EqCurveHost.ActualHeight > 20 ? EqCurveHost.ActualHeight : 68;
            double padY = 9.0;
            double midY = h * 0.5;
            double usableH = h - 2.0 * padY;

            var pts = new Point[10];
            double colW = w / 10.0;
            for (int i = 0; i < 10; i++)
            {
                float gain = _eqEnabled ? _eqGainsDb[i] : 0f;
                double norm = (gain + 12.0) / 24.0;
                double x = (i + 0.5) * colW;
                double y = padY + (1.0 - norm) * usableH;
                pts[i] = new Point(x, Math.Clamp(y, 5, h - 5));
            }

            var strokeGeo = new StreamGeometry();
            using (var ctx = strokeGeo.Open())
            {
                ctx.BeginFigure(new Point(0, pts[0].Y), isFilled: false, isClosed: false);
                ctx.LineTo(pts[0], isStroked: true, isSmoothJoin: true);
                for (int i = 0; i < 9; i++)
                {
                    Point p0 = i > 0 ? pts[i - 1] : pts[i];
                    Point p1 = pts[i];
                    Point p2 = pts[i + 1];
                    Point p3 = i + 2 < 10 ? pts[i + 2] : pts[i + 1];

                    Point c1 = new(p1.X + (p2.X - p0.X) / 6.0, Math.Clamp(p1.Y + (p2.Y - p0.Y) / 6.0, 4, h - 4));
                    Point c2 = new(p2.X - (p3.X - p1.X) / 6.0, Math.Clamp(p2.Y - (p3.Y - p1.Y) / 6.0, 4, h - 4));
                    ctx.BezierTo(c1, c2, p2, isStroked: true, isSmoothJoin: true);
                }
                ctx.LineTo(new Point(w, pts[9].Y), isStroked: true, isSmoothJoin: true);
            }
            strokeGeo.Freeze();

            var fillGeo = new StreamGeometry();
            using (var ctx = fillGeo.Open())
            {
                ctx.BeginFigure(new Point(0, midY), isFilled: true, isClosed: true);
                ctx.LineTo(new Point(0, pts[0].Y), isStroked: false, isSmoothJoin: false);
                ctx.LineTo(pts[0], isStroked: false, isSmoothJoin: true);
                for (int i = 0; i < 9; i++)
                {
                    Point p0 = i > 0 ? pts[i - 1] : pts[i];
                    Point p1 = pts[i];
                    Point p2 = pts[i + 1];
                    Point p3 = i + 2 < 10 ? pts[i + 2] : pts[i + 1];

                    Point c1 = new(p1.X + (p2.X - p0.X) / 6.0, Math.Clamp(p1.Y + (p2.Y - p0.Y) / 6.0, 4, h - 4));
                    Point c2 = new(p2.X - (p3.X - p1.X) / 6.0, Math.Clamp(p2.Y - (p3.Y - p1.Y) / 6.0, 4, h - 4));
                    ctx.BezierTo(c1, c2, p2, isStroked: false, isSmoothJoin: true);
                }
                ctx.LineTo(new Point(w, pts[9].Y), isStroked: false, isSmoothJoin: true);
                ctx.LineTo(new Point(w, midY), isStroked: false, isSmoothJoin: false);
            }
            fillGeo.Freeze();

            EqCurveStrokePath.Data = strokeGeo;
            EqCurveFillPath.Data = fillGeo;
            EqCurveStrokePath.Opacity = _eqEnabled ? 1.0 : 0.30;
            EqCurveFillPath.Opacity = _eqEnabled ? 0.90 : 0.15;

            EqCurveNodesCanvas.Children.Clear();
            var nodeFill = new SolidColorBrush(_eqEnabled ? Color.FromRgb(0x38, 0xBD, 0xF8) : Color.FromRgb(0x64, 0x74, 0x8B));
            var nodeStroke = new SolidColorBrush(Color.FromRgb(0x0B, 0x0F, 0x19));
            nodeFill.Freeze();
            nodeStroke.Freeze();

            for (int i = 0; i < 10; i++)
            {
                var dot = new System.Windows.Shapes.Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = nodeFill,
                    Stroke = nodeStroke,
                    StrokeThickness = 1.5
                };
                Canvas.SetLeft(dot, pts[i].X - 3.5);
                Canvas.SetTop(dot, pts[i].Y - 3.5);
                EqCurveNodesCanvas.Children.Add(dot);
            }
        }

        // =====================================================================
        // A-B SECTION LOOP STUDIO TOOL
        // =====================================================================
        private void SetPointA_Click(object sender, RoutedEventArgs e)
        {
            if (_mfReader == null || TotalDuration.TotalSeconds <= 1)
            {
                ShowNotification("Hãy phát một bài hát để đặt điểm lặp A.", "warning");
                return;
            }
            _abLoopStart = CurrentPosition;
            if (_abLoopEnd.HasValue && _abLoopEnd.Value <= _abLoopStart.Value + TimeSpan.FromSeconds(0.8))
                _abLoopEnd = null;
            UpdateAbLoopUi();
            ShowNotification($"Đã đánh dấu điểm A tại {FormatTime(_abLoopStart.Value)} — bấm 'Đặt điểm B' để bắt đầu lặp đoạn.", "info");
        }

        private void SetPointB_Click(object sender, RoutedEventArgs e)
        {
            if (_mfReader == null || TotalDuration.TotalSeconds <= 1)
            {
                ShowNotification("Hãy phát một bài hát để đặt điểm lặp B.", "warning");
                return;
            }
            TimeSpan cur = CurrentPosition;
            if (!_abLoopStart.HasValue)
                _abLoopStart = TimeSpan.Zero;
            if (cur <= _abLoopStart.Value + TimeSpan.FromSeconds(0.8))
            {
                ShowNotification("Điểm B phải nằm sau điểm A ít nhất 1 giây.", "warning");
                return;
            }
            _abLoopEnd = cur;
            UpdateAbLoopUi();
            CommitSeek(_abLoopStart.Value.TotalSeconds);
            ShowNotification($"Đang lặp đoạn A-B: {FormatTime(_abLoopStart.Value)} → {FormatTime(_abLoopEnd.Value)}", "info");
        }

        private void ClearAbLoop_Click(object sender, RoutedEventArgs e)
        {
            if (!_abLoopStart.HasValue && !_abLoopEnd.HasValue) return;
            ResetAbLoop();
            ShowNotification("Đã tắt lặp đoạn A-B.", "info");
        }

        private void ResetAbLoop()
        {
            _abLoopStart = null;
            _abLoopEnd = null;
            UpdateAbLoopUi();
        }

        private void UpdateAbLoopUi()
        {
            if (AbLoopStatusText == null || AbLoopConsolePill == null) return;

            if (_abLoopStart.HasValue && _abLoopEnd.HasValue)
            {
                string range = $"{FormatTime(_abLoopStart.Value)} → {FormatTime(_abLoopEnd.Value)}";
                AbLoopStatusText.Text = $"Đang lặp đoạn: {range}";
                AbLoopStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
                if (SetPointABtn != null) SetPointABtn.Tag = "active";
                if (SetPointBBtn != null) SetPointBBtn.Tag = "active";
                AbLoopConsolePill.Visibility = Visibility.Visible;
                if (AbLoopConsoleText != null) AbLoopConsoleText.Text = $"A-B {range} ×";
            }
            else if (_abLoopStart.HasValue)
            {
                string aStr = FormatTime(_abLoopStart.Value);
                AbLoopStatusText.Text = $"Đã đặt A: {aStr} — Chờ bấm 'Đặt điểm B'";
                AbLoopStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24));
                if (SetPointABtn != null) SetPointABtn.Tag = "active";
                if (SetPointBBtn != null) SetPointBBtn.Tag = null;
                AbLoopConsolePill.Visibility = Visibility.Visible;
                if (AbLoopConsoleText != null) AbLoopConsoleText.Text = $"A: {aStr} … ×";
            }
            else
            {
                AbLoopStatusText.Text = "Chưa đặt điểm lặp — Bấm A rồi B khi đang phát";
                AbLoopStatusText.Foreground = (Brush)Application.Current.FindResource("TextSecondaryBrush");
                if (SetPointABtn != null) SetPointABtn.Tag = null;
                if (SetPointBBtn != null) SetPointBBtn.Tag = null;
                AbLoopConsolePill.Visibility = Visibility.Collapsed;
            }
        }

        // =====================================================================
        // PROACTIVE GAPLESS NEXT-TRACK YOUTUBE STREAM PRELOADER
        // =====================================================================
        private void TryPrefetchNextQueuedTrack()
        {
            if (_queueItems.Count == 0) return;
            var next = _queueItems[0];
            if (string.IsNullOrWhiteSpace(next.YoutubeUrl)) return;
            if (string.Equals(_prefetchedNextUrl, next.YoutubeUrl, StringComparison.OrdinalIgnoreCase)) return;
            if (!TryGetHttpUri(next.YoutubeUrl, out var uri) || uri == null || !IsYouTubeUrl(uri)) return;

            var vid = VideoId.TryParse(next.YoutubeUrl);
            if (!vid.HasValue) return;

            // Đã có sẵn trong StreamCache -> đánh dấu sẵn sàng ngay!
            if (!string.IsNullOrEmpty(DatabaseManager.GetValidStreamUrl(next.YoutubeUrl)))
            {
                _prefetchedNextUrl = next.YoutubeUrl;
                UpdateQueueEmptyState();
                return;
            }

            if (Interlocked.CompareExchange(ref _prefetchInFlight, 1, 0) != 0) return;
            string urlToPrefetch = next.YoutubeUrl;
            VideoId targetVid = vid.Value;

            _ = Task.Run(async () =>
            {
                try
                {
                    var manifest = await _youtube.Videos.Streams.GetManifestAsync(targetVid);
                    IStreamInfo? info = (IStreamInfo?)manifest.GetAudioOnlyStreams()
                        .Where(s => s.Container.Name == "mp4" || s.Container.Name == "m4a")
                        .OrderByDescending(s => s.Bitrate)
                        .FirstOrDefault()
                        ?? manifest.GetMuxedStreams()
                            .Where(s => s.Container.Name == "mp4")
                            .OrderByDescending(s => s.Bitrate)
                            .FirstOrDefault();

                    if (info != null && !string.IsNullOrWhiteSpace(info.Url))
                    {
                        DatabaseManager.SaveStreamUrl(urlToPrefetch, info.Url);
                        _ = Dispatcher.InvokeAsync(() =>
                        {
                            _prefetchedNextUrl = urlToPrefetch;
                            UpdateQueueEmptyState();
                        });
                    }
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _prefetchInFlight, 0);
                }
            });
        }

        private void SpatialDspSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingSpatialUi || PreAmpSlider == null) return;
            _preAmpDb = (float)Math.Clamp(PreAmpSlider.Value, -6.0, 6.0);
            _stereoWidth = (float)Math.Clamp(StereoWidthSlider.Value, 0.0, 1.6);
            _balance = (float)Math.Clamp(BalanceSlider.Value, -1.0, 1.0);

            if (_dspPipeline != null)
            {
                _dspPipeline.PreAmpDb = _preAmpDb;
                _dspPipeline.StereoWidth = _stereoWidth;
                _dspPipeline.Balance = _balance;
            }

            UpdateSpatialLabels();
            DatabaseManager.SetUserPref("preamp", _preAmpDb.ToString("0.0", CultureInfo.InvariantCulture));
            DatabaseManager.SetUserPref("width", _stereoWidth.ToString("0.00", CultureInfo.InvariantCulture));
            DatabaseManager.SetUserPref("balance", _balance.ToString("0.00", CultureInfo.InvariantCulture));
        }

        private void ResetSpatialBtn_Click(object sender, RoutedEventArgs e)
        {
            _preAmpDb = 0f;
            _stereoWidth = 1.0f;
            _balance = 0f;
            _playbackSpeed = 1.0f;
            _reverbMix = 0f;
            if (_varispeedProvider != null) _varispeedProvider.Speed = 1.0f;
            if (_dspPipeline != null)
            {
                _dspPipeline.PreAmpDb = 0f;
                _dspPipeline.StereoWidth = 1.0f;
                _dspPipeline.Balance = 0f;
                _dspPipeline.ReverbMix = 0f;
            }
            SyncSpatialUiFromState();
            UpdateSignalPathDisplay();
            DatabaseManager.SetUserPref("preamp", "0.0");
            DatabaseManager.SetUserPref("width", "1.00");
            DatabaseManager.SetUserPref("balance", "0.00");
            DatabaseManager.SetUserPref("speed", "1.00");
            DatabaseManager.SetUserPref("reverb", "0.00");
            ShowNotification("Đã đặt lại không gian âm thanh, tốc độ & vang phòng về chuẩn nguyên bản.", "info");
        }

        private void SaveEqPrefs()
        {
            DatabaseManager.SetUserPref("eq_enabled", _eqEnabled ? "true" : "false");
            DatabaseManager.SetUserPref("eq_preset", _activeEqPresetKey);
            string serialized = string.Join(",", _eqGainsDb.Select(g => g.ToString("0.0", CultureInfo.InvariantCulture)));
            DatabaseManager.SetUserPref("eq_gains", serialized);
        }

        private void ApplyEqPreset(string presetKey, bool savePref)
        {
            var preset = AudioDspPipeline.Presets.FirstOrDefault(p => string.Equals(p.Key, presetKey, StringComparison.OrdinalIgnoreCase))
                         ?? AudioDspPipeline.Presets[0];
            _activeEqPresetKey = preset.Key;
            Array.Copy(preset.GainsDb, _eqGainsDb, 10);

            _dspPipeline?.SetAllBandGains(_eqGainsDb);
            SyncEqUiFromState();
            if (savePref)
            {
                SaveEqPrefs();
                ShowNotification($"Đã áp dụng âm thanh Equalizer: {preset.Name}", "info");
            }
        }

        private void SyncEqUiFromState()
        {
            _isUpdatingEqUi = true;
            for (int i = 0; i < 10; i++)
            {
                if (_eqSliders[i] != null)
                {
                    _eqSliders[i].Value = _eqGainsDb[i];
                    _eqSliders[i].IsEnabled = _eqEnabled;
                }
                if (_eqValueLabels[i] != null)
                    _eqValueLabels[i].Text = _eqGainsDb[i] >= 0 ? $"+{_eqGainsDb[i]:0.0}" : $"{_eqGainsDb[i]:0.0}";
            }

            foreach (var kv in _eqPresetButtons)
                kv.Value.Tag = string.Equals(kv.Key, _activeEqPresetKey, StringComparison.OrdinalIgnoreCase) ? "active" : null;

            string activePresetDisplayName = _eqPresetButtons.TryGetValue(_activeEqPresetKey, out var activeBtn) && activeBtn.Content is string lbl
                ? lbl
                : (AudioDspPipeline.Presets.FirstOrDefault(p => p.Key == _activeEqPresetKey)?.Name ?? "Tùy chỉnh");

            string presetLabel = !_eqEnabled
                ? "EQ: Tắt"
                : (_activeEqPresetKey == "custom" ? "EQ: Tùy chỉnh" : "EQ: " + activePresetDisplayName);

            if (QuickEqBadgeText != null)
                QuickEqBadgeText.Text = presetLabel;

            UpdateEqResponseCurve();
            UpdateSignalPathDisplay();
            _isUpdatingEqUi = false;
        }

        private void OnEqBandSliderChanged(int bandIdx, float newGainDb)
        {
            if (_isUpdatingEqUi) return;
            _eqGainsDb[bandIdx] = Math.Clamp(newGainDb, -12f, 12f);
            _activeEqPresetKey = "custom";
            if (_eqValueLabels[bandIdx] != null)
                _eqValueLabels[bandIdx].Text = _eqGainsDb[bandIdx] >= 0 ? $"+{_eqGainsDb[bandIdx]:0.0}" : $"{_eqGainsDb[bandIdx]:0.0}";

            _dspPipeline?.SetBandGain(bandIdx, _eqGainsDb[bandIdx]);
            foreach (var kv in _eqPresetButtons) kv.Value.Tag = null;
            if (QuickEqBadgeText != null) QuickEqBadgeText.Text = _eqEnabled ? "EQ: Tùy chỉnh" : "EQ: Tắt";
            UpdateEqResponseCurve();
            UpdateSignalPathDisplay();
            SaveEqPrefs();
        }

        private void EqEnabledCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingEqUi || !IsLoaded && EqEnabledCheckBox == null) return;
            _eqEnabled = EqEnabledCheckBox.IsChecked == true;
            if (_dspPipeline != null) _dspPipeline.EqEnabled = _eqEnabled;
            SyncEqUiFromState();
            SaveEqPrefs();
        }

        private void ResetEqBtn_Click(object sender, RoutedEventArgs e) => ApplyEqPreset("flat", savePref: true);

        private void UpdateSignalPathDisplay()
        {
            if (SignalPathText == null || SignalPathDetailText == null) return;
            string eqShort = _eqEnabled
                ? (AudioDspPipeline.Presets.FirstOrDefault(p => p.Key == _activeEqPresetKey)?.Name ?? "Tùy chỉnh")
                : "Direct";

            string normTag = _loudnessNormEnabled ? " → Loudness -14dB" : "";
            string cfTag = _crossfeedEnabled ? " → BS2B" : "";
            string fxTag = "";
            if (MathF.Abs(_playbackSpeed - 1f) >= 0.015f) fxTag += $" → {_playbackSpeed:0.00}x";
            if (_reverbMix > 0.01f) fxTag += $" → Reverb {(int)Math.Round(_reverbMix * 100)}%";
            if (_mfReader != null)
            {
                int khz = _mfReader.WaveFormat.SampleRate;
                string rateText = khz % 1000 == 0 ? $"{khz / 1000}kHz" : $"{khz / 1000.0:0.0}kHz";
                string chText = _mfReader.WaveFormat.Channels == 2 ? "Stereo" : $"{_mfReader.WaveFormat.Channels}ch";
                string outEngine = _waveOut is WasapiPlayer ? "WASAPI" : "WaveOut";

                SignalPathText.Text = MathF.Abs(_playbackSpeed - 1f) >= 0.015f
                    ? $"{_currentCodecLabel} • {_playbackSpeed:0.00}x"
                    : $"{_currentCodecLabel} • {rateText}";
                SignalPathDetailText.Text = $"{_currentCodecLabel} ({rateText} {chText}){fxTag}{cfTag} → 10-Band EQ [{eqShort}]{normTag} → Limiter → {outEngine}";
            }
            else
            {
                SignalPathText.Text = "DSP 32-bit";
                SignalPathDetailText.Text = $"Sẵn sàng{fxTag}{cfTag} → 10-Band Biquad EQ [{eqShort}]{normTag} → Soft-Clip Limiter → WASAPI";
            }
        }

        private void SyncVisualizerTimerState()
        {
            if (_isPlaying)
                _visualizerTimer.Start();
            else
            {
                _visualizerTimer.Stop();
                ResetVisualizerBarsToIdle();
            }
        }

        private void ResetVisualizerBarsToIdle()
        {
            for (int i = 0; i < SpectrumBarCount; i++)
            {
                _fftValues[i] = 0f;
                _fftPeakHolds[i] = 0f;
                if (_fftBars[i] != null) _fftBars[i].Height = 4;
                if (_fftPeakCaps[i] != null) _fftPeakCaps[i].Margin = new Thickness(0, 0, 0, 4);
            }
            if (VuLeftBar != null) VuLeftBar.Width = 0;
            if (VuRightBar != null) VuRightBar.Width = 0;
            if (VuDbReadoutText != null)
            {
                VuDbReadoutText.Text = "-∞ dB";
                VuDbReadoutText.Foreground = (Brush)Application.Current.FindResource("TextMutedBrush");
            }
        }

        private void VisualizerTimer_Tick(object? sender, EventArgs e)
        {
            if (!_isPlaying || _dspPipeline == null)
            {
                _visualizerTimer.Stop();
                ResetVisualizerBarsToIdle();
                return;
            }

            _dspPipeline.CaptureSpectrumAndLevels(_fftValues, out float leftPeak, out float rightPeak);

            double maxBarH = 34.0;
            for (int i = 0; i < SpectrumBarCount; i++)
            {
                float v = _fftValues[i];
                double h = 3.5 + v * maxBarH;
                _fftBars[i].Height = Math.Clamp(h, 3.5, 38.0);

                if (_visualizerMode == 2 && _fftPeakCaps[i] != null)
                {
                    if (v >= _fftPeakHolds[i])
                        _fftPeakHolds[i] = v;
                    else
                        _fftPeakHolds[i] = MathF.Max(0f, _fftPeakHolds[i] - 0.024f);

                    double capBottom = Math.Clamp(4.5 + _fftPeakHolds[i] * maxBarH, 4.5, 35.5);
                    _fftPeakCaps[i].Margin = new Thickness(0, 0, 0, capBottom);
                }
            }

            double vuMaxWidth = 228.0;
            if (VuLeftBar != null) VuLeftBar.Width = Math.Clamp(leftPeak * vuMaxWidth, 0, vuMaxWidth);
            if (VuRightBar != null) VuRightBar.Width = Math.Clamp(rightPeak * vuMaxWidth, 0, vuMaxWidth);

            if (VuDbReadoutText != null)
            {
                float peak = MathF.Max(leftPeak, rightPeak);
                if (peak <= 0.0005f)
                {
                    VuDbReadoutText.Text = "-∞ dB";
                    VuDbReadoutText.Foreground = (Brush)Application.Current.FindResource("TextMutedBrush");
                }
                else
                {
                    float db = Math.Clamp(20f * MathF.Log10(peak), -60f, 0f);
                    VuDbReadoutText.Text = $"{db:0.0} dB";
                    VuDbReadoutText.Foreground = db >= -1.2f
                        ? (Brush)Application.Current.FindResource("WarningBrush")
                        : (Brush)Application.Current.FindResource("StudioCyanBrush");
                }
            }

            if (LimiterStatusText != null)
            {
                LimiterStatusText.Text = _dspPipeline.LimiterEngaged ? "Limiter: Đang bảo vệ đỉnh" : "Limiter: Sạch (Không méo)";
                LimiterStatusText.Foreground = _dspPipeline.LimiterEngaged
                    ? (Brush)Application.Current.FindResource("WarningBrush")
                    : new SolidColorBrush(Color.FromRgb(0x34, 0xD3, 0x99));
            }
            if (_loudnessNormEnabled && LoudnessGainText != null)
            {
                float gDb = _dspPipeline.CurrentAutoGainDb;
                LoudnessGainText.Text = gDb >= 0 ? $"Auto: +{gDb:0.0} dB" : $"Auto: {gDb:0.0} dB";
            }

            if (AudioPulseChanged != null)
            {
                for (int g = 0; g < 5; g++)
                {
                    float sum = 0f;
                    int baseIdx = g * 4;
                    for (int k = 0; k < 4; k++) sum += _fftValues[baseIdx + k];
                    _miniPulse5[g] = sum * 0.25f;
                }
                AudioPulseChanged.Invoke(_miniPulse5);
            }
        }

        private void ApplyAmbientPalette(AmbientPalette palette)
        {
            _currentAmbient = palette;
            StageAmbientStop1.Color = palette.DeepBackdrop;
            LyricsAmbientStop.Color = palette.DeepBackdrop;
            ArtworkGlowEffect.Color = palette.PrimaryAccent;

            var barBrush = new LinearGradientBrush(
                palette.PrimaryAccent,
                Color.FromRgb(0x63, 0x66, 0xF1),
                new Point(0, 0),
                new Point(0, 1));
            barBrush.Freeze();

            for (int i = 0; i < SpectrumBarCount; i++)
            {
                if (_fftBars[i] != null)
                    _fftBars[i].Background = barBrush;
            }
        }

        // =====================================================================
        // STAGE NAVIGATION & ZEN FOCUS MODE
        // =====================================================================
        private void SwitchStageTab(string tabKey)
        {
            _activeStageTab = tabKey;

            NavDiscoverBtn.Tag = tabKey == "discover" ? "active" : null;
            NavLyricsBtn.Tag = tabKey == "lyrics" ? "active" : null;
            NavLibraryBtn.Tag = tabKey == "library" ? "active" : null;
            NavQueueBtn.Tag = tabKey == "queue" ? "active" : null;
            NavAudioLabBtn.Tag = tabKey == "audiolab" ? "active" : null;
            NavLocalVaultBtn.Tag = tabKey == "local" ? "active" : null;

            DiscoverWorkspaceGrid.Visibility = tabKey == "discover" ? Visibility.Visible : Visibility.Collapsed;
            LyricsWorkspaceGrid.Visibility = tabKey == "lyrics" ? Visibility.Visible : Visibility.Collapsed;
            LibraryWorkspaceGrid.Visibility = tabKey == "library" ? Visibility.Visible : Visibility.Collapsed;
            QueueWorkspaceGrid.Visibility = tabKey == "queue" ? Visibility.Visible : Visibility.Collapsed;
            AudioLabWorkspaceGrid.Visibility = tabKey == "audiolab" ? Visibility.Visible : Visibility.Collapsed;
            LocalVaultWorkspaceGrid.Visibility = tabKey == "local" ? Visibility.Visible : Visibility.Collapsed;

            if (tabKey == "library")
            {
                RefreshLibraryList();
                if (_activeLibraryItem == null && LibraryList.Items.Count > 0)
                    LibraryList.SelectedIndex = 0;
                else if (_activeLibraryItem != null)
                    RefreshActiveLibraryDetail();
            }
            else if (tabKey == "lyrics")
            {
                ScrollToActiveLyricLine();
            }
            else if (tabKey == "audiolab")
            {
                PopulateOutputDevicesComboBox();
                _audioService?.RefreshCurrentDevice();
                Dispatcher.InvokeAsync(UpdateEqResponseCurve, DispatcherPriority.Loaded);
            }
            else if (tabKey == "local")
            {
                RefreshLocalVault();
            }
        }

        private void NavDiscover_Click(object sender, RoutedEventArgs e)
        {
            if (_isFocusMode) SetFocusMode(false);
            SwitchStageTab("discover");
        }

        private void NavLyrics_Click(object sender, RoutedEventArgs e) => SwitchStageTab("lyrics");
        private void OpenLibraryTab_Click(object sender, RoutedEventArgs e)
        {
            if (_isFocusMode) SetFocusMode(false);
            SwitchStageTab("library");
        }
        private void NavQueue_Click(object sender, RoutedEventArgs e)
        {
            if (_isFocusMode) SetFocusMode(false);
            SwitchStageTab("queue");
        }
        private void OpenAudioLabTab_Click(object sender, RoutedEventArgs e)
        {
            if (_isFocusMode) SetFocusMode(false);
            SwitchStageTab("audiolab");
        }
        private void NavLocalVault_Click(object sender, RoutedEventArgs e)
        {
            if (_isFocusMode) SetFocusMode(false);
            SwitchStageTab("local");
        }

        private void AlbumArtStage_Click(object sender, RoutedEventArgs e)
        {
            if (_activeStageTab == "lyrics")
                ToggleFocusMode_Click(sender, e);
            else
                SwitchStageTab("lyrics");
        }

        private void ToggleFocusMode_Click(object sender, RoutedEventArgs e) => SetFocusMode(!_isFocusMode);

        private void SetFocusMode(bool enable)
        {
            _isFocusMode = enable;
            if (enable)
            {
                AcousticStageCol.Width = new GridLength(410);
                WorkspaceHeaderRow.Height = new GridLength(0);
                WorkspaceNavBar.Visibility = Visibility.Collapsed;
                SwitchStageTab("lyrics");
                ShowNotification("Đã bật Chế độ Tập trung (Bấm F hoặc Esc để thoát)", "info");
            }
            else
            {
                AcousticStageCol.Width = new GridLength(346);
                WorkspaceHeaderRow.Height = new GridLength(56);
                WorkspaceNavBar.Visibility = Visibility.Visible;
            }
        }

        // =====================================================================
        // KINETIC SYNCED LYRICS STAGE (LRCLIB + LOCAL .LRC + CLICK-TO-SEEK)
        // =====================================================================
        private void LoadLyricsForCurrentTrack(bool forceReload = false)
        {
            _lyricsCts?.Cancel();
            _lyricsCts?.Dispose();
            _lyricsCts = new CancellationTokenSource();
            var token = _lyricsCts.Token;

            _currentLyrics.Clear();
            _currentLyricsSynced = false;
            _activeLyricIndex = -1;
            _lyricsOffsetSeconds = 0.0;
            CurrentActiveLyricText = "";
            ActiveLyricLineChanged?.Invoke("");
            LyricsOffsetText.Text = "0.0s";
            LyricsList.ItemsSource = null;

            if (string.IsNullOrWhiteSpace(_currentSourceUrl) || _currentSongTitle == "Chưa có bài hát đang phát")
            {
                LyricsSourceText.Text = "Chưa có bài hát";
                LyricsStatusTitle.Text = "Chưa có bài hát đang phát";
                LyricsStatusSub.Text = "Phát một bài hát bất kỳ để tự động tải lời đồng bộ từ LRCLIB hoặc tệp .lrc cục bộ.";
                LyricsStatusPanel.Visibility = Visibility.Visible;
                return;
            }

            string title = _currentSongTitle;
            string artist = _currentArtistName;
            string? src = _currentSourceUrl;
            TimeSpan duration = TotalDuration;

            // Khôi phục độ lệch lời bài hát đã tinh chỉnh riêng cho từng bài
            string lrcKey = BuildLyricsCacheKey(title, artist);
            if (double.TryParse(DatabaseManager.GetUserPref("lrc_off:" + lrcKey, "0"), NumberStyles.Float, CultureInfo.InvariantCulture, out double savedOff)
                && Math.Abs(savedOff) <= 30.0)
            {
                _lyricsOffsetSeconds = Math.Round(savedOff, 1);
                LyricsOffsetText.Text = FormatLyricsOffsetLabel(_lyricsOffsetSeconds);
            }

            LyricsSourceText.Text = "Đang tìm lời...";
            LyricsStatusTitle.Text = $"Đang tìm lời cho \"{title}\"";
            LyricsStatusSub.Text = "Đang kiểm tra tệp .lrc cục bộ, bộ nhớ đệm SQLite và thư viện mở LRCLIB...";
            LyricsStatusPanel.Visibility = Visibility.Visible;

            _ = Task.Run(async () =>
            {
                try
                {
                    if (forceReload)
                    {
                        string key = $"{LyricsService.CleanSongTitleForLyrics(title).ToLowerInvariant()}|{LyricsService.CleanArtistForLyrics(artist).ToLowerInvariant()}";
                        DatabaseManager.DeleteCachedLyrics(key);
                    }

                    var res = await LyricsService.GetLyricsAsync(title, artist, src, duration, token);
                    if (token.IsCancellationRequested) return;

                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (token.IsCancellationRequested) return;
                        ApplyLyricsResult(res);
                    });
                }
                catch (OperationCanceledException) { }
                catch
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (token.IsCancellationRequested) return;
                        LyricsSourceText.Text = "Chưa có lời";
                        LyricsStatusTitle.Text = "Chưa tìm thấy lời bài hát";
                        LyricsStatusSub.Text = "Bạn có thể nạp tệp .lrc từ máy tính bằng nút bên dưới.";
                        LyricsStatusPanel.Visibility = Visibility.Visible;
                    });
                }
            }, token);
        }

        private void ApplyLyricsResult(LyricsResult res)
        {
            if (!res.Found)
            {
                _currentLyrics.Clear();
                _currentLyricsSynced = false;
                LyricsList.ItemsSource = null;
                LyricsSourceText.Text = "Chưa có lời";
                LyricsStatusTitle.Text = $"Chưa có lời cho \"{_currentSongTitle}\"";
                LyricsStatusSub.Text = "Bài hát này có thể là bản remix/live hoặc chưa có trên LRCLIB. Bạn vẫn có thể nạp tệp .lrc thủ công.";
                LyricsStatusPanel.Visibility = Visibility.Visible;
                return;
            }

            if (res.IsInstrumental)
            {
                _currentLyrics.Clear();
                _currentLyricsSynced = false;
                LyricsList.ItemsSource = null;
                LyricsSourceText.Text = res.Source;
                LyricsStatusTitle.Text = "Nhạc không lời (Instrumental)";
                LyricsStatusSub.Text = "Thưởng thức giai điệu và phổ tần số FFT thời gian thực bên trái.";
                LyricsStatusPanel.Visibility = Visibility.Visible;
                return;
            }

            _currentLyrics = res.Lines;
            _currentLyricsSynced = res.IsSynced;
            _activeLyricIndex = -1;
            LyricsSourceText.Text = res.Source;
            LyricsStatusPanel.Visibility = Visibility.Collapsed;
            LyricsList.ItemsSource = _currentLyrics;
            UpdateActiveLyricLine(CurrentPosition);
        }

        private void UpdateActiveLyricLine(TimeSpan currentPos)
        {
            if (!_currentLyricsSynced || _currentLyrics.Count == 0) return;

            int nextIdx = LyricsService.FindActiveLineIndex(_currentLyrics, currentPos, _lyricsOffsetSeconds);
            if (nextIdx == _activeLyricIndex) return;

            _activeLyricIndex = nextIdx;
            for (int i = 0; i < _currentLyrics.Count; i++)
            {
                _currentLyrics[i].IsActive = (i == nextIdx);
                _currentLyrics[i].IsPast = (nextIdx >= 0 && i < nextIdx);
            }
            LyricsList.Items.Refresh();

            CurrentActiveLyricText = (nextIdx >= 0 && nextIdx < _currentLyrics.Count)
                ? _currentLyrics[nextIdx].Text
                : "";
            ActiveLyricLineChanged?.Invoke(CurrentActiveLyricText);

            // Tự cuộn mượt dòng đang hát vào vùng giữa khung nhìn
            if (nextIdx >= 0 && LyricsWorkspaceGrid.Visibility == Visibility.Visible)
                ScrollToActiveLyricLine();
        }

        private void ScrollToActiveLyricLine()
        {
            if (_activeLyricIndex < 0 || _activeLyricIndex >= _currentLyrics.Count) return;
            int idx = _activeLyricIndex;
            Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    if (LyricsList.ItemContainerGenerator.ContainerFromIndex(idx) is FrameworkElement container)
                    {
                        var transform = container.TransformToAncestor(LyricsScrollViewer);
                        var rect = transform.TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
                        double targetOffset = LyricsScrollViewer.VerticalOffset + rect.Top - (LyricsScrollViewer.ViewportHeight * 0.38);
                        LyricsScrollViewer.ScrollToVerticalOffset(Math.Max(0, targetOffset));
                    }
                }
                catch { }
            }, DispatcherPriority.Background);
        }

        private void LyricLine_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is LyricLine line && line.HasTimestamp)
            {
                double target = Math.Max(0, line.Timestamp.TotalSeconds - _lyricsOffsetSeconds);
                CommitSeek(target);
                UpdateActiveLyricLine(TimeSpan.FromSeconds(target));
            }
        }

        public static string BuildLyricsCacheKey(string title, string artist)
        {
            return $"{LyricsService.CleanSongTitleForLyrics(title).ToLowerInvariant()}|{LyricsService.CleanArtistForLyrics(artist).ToLowerInvariant()}";
        }

        private static string FormatLyricsOffsetLabel(double seconds)
        {
            if (Math.Abs(seconds) < 0.05) return "0.0s";
            return $"{(seconds > 0 ? "+" : "")}{seconds:0.0}s";
        }

        private void PersistCurrentLyricsOffset()
        {
            if (!HasCurrentTrack || string.IsNullOrWhiteSpace(_currentSongTitle)) return;
            string key = BuildLyricsCacheKey(_currentSongTitle, _currentArtistName);
            DatabaseManager.SetUserPref("lrc_off:" + key, _lyricsOffsetSeconds.ToString("0.0", CultureInfo.InvariantCulture));
        }

        private void LyricsOffsetMinus_Click(object sender, RoutedEventArgs e)
        {
            _lyricsOffsetSeconds = Math.Clamp(Math.Round(_lyricsOffsetSeconds - 0.5, 1), -30.0, 30.0);
            LyricsOffsetText.Text = FormatLyricsOffsetLabel(_lyricsOffsetSeconds);
            PersistCurrentLyricsOffset();
            UpdateActiveLyricLine(CurrentPosition);
        }

        private void LyricsOffsetPlus_Click(object sender, RoutedEventArgs e)
        {
            _lyricsOffsetSeconds = Math.Clamp(Math.Round(_lyricsOffsetSeconds + 0.5, 1), -30.0, 30.0);
            LyricsOffsetText.Text = FormatLyricsOffsetLabel(_lyricsOffsetSeconds);
            PersistCurrentLyricsOffset();
            UpdateActiveLyricLine(CurrentPosition);
        }

        private void LyricsOffsetReset_Click(object sender, MouseButtonEventArgs e)
        {
            if (Math.Abs(_lyricsOffsetSeconds) < 0.05) return;
            _lyricsOffsetSeconds = 0.0;
            LyricsOffsetText.Text = "0.0s";
            PersistCurrentLyricsOffset();
            UpdateActiveLyricLine(CurrentPosition);
            ShowNotification("Đã đặt lại độ lệch lời bài hát về 0.0s.", "info");
        }

        private void ReloadLyrics_Click(object sender, RoutedEventArgs e) => LoadLyricsForCurrentTrack(forceReload: true);

        private void CopyLyrics_Click(object sender, RoutedEventArgs e)
        {
            if (_currentLyrics == null || _currentLyrics.Count == 0)
            {
                ShowNotification("Hiện chưa có lời bài hát để sao chép.", "warning");
                return;
            }
            try
            {
                string text = string.Join(Environment.NewLine, _currentLyrics.Select(l => l.Text));
                Clipboard.SetText(text);
                ShowNotification($"Đã sao chép {_currentLyrics.Count} dòng lời bài hát vào bộ nhớ tạm!", "info");
            }
            catch { }
        }

        private void SaveLyricsLrc_Click(object sender, RoutedEventArgs e)
        {
            if (_currentLyrics == null || _currentLyrics.Count == 0)
            {
                ShowNotification("Hiện chưa có lời bài hát để xuất tệp .lrc.", "warning");
                return;
            }

            string safeTitle = string.Join("_", _currentSongTitle.Split(Path.GetInvalidFileNameChars()));
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Lưu lời bài hát (.lrc)",
                Filter = "Tệp lời đồng bộ LRC (*.lrc)|*.lrc|Văn bản thuần (*.txt)|*.txt",
                FileName = safeTitle + ".lrc"
            };
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    var sb = new System.Text.StringBuilder();
                    sb.AppendLine($"[ti:{_currentSongTitle}]");
                    sb.AppendLine($"[ar:{_currentArtistName}]");
                    sb.AppendLine("[by:Sound Studio 3.2]");
                    foreach (var line in _currentLyrics)
                    {
                        if (line.HasTimestamp)
                        {
                            int totalMin = (int)line.Timestamp.TotalMinutes;
                            sb.AppendLine($"[{totalMin:00}:{line.Timestamp.Seconds:00}.{line.Timestamp.Milliseconds / 10:00}]{line.Text}");
                        }
                        else
                        {
                            sb.AppendLine(line.Text);
                        }
                    }
                    File.WriteAllText(dlg.FileName, sb.ToString(), System.Text.Encoding.UTF8);
                    ShowNotification($"Đã lưu tệp lời '{Path.GetFileName(dlg.FileName)}' thành công!", "info");
                }
                catch (Exception ex)
                {
                    ShowNotification($"Lỗi lưu tệp lời: {ex.Message}", "error");
                }
            }
        }

        private void LoadManualLrc_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Chọn tệp lời bài hát (.lrc hoặc .txt)",
                Filter = "Tệp lời bài hát (*.lrc;*.txt)|*.lrc;*.txt|Tất cả tệp (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    string raw = File.ReadAllText(dlg.FileName);
                    var parsed = LyricsService.ParseLrcOrPlain(raw, $"Tệp: {Path.GetFileName(dlg.FileName)}");
                    ApplyLyricsResult(parsed);
                    if (HasCurrentTrack && !string.IsNullOrWhiteSpace(_currentSongTitle) && parsed.Found && parsed.Lines.Count > 0)
                    {
                        string cacheKey = BuildLyricsCacheKey(_currentSongTitle, _currentArtistName);
                        DatabaseManager.SaveCachedLyrics(cacheKey, parsed.IsSynced ? raw : null, parsed.IsSynced ? null : raw, false);
                        ShowNotification($"Đã nạp & lưu vĩnh viễn lời bài hát từ '{Path.GetFileName(dlg.FileName)}'!", "info");
                    }
                    else
                    {
                        ShowNotification($"Đã nạp lời bài hát từ '{Path.GetFileName(dlg.FileName)}'", "info");
                    }
                }
                catch (Exception ex)
                {
                    ShowNotification($"Không đọc được tệp lời: {ex.Message}", "error");
                }
            }
        }

        // =====================================================================
        // SLEEP TIMER WITH GENTLE 3-SECOND FADE-OUT
        // =====================================================================
        private void SleepTimerBtn_Click(object sender, RoutedEventArgs e) => SleepTimerPopup.IsOpen = !SleepTimerPopup.IsOpen;

        private void SetSleepTimerPreset_Click(object sender, RoutedEventArgs e)
        {
            SleepTimerPopup.IsOpen = false;
            if (sender is not FrameworkElement el || !int.TryParse(el.Tag?.ToString(), out int minutes))
                return;

            _isSleepFadingOut = false;
            if (_dspPipeline != null) _dspPipeline.FadeMultiplier = 1.0f;

            if (minutes == 0)
            {
                _sleepTimerTargetUtc = null;
                _sleepAfterCurrentTrack = false;
                SleepTimerBtn.Tag = null;
                SleepTimerCountdownText.Visibility = Visibility.Collapsed;
                SleepTimerLabStatusText.Text = "Đang tắt — Chọn thời gian để nhạc tự động nhỏ dần êm ái rồi tạm dừng";
                ShowNotification("Đã tắt hẹn giờ tắt nhạc.", "info");
            }
            else if (minutes == -1)
            {
                _sleepTimerTargetUtc = null;
                _sleepAfterCurrentTrack = true;
                SleepTimerBtn.Tag = "active";
                SleepTimerCountdownText.Text = "Hết bài";
                SleepTimerCountdownText.Visibility = Visibility.Visible;
                SleepTimerLabStatusText.Text = "Đang bật — Nhạc sẽ tự động dừng ngay sau khi phát xong bài hiện tại.";
                ShowNotification("Hẹn giờ: sẽ tự động dừng sau khi hết bài này.", "info");
            }
            else
            {
                _sleepAfterCurrentTrack = false;
                _sleepTimerTargetUtc = DateTime.UtcNow.AddMinutes(minutes);
                SleepTimerBtn.Tag = "active";
                SleepTimerCountdownText.Text = $"{minutes}m";
                SleepTimerCountdownText.Visibility = Visibility.Visible;
                SleepTimerLabStatusText.Text = $"Đang đếm ngược {minutes} phút — Nhạc sẽ nhỏ dần trong 3 giây cuối trước khi tạm dừng.";
                ShowNotification($"Đã hẹn giờ tắt nhạc sau {minutes} phút.", "info");
            }
        }

        private void TickSleepTimer()
        {
            if (!_sleepTimerTargetUtc.HasValue) return;
            TimeSpan remaining = _sleepTimerTargetUtc.Value - DateTime.UtcNow;

            if (remaining <= TimeSpan.Zero)
            {
                _sleepTimerTargetUtc = null;
                _isSleepFadingOut = false;
                if (_dspPipeline != null) _dspPipeline.FadeMultiplier = 1.0f;
                SleepTimerBtn.Tag = null;
                SleepTimerCountdownText.Visibility = Visibility.Collapsed;
                SleepTimerLabStatusText.Text = "Đã tự động tạm dừng nhạc theo hẹn giờ.";

                if (_isPlaying)
                    PlayButton_Click(this, new RoutedEventArgs());

                ShowNotification("Hẹn giờ tắt nhạc đã kết thúc — Chúc bạn ngủ ngon!", "info");
                return;
            }

            // Làm nhỏ dần êm ái trong 3 giây cuối cùng
            if (remaining.TotalSeconds <= 3.0)
            {
                _isSleepFadingOut = true;
                if (_dspPipeline != null)
                    _dspPipeline.FadeMultiplier = (float)Math.Clamp(remaining.TotalSeconds / 3.0, 0.02, 1.0);
            }

            string badge = remaining.TotalMinutes >= 1
                ? $"{(int)Math.Ceiling(remaining.TotalMinutes)}m"
                : $"{(int)Math.Ceiling(remaining.TotalSeconds)}s";
            SleepTimerCountdownText.Text = badge;
            SleepTimerLabStatusText.Text = $"Còn lại {FormatTime(remaining)} trước khi tự động tạm dừng nhạc.";
        }

        // =====================================================================
        // LIVE SEARCH, MOOD STUDIO, TASTE INSIGHTS & FAVORITES
        // =====================================================================
        private void UpdateHomeGreeting()
        {
            if (HomeGreetingText == null) return;
            int h = DateTime.Now.Hour;
            string prefix = h < 12 ? "Chào buổi sáng" : (h < 18 ? "Chào buổi chiều" : "Chào buổi tối");
            HomeGreetingText.Text = App.CurrentUser != null
                ? $"{prefix}, {App.CurrentUser.DisplayName}"
                : prefix;

            var profile = DatabaseManager.BuildUserTasteProfile();
            if (profile.TopArtists.Count > 0)
            {
                TasteInsightSubText.Text = $"Gu cá nhân: {string.Join(", ", profile.TopArtists.Take(4))} • AI {(OllamaAiService.IsEnabled ? OllamaAiService.ModelName : "Nội bộ")}";
                TopArtistsChipList.ItemsSource = profile.TopArtists.Take(6).ToList();
                TopArtistsSection.Visibility = Visibility.Visible;
            }
            else
            {
                TasteInsightSubText.Text = "Trạm phát nhạc độc lập • DSP 10-band • Lời bài hát đồng bộ • Ollama AI DJ";
                TopArtistsSection.Visibility = Visibility.Collapsed;
            }
        }

        private void MoodCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.Tag is string moodPrompt && !string.IsNullOrWhiteSpace(moodPrompt))
            {
                _ = SearchByAiMoodToTableAsync(moodPrompt);
            }
        }

        private void TopArtistChip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Content is string artist && !string.IsNullOrWhiteSpace(artist))
            {
                YoutubeUrlTextBox.Text = artist;
                _ = SearchTracksToTableAsync(artist);
            }
        }

        private void UpdateFavoriteButtonState()
        {
            if (BottomFavoriteBtn == null) return;
            bool hasTrack = !string.IsNullOrEmpty(_currentSourceUrl);
            BottomFavoriteBtn.IsEnabled = hasTrack;
            bool liked = hasTrack && DatabaseManager.IsFavorite(_currentSourceUrl);
            BottomFavoriteBtn.Tag = liked ? "liked" : "unliked";
        }

        private void ToggleFavorite_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_currentSourceUrl))
            {
                ShowNotification("Hãy phát một bài hát để lưu vào mục Yêu thích.", "warning");
                return;
            }

            bool nowLiked = DatabaseManager.ToggleFavorite(
                _currentSongTitle,
                _currentArtistName,
                _currentSourceUrl,
                _currentThumbnailUrl ?? "");

            UpdateFavoriteButtonState();
            SyncRowFavoriteFlags(_currentSourceUrl, nowLiked);
            RefreshLibraryList();
            if (_activeLibraryItem?.IsFavorites == true)
                RefreshActiveLibraryDetail();

            ShowNotification(
                nowLiked ? $"Đã thêm '{_currentSongTitle}' vào Bài hát đã thích" : $"Đã bỏ '{_currentSongTitle}' khỏi Bài hát đã thích",
                "info");
            NotifyPlaybackStateChanged();
        }

        public void ToggleCurrentFavorite() => ToggleFavorite_Click(this, new RoutedEventArgs());

        public void AdjustAppVolume(double delta)
        {
            if (AppVolumeSlider != null)
                AppVolumeSlider.Value = Math.Clamp(AppVolumeSlider.Value + delta, 0.0, 1.0);
        }

        public void NotifyTrayMinimized()
        {
            _notifyIcon?.ShowBalloonTip(1500, "Sound Studio", "Ứng dụng đang phát nhạc dưới nền. Nhấp đúp biểu tượng khay để mở lại.", Forms.ToolTipIcon.Info);
        }

        private void ToggleRowFavorite_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is not DisplayTrackRow row) return;
            if (string.IsNullOrWhiteSpace(row.UrlOrQuery)) return;

            bool nowLiked = DatabaseManager.ToggleFavorite(
                row.SongTitle,
                row.ArtistName,
                row.UrlOrQuery,
                row.SafeThumbnailUrl ?? "");

            row.IsFavorited = nowLiked;
            SyncRowFavoriteFlags(row.UrlOrQuery, nowLiked);
            UpdateFavoriteButtonState();
            RefreshLibraryList();
            if (_activeLibraryItem?.IsFavorites == true)
                RefreshActiveLibraryDetail();

            ShowNotification(
                nowLiked ? $"Đã thêm '{row.SongTitle}' vào Bài hát đã thích" : $"Đã bỏ '{row.SongTitle}' khỏi Bài hát đã thích",
                "info");
        }

        private void SyncRowFavoriteFlags(string? url, bool isFav)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            void UpdateList(ItemsControl? ic, List<DisplayTrackRow>? backing = null)
            {
                if (backing != null)
                {
                    foreach (var r in backing)
                        if (string.Equals(r.UrlOrQuery, url, StringComparison.OrdinalIgnoreCase))
                            r.IsFavorited = isFav;
                }
                if (ic?.ItemsSource is IEnumerable<DisplayTrackRow> rows)
                {
                    foreach (var r in rows)
                        if (string.Equals(r.UrlOrQuery, url, StringComparison.OrdinalIgnoreCase))
                            r.IsFavorited = isFav;
                    ic.Items.Refresh();
                }
            }
            UpdateList(HistoryList, _allHomeRows);
            UpdateList(PlaylistTracksList, _activePlaylistRows);
            UpdateList(LocalTracksList, _allLocalVaultRows);
        }

        private void RefreshActiveTrackHighlights()
        {
            void Refresh(ItemsControl? ic, List<DisplayTrackRow>? backing = null)
            {
                if (backing != null)
                {
                    foreach (var r in backing)
                        r.IsCurrentlyPlaying = !string.IsNullOrEmpty(_currentSourceUrl) &&
                            string.Equals(r.UrlOrQuery, _currentSourceUrl, StringComparison.OrdinalIgnoreCase);
                }
                if (ic?.ItemsSource is IEnumerable<DisplayTrackRow> rows)
                {
                    foreach (var r in rows)
                        r.IsCurrentlyPlaying = !string.IsNullOrEmpty(_currentSourceUrl) &&
                            string.Equals(r.UrlOrQuery, _currentSourceUrl, StringComparison.OrdinalIgnoreCase);
                    ic.Items.Refresh();
                }
            }
            Refresh(HistoryList, _allHomeRows);
            Refresh(PlaylistTracksList, _activePlaylistRows);
            Refresh(LocalTracksList, _allLocalVaultRows);
        }

        private void ToggleAiSearchMode_Click(object sender, RoutedEventArgs e)
        {
            _isAiSearchMode = !_isAiSearchMode;
            AiSearchToggleBtn.Tag = _isAiSearchMode ? "active" : "off";
            YoutubeUrlTextBox.Tag = _isAiSearchMode
                ? "Mô tả tâm trạng/gu nhạc cho AI... (VD: nhạc chiến game giống K/DA)"
                : "Tìm bài hát, nghệ sĩ, dán link hoặc bật AI theo tâm trạng... (Ctrl+K)";
            LoadAudioBtn.Content = _isAiSearchMode ? "Tìm AI" : "Tìm";
            YoutubeUrlTextBox.Focus();

            ShowNotification(
                _isAiSearchMode
                    ? $"Đã bật chế độ Tìm nhạc bằng AI ({OllamaAiService.ModelName}). Hãy nhập tâm trạng hoặc mô tả gu nhạc!"
                    : "Đã chuyển về chế độ tìm kiếm nhanh thông thường.",
                "info");
        }

        private async void AiDjForYou_Click(object sender, RoutedEventArgs e)
        {
            _searchCts?.Cancel();
            _searchCts?.Dispose();
            _searchCts = new CancellationTokenSource();
            var token = _searchCts.Token;

            if (_isFocusMode) SetFocusMode(false);
            SwitchStageTab("discover");
            HomeChipAll.Tag = null;
            HomeChipAiDj.Tag = "active";
            MoodStudioSection.Visibility = Visibility.Collapsed;
            ClearHistoryBtn.Visibility = Visibility.Collapsed;
            AiSummaryBanner.Visibility = Visibility.Visible;
            AiEngineBadgeText.Text = OllamaAiService.IsEnabled ? $"Ollama • {OllamaAiService.ModelName}" : "Local Taste";
            AiSummaryText.Text = "Đang phân tích hồ sơ gu nghe nhạc (yêu thích, playlist, lịch sử, khung giờ)...";
            QueueAiTracksBtn.Visibility = Visibility.Collapsed;
            HomeListTitleText.Text = "AI DJ — Dành riêng cho bạn";
            HistoryCountText.Text = "Đang tạo...";
            LoadAudioBtn.IsEnabled = false;

            try
            {
                string? seedTitle = !string.IsNullOrEmpty(_currentSourceUrl) && _currentSongTitle != "Chưa có bài hát đang phát"
                    ? _currentSongTitle
                    : null;
                string? seedArtist = seedTitle != null && _currentArtistName != "Nhạc trên máy" && _currentArtistName != "Sound Studio"
                    ? _currentArtistName
                    : null;

                int uid = App.CurrentUser?.Id ?? 0;
                var result = await RecommendationService.GetPersonalRecommendationsAsync(seedTitle, seedArtist, uid, token);
                if (token.IsCancellationRequested) return;

                RenderAiRecommendationTable(result, "AI DJ — Dành riêng cho bạn");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                AiSummaryBanner.Visibility = Visibility.Collapsed;
                LoadHistory();
                ShowNotification($"Lỗi tạo danh sách AI DJ: {FormatFriendlyError(ex)}", "error");
            }
            finally
            {
                if (!token.IsCancellationRequested)
                    LoadAudioBtn.IsEnabled = true;
            }
        }

        private async Task SearchByAiMoodToTableAsync(string prompt)
        {
            _searchCts?.Cancel();
            _searchCts?.Dispose();
            _searchCts = new CancellationTokenSource();
            var token = _searchCts.Token;

            DatabaseManager.AddSearchHistory(prompt, isAiMode: true);
            _lastBannerPlaylistName = $"AI Mix: {(prompt.Length > 28 ? prompt.Substring(0, 28) + "…" : prompt)}";
            LoadAudioBtn.IsEnabled = false;
            if (_isFocusMode) SetFocusMode(false);
            SwitchStageTab("discover");
            HomeChipAll.Tag = null;
            HomeChipAiDj.Tag = "active";
            MoodStudioSection.Visibility = Visibility.Collapsed;
            ClearHistoryBtn.Visibility = Visibility.Collapsed;
            AiSummaryBanner.Visibility = Visibility.Visible;
            AiEngineBadgeText.Text = OllamaAiService.IsEnabled ? $"Ollama • {OllamaAiService.ModelName}" : "Local Fallback";
            AiSummaryText.Text = $"AI đang phân tích tâm trạng \"{prompt}\" kết hợp với gu nhạc của bạn...";
            QueueAiTracksBtn.Visibility = Visibility.Collapsed;
            HomeListTitleText.Text = $"AI Tìm nhạc: \"{prompt}\"";
            HistoryCountText.Text = "Đang suy nghĩ...";

            try
            {
                int uid = App.CurrentUser?.Id ?? 0;
                var result = await RecommendationService.SearchByAiMoodAsync(prompt, uid, token);
                if (token.IsCancellationRequested) return;

                RenderAiRecommendationTable(result, $"AI Tìm nhạc: \"{prompt}\"");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                AiSummaryBanner.Visibility = Visibility.Collapsed;
                LoadHistory();
                ShowNotification($"Lỗi tìm nhạc bằng AI: {FormatFriendlyError(ex)}", "error");
            }
            finally
            {
                if (!token.IsCancellationRequested)
                    LoadAudioBtn.IsEnabled = true;
            }
        }

        private void RenderAiRecommendationTable(HybridRecommendationResult result, string heading)
        {
            var favSet = DatabaseManager.GetFavoriteUrlSet();
            var rows = new List<DisplayTrackRow>();
            int idx = 1;
            foreach (var t in result.Tracks)
            {
                rows.Add(new DisplayTrackRow
                {
                    Index = idx++,
                    SongTitle = t.Title,
                    ArtistName = t.DisplayArtist,
                    AlbumOrSource = string.IsNullOrWhiteSpace(t.Reason)
                        ? (result.UsedOllamaAi ? "AI gợi ý" : "Theo gu của bạn")
                        : t.Reason,
                    DurationText = t.DurationText,
                    UrlOrQuery = t.YoutubeUrl,
                    SafeThumbnailUrl = t.SafeThumbnailUrl,
                    IsCurrentlyPlaying = !string.IsNullOrEmpty(_currentSourceUrl) &&
                        string.Equals(t.YoutubeUrl, _currentSourceUrl, StringComparison.OrdinalIgnoreCase),
                    IsFavorited = favSet.Contains(t.YoutubeUrl),
                    CanRemoveFromPlaylist = false
                });
            }

            _allHomeRows = rows;
            HomeFilterBox.Text = "";
            HomeListTitleText.Text = heading;
            HistoryCountText.Text = $"{rows.Count} bài hát";
            AiEngineBadgeText.Text = result.UsedOllamaAi ? $"Ollama • {result.ModelName}" : result.ModelName;
            AiSummaryText.Text = result.Summary;
            AiSummaryBanner.Visibility = Visibility.Visible;
            QueueAiTracksBtn.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (SaveVisibleAsPlaylistBtn != null)
                SaveVisibleAsPlaylistBtn.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (string.IsNullOrWhiteSpace(_lastBannerPlaylistName))
                _lastBannerPlaylistName = $"AI DJ Mix {DateTime.Now:dd/MM}";

            HistoryList.ItemsSource = _allHomeRows;
            HistoryEmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (rows.Count == 0)
                ShowNotification("AI chưa tìm được bài phù hợp. Hãy thử mô tả cụ thể hơn.", "warning");
        }

        private void QueueVisibleTracksBtn_Click(object sender, RoutedEventArgs e)
        {
            if (HistoryList.ItemsSource is not IEnumerable<DisplayTrackRow> rows) return;
            int added = 0;
            foreach (var row in rows)
            {
                if (!_queueItems.Any(q => string.Equals(q.YoutubeUrl, row.UrlOrQuery, StringComparison.OrdinalIgnoreCase)))
                {
                    _queueItems.Add(new TrackItem
                    {
                        Title = row.SongTitle,
                        ArtistName = row.ArtistName,
                        YoutubeUrl = row.UrlOrQuery,
                        ThumbnailUrl = row.SafeThumbnailUrl ?? ""
                    });
                    added++;
                }
            }
            if (added > 0)
                ShowNotification($"Đã đưa {added} bài vào Hàng chờ.", "info");
            else
                ShowNotification("Các bài hát này đã có sẵn trong Hàng chờ.", "info");
        }

        private void SaveVisibleAsPlaylistBtn_Click(object sender, RoutedEventArgs e)
        {
            if (HistoryList.ItemsSource is not IEnumerable<DisplayTrackRow> src) return;
            var rows = src.ToList();
            if (rows.Count == 0)
            {
                ShowNotification("Danh sách hiện đang trống.", "warning");
                return;
            }

            string defaultName = string.IsNullOrWhiteSpace(_lastBannerPlaylistName)
                ? $"Danh sách {DateTime.Now:dd/MM}"
                : _lastBannerPlaylistName;
            var dialog = new CreatePlaylistDialog(defaultName) { Owner = this };
            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.PlaylistName))
            {
                string finalName = dialog.PlaylistName.Trim();
                if (!DatabaseManager.PlaylistExists(finalName))
                    DatabaseManager.CreatePlaylist(finalName);

                var target = DatabaseManager.GetPlaylists()
                    .FirstOrDefault(p => string.Equals(p.Name, finalName, StringComparison.OrdinalIgnoreCase));
                if (target != null)
                {
                    int saved = 0;
                    foreach (var r in rows)
                    {
                        if (DatabaseManager.AddTrackToPlaylist(target.Id, $"{r.SongTitle}\n{r.ArtistName}", r.UrlOrQuery, r.SafeThumbnailUrl ?? ""))
                            saved++;
                    }
                    RefreshLibraryList();
                    ShowNotification($"Đã lưu {saved} bài vào Playlist '{target.Name}' trong Bộ sưu tập!", "info");
                }
            }
        }

        private async Task ImportYouTubePlaylistToTableAsync(PlaylistId plId)
        {
            _searchCts?.Cancel();
            _searchCts?.Dispose();
            _searchCts = new CancellationTokenSource();
            var token = _searchCts.Token;

            LoadAudioBtn.IsEnabled = false;
            if (_isFocusMode) SetFocusMode(false);
            SwitchStageTab("discover");
            HomeChipAll.Tag = null;
            HomeChipAiDj.Tag = null;
            MoodStudioSection.Visibility = Visibility.Collapsed;
            ClearHistoryBtn.Visibility = Visibility.Collapsed;
            AiSummaryBanner.Visibility = Visibility.Visible;
            AiEngineBadgeText.Text = "YouTube Playlist";
            AiSummaryText.Text = "Đang tải danh sách bài hát từ liên kết YouTube Playlist...";
            QueueAiTracksBtn.Visibility = Visibility.Collapsed;
            if (SaveVisibleAsPlaylistBtn != null) SaveVisibleAsPlaylistBtn.Visibility = Visibility.Collapsed;
            HomeListTitleText.Text = "Đang nhập YouTube Playlist...";
            HistoryCountText.Text = "";

            try
            {
                var plInfo = await _youtube.Playlists.GetAsync(plId, token);
                var videos = new List<PlaylistVideo>();
                await foreach (var v in _youtube.Playlists.GetVideosAsync(plId, token))
                {
                    videos.Add(v);
                    if (videos.Count >= 60) break;
                }
                if (token.IsCancellationRequested) return;

                var favSet = DatabaseManager.GetFavoriteUrlSet();
                var rows = new List<DisplayTrackRow>();
                int idx = 1;
                foreach (var v in videos)
                {
                    var meta = DatabaseManager.ParseMetadata(v.Title);
                    string song = string.IsNullOrWhiteSpace(meta.SongTitle) ? v.Title : meta.SongTitle;
                    string artist = meta.Artist != "Unknown Artist" ? meta.Artist : v.Author.ChannelTitle;
                    string thumb = v.Thumbnails
                        .Where(t => !t.Url.Contains(".webp", StringComparison.OrdinalIgnoreCase)
                                 && !t.Url.Contains("/vi_webp/", StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(t => t.Resolution.Area)
                        .FirstOrDefault()?.Url
                        ?? $"https://i.ytimg.com/vi/{v.Id}/hqdefault.jpg";

                    rows.Add(new DisplayTrackRow
                    {
                        Index = idx++,
                        SongTitle = song,
                        ArtistName = artist,
                        AlbumOrSource = v.Author.ChannelTitle,
                        DurationText = v.Duration.HasValue ? FormatTime(v.Duration.Value) : "",
                        UrlOrQuery = v.Url,
                        SafeThumbnailUrl = ArtworkLoader.NormalizeUrl(thumb),
                        IsCurrentlyPlaying = !string.IsNullOrEmpty(_currentSourceUrl) &&
                            string.Equals(v.Url, _currentSourceUrl, StringComparison.OrdinalIgnoreCase),
                        IsFavorited = favSet.Contains(v.Url),
                        CanRemoveFromPlaylist = false
                    });
                }

                _lastBannerPlaylistName = plInfo.Title;
                _allHomeRows = rows;
                HomeFilterBox.Text = "";
                HomeListTitleText.Text = $"YouTube Playlist: {plInfo.Title}";
                HistoryCountText.Text = $"{rows.Count} bài hát";
                AiSummaryText.Text = $"{plInfo.Title} • Kênh: {plInfo.Author?.ChannelTitle ?? "YouTube"} — Bấm 'Lưu Playlist' để lưu vĩnh viễn vào Bộ sưu tập hoặc 'Đưa vào hàng chờ' để nghe ngay.";
                QueueAiTracksBtn.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (SaveVisibleAsPlaylistBtn != null)
                    SaveVisibleAsPlaylistBtn.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

                HistoryList.ItemsSource = _allHomeRows;
                HistoryEmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                ShowNotification($"Đã tải {rows.Count} bài từ YouTube Playlist '{plInfo.Title}'!", "info");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                AiSummaryBanner.Visibility = Visibility.Collapsed;
                LoadHistory();
                ShowNotification($"Không thể tải YouTube Playlist: {FormatFriendlyError(ex)}", "error");
            }
            finally
            {
                if (!token.IsCancellationRequested)
                    LoadAudioBtn.IsEnabled = true;
            }
        }

        private void RecordSkipIfEarly()
        {
            if (string.IsNullOrWhiteSpace(_currentSourceUrl) || _hasRecordedCompleteSignal) return;
            try
            {
                double total = TotalDuration.TotalSeconds;
                double pos = CurrentPosition.TotalSeconds;
                if (total > 45 && pos >= 2 && pos < 20)
                {
                    string sTitle = _currentSongTitle;
                    string sArtist = _currentArtistName;
                    string sUrl = _currentSourceUrl;
                    int uid = _currentTrackSessionUid;
                    _hasRecordedCompleteSignal = true;
                    _ = Task.Run(() => DatabaseManager.RecordTasteSignal(sTitle, sArtist, sUrl, "skip", uid));
                }
            }
            catch { }
        }

        private async Task SearchTracksToTableAsync(string query)
        {
            _searchCts?.Cancel();
            _searchCts?.Dispose();
            _searchCts = new CancellationTokenSource();
            var token = _searchCts.Token;

            DatabaseManager.AddSearchHistory(query, isAiMode: false);
            LoadAudioBtn.IsEnabled = false;
            if (_isFocusMode) SetFocusMode(false);
            SwitchStageTab("discover");
            HomeChipAll.Tag = null;
            HomeChipAiDj.Tag = null;
            AiSummaryBanner.Visibility = Visibility.Collapsed;
            MoodStudioSection.Visibility = Visibility.Collapsed;
            ClearHistoryBtn.Visibility = Visibility.Collapsed;
            HomeListTitleText.Text = $"Đang tìm kiếm \"{query}\"...";
            HistoryCountText.Text = "";

            try
            {
                var videos = new List<YoutubeExplode.Search.VideoSearchResult>();
                await foreach (var v in _youtube.Search.GetVideosAsync(query, token))
                {
                    videos.Add(v);
                    if (videos.Count >= 15) break;
                }
                if (token.IsCancellationRequested) return;

                var favSet = DatabaseManager.GetFavoriteUrlSet();
                var rows = new List<DisplayTrackRow>();
                int idx = 1;
                foreach (var v in videos)
                {
                    if (v.Duration.HasValue && v.Duration.Value.TotalHours >= 2) continue;

                    var meta = DatabaseManager.ParseMetadata(v.Title);
                    string song = string.IsNullOrWhiteSpace(meta.SongTitle) ? v.Title : meta.SongTitle;
                    string artist = meta.Artist != "Unknown Artist" ? meta.Artist : v.Author.ChannelTitle;

                    var thumb = v.Thumbnails
                        .Where(t => !t.Url.Contains(".webp", StringComparison.OrdinalIgnoreCase)
                                 && !t.Url.Contains("/vi_webp/", StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(t => t.Resolution.Area)
                        .FirstOrDefault()?.Url
                        ?? $"https://i.ytimg.com/vi/{v.Id}/hqdefault.jpg";

                    rows.Add(new DisplayTrackRow
                    {
                        Index = idx++,
                        SongTitle = song,
                        ArtistName = artist,
                        AlbumOrSource = v.Author.ChannelTitle,
                        DurationText = v.Duration.HasValue ? FormatTime(v.Duration.Value) : "",
                        UrlOrQuery = v.Url,
                        SafeThumbnailUrl = ArtworkLoader.NormalizeUrl(thumb),
                        IsCurrentlyPlaying = !string.IsNullOrEmpty(_currentSourceUrl) &&
                            string.Equals(v.Url, _currentSourceUrl, StringComparison.OrdinalIgnoreCase),
                        IsFavorited = favSet.Contains(v.Url),
                        CanRemoveFromPlaylist = false
                    });
                }

                _allHomeRows = rows;
                HomeFilterBox.Text = "";
                HomeListTitleText.Text = $"Kết quả tìm kiếm cho \"{query}\"";
                HistoryCountText.Text = $"{rows.Count} bài hát";
                HistoryList.ItemsSource = _allHomeRows;
                HistoryEmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

                if (rows.Count == 0)
                    ShowNotification($"Không tìm thấy bài hát phù hợp cho '{query}'.", "warning");
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                HomeListTitleText.Text = "Nghe gần đây";
                LoadHistory();
                ShowNotification($"Lỗi tìm kiếm: {FormatFriendlyError(ex)}", "error");
            }
            finally
            {
                if (!token.IsCancellationRequested)
                    LoadAudioBtn.IsEnabled = true;
            }
        }

        // =====================================================================
        // INLINE FILTER BOXES (HOME / PLAYLIST / LOCAL VAULT)
        // =====================================================================
        private void HomeFilterBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string q = HomeFilterBox.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(q))
            {
                HistoryList.ItemsSource = _allHomeRows;
                return;
            }
            HistoryList.ItemsSource = _allHomeRows
                .Where(r => r.SongTitle.Contains(q, StringComparison.OrdinalIgnoreCase)
                         || r.ArtistName.Contains(q, StringComparison.OrdinalIgnoreCase)
                         || r.AlbumOrSource.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        private void PlaylistFilterBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyPlaylistFilterAndSort();

        private void CyclePlaylistSort_Click(object sender, RoutedEventArgs e)
        {
            _playlistSortMode = (_playlistSortMode + 1) % 3;
            if (PlaylistSortBtn != null)
            {
                PlaylistSortBtn.Content = _playlistSortMode switch
                {
                    1 => "Sắp xếp: Tên A–Z",
                    2 => "Sắp xếp: Nghệ sĩ A–Z",
                    _ => "Sắp xếp: Mặc định"
                };
            }
            ApplyPlaylistFilterAndSort();
        }

        private void ApplyPlaylistFilterAndSort()
        {
            string q = PlaylistFilterBox?.Text?.Trim() ?? "";
            IEnumerable<DisplayTrackRow> seq = _activePlaylistRows;
            if (!string.IsNullOrEmpty(q))
            {
                seq = seq.Where(r => r.SongTitle.Contains(q, StringComparison.OrdinalIgnoreCase)
                                  || r.ArtistName.Contains(q, StringComparison.OrdinalIgnoreCase));
            }
            seq = _playlistSortMode switch
            {
                1 => seq.OrderBy(r => r.SongTitle, StringComparer.OrdinalIgnoreCase),
                2 => seq.OrderBy(r => r.ArtistName, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.SongTitle, StringComparer.OrdinalIgnoreCase),
                _ => seq
            };
            PlaylistTracksList.ItemsSource = seq.ToList();
        }

        private void LocalFilterBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string q = LocalFilterBox.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(q))
            {
                LocalTracksList.ItemsSource = _allLocalVaultRows;
                return;
            }
            LocalTracksList.ItemsSource = _allLocalVaultRows
                .Where(r => r.SongTitle.Contains(q, StringComparison.OrdinalIgnoreCase)
                         || r.ArtistName.Contains(q, StringComparison.OrdinalIgnoreCase)
                         || r.AlbumOrSource.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        // =====================================================================
        // METADATA, ARTWORK, DYNAMIC AMBIENT GLOW & USER ACCOUNT UI
        // =====================================================================
        private void UpdateTrackActionStates()
        {
            bool hasTrack = !string.IsNullOrEmpty(_currentSourceUrl);
            bool isYoutube = !string.IsNullOrEmpty(_currentYoutubeUrl);

            if (HeroAddPlaylistBtn != null) HeroAddPlaylistBtn.IsEnabled = hasTrack;
            if (HeroDownloadBtn != null) HeroDownloadBtn.IsEnabled = isYoutube;
            UpdateFavoriteButtonState();
        }

        private void ResetNowPlayingMetadata()
        {
            _currentSongTitle = "Chưa có bài hát đang phát";
            _currentArtistName = "Sound Studio";

            CurrentFileText.Text = _currentSongTitle;
            CurrentArtistText.Text = _currentArtistName;
            YoutubeStatusText.Text = "SẴN SÀNG PHÁT";
            NowPlayingImageBrush.ImageSource = null;
            ApplyAmbientPalette(AmbientPalette.Default);
        }

        private void SetNowPlayingMetadata(string rawTitle, string? artistOverride = null)
        {
            var meta = DatabaseManager.ParseMetadata(rawTitle);
            string song = string.IsNullOrWhiteSpace(meta.SongTitle) ? rawTitle : meta.SongTitle;
            string artist = !string.IsNullOrWhiteSpace(artistOverride)
                ? artistOverride
                : (meta.Artist == "Unknown Artist" ? "Sound Studio" : meta.Artist);

            _currentSongTitle = song;
            _currentArtistName = artist;

            CurrentFileText.Text = song;
            CurrentArtistText.Text = artist;
        }

        private void SetNowPlayingArtwork(string? thumbUrl)
        {
            NowPlayingImageBrush.ImageSource = null;

            string? normalized = ArtworkLoader.NormalizeUrl(thumbUrl);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                ApplyAmbientPalette(AmbientPalette.Default);
                return;
            }

            _ = LoadNowPlayingArtworkAsync(normalized);
        }

        private async Task LoadNowPlayingArtworkAsync(string url)
        {
            var bmp = await ArtworkLoader.LoadAsync(url, decodePixelWidth: 420);
            if (bmp == null) return;

            var palette = await Task.Run(() => AmbientColorExtractor.Extract(bmp));

            await Dispatcher.InvokeAsync(() =>
            {
                if (string.Equals(ArtworkLoader.NormalizeUrl(_currentThumbnailUrl), url, StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrEmpty(_currentThumbnailUrl))
                {
                    NowPlayingImageBrush.ImageSource = bmp;
                    ApplyAmbientPalette(palette);
                }
            });
        }

        public void UpdateUserUI()
        {
            if (App.CurrentUser != null)
            {
                AuthPanel.Visibility = Visibility.Collapsed;
                UserProfilePanel.Visibility = Visibility.Visible;
                UserNameText.Text = App.CurrentUser.DisplayName;
                UserAvatarInitial.Text = string.IsNullOrWhiteSpace(App.CurrentUser.DisplayName)
                    ? "U"
                    : App.CurrentUser.DisplayName.Trim().Substring(0, 1).ToUpperInvariant();

                bool isAdmin = App.CurrentUser.IsAdmin;
                bool isManager = App.CurrentUser.IsManager;
                bool canManage = App.CurrentUser.CanAccessManagement;

                AdminPanelBtn.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
                AdminRoleBadge.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;

                if (isAdmin)
                {
                    AdminPanelBtn.Content = "Quản trị";
                    AdminPanelBtn.ToolTip = "Quản trị hệ thống (Email OTP, Phân quyền & Quản lý toàn bộ — Admin)";
                    AdminRoleBadgeText.Text = "ADMIN";
                    AdminRoleBadge.Background = (Brush)Application.Current.FindResource("BrandAccentSubtleBrush");
                    AdminRoleBadgeText.Foreground = (Brush)Application.Current.FindResource("BrandAccentHoverBrush");
                }
                else if (isManager)
                {
                    AdminPanelBtn.Content = "Quản lý";
                    AdminPanelBtn.ToolTip = "Quản lý ứng dụng (Playlist, Bộ nhớ đệm & Tài khoản người dùng — Manager)";
                    AdminRoleBadgeText.Text = "MANAGER";
                    AdminRoleBadge.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E10B981"));
                    AdminRoleBadgeText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34D399"));
                }
            }
            else
            {
                AuthPanel.Visibility = Visibility.Visible;
                UserProfilePanel.Visibility = Visibility.Collapsed;
                AdminPanelBtn.Visibility = Visibility.Collapsed;
                AdminRoleBadge.Visibility = Visibility.Collapsed;
            }

            int newSessionUid = App.CurrentUser?.Id ?? 0;
            if (_currentSessionUserId != -1 && _currentSessionUserId != newSessionUid)
            {
                PersistQueueForUser(_currentSessionUserId);
                _searchCts?.Cancel();
                _previousTracks.Clear();
                _currentSessionUserId = newSessionUid;
                RestoreSavedQueueForCurrentUser();
            }
            else
            {
                _currentSessionUserId = newSessionUid;
            }

            _confirmingClearHistory = false;
            _confirmingDeletePlaylistId = null;
            UpdateHomeGreeting();

            _activeLibraryItem = null;
            LibraryList.SelectedItem = null;
            SwitchStageTab("discover");

            HomeListTitleText.Text = "Nghe gần đây";
            HomeChipAll.Tag = "active";
            HomeChipAiDj.Tag = null;
            AiSummaryBanner.Visibility = Visibility.Collapsed;

            UpdateFavoriteButtonState();
            RebuildEqPresetChips();
            RefreshLibraryList();
            RefreshLocalVault();
            LoadHistory();
            if (!_isPlaying && string.IsNullOrEmpty(_soundFilePath))
                RestoreLastTrackSession();
        }

        private void SaveCurrentTrackSessionSnapshot()
        {
            if (string.IsNullOrWhiteSpace(_currentSourceUrl) || _currentSongTitle == "Chưa có bài hát đang phát")
                return;
            double pos = CurrentPosition.TotalSeconds;
            DatabaseManager.SaveLastTrackForUser(
                _currentSourceUrl,
                _currentSongTitle,
                _currentArtistName,
                _currentThumbnailUrl ?? "",
                pos,
                _currentSessionUserId >= 0 ? _currentSessionUserId : (App.CurrentUser?.Id ?? 0));
        }

        private void RestoreLastTrackSession()
        {
            try
            {
                var last = DatabaseManager.LoadLastTrackForUser();
                if (last == null || string.IsNullOrWhiteSpace(last.Value.Url)) return;

                // Nếu là tệp cục bộ đã bị xóa khỏi ổ đĩa -> bỏ qua
                bool isHttp = TryGetHttpUri(last.Value.Url, out _);
                if (!isHttp && !File.Exists(last.Value.Url)) return;

                _currentSourceUrl = last.Value.Url;
                _currentYoutubeUrl = isHttp && Uri.TryCreate(last.Value.Url, UriKind.Absolute, out var u) && IsYouTubeUrl(u)
                    ? last.Value.Url
                    : null;
                _currentThumbnailUrl = last.Value.ThumbUrl;
                _pendingResumePositionSeconds = last.Value.PositionSeconds;
                _soundFilePath = null; // Sẽ mở luồng tươi khi bấm Play / Space

                SetNowPlayingMetadata(last.Value.Title, last.Value.Artist);
                SetNowPlayingArtwork(last.Value.ThumbUrl);
                YoutubeStatusText.Text = _pendingResumePositionSeconds > 3
                    ? $"TIẾP TỤC {FormatTime(TimeSpan.FromSeconds(_pendingResumePositionSeconds))}"
                    : "SẴN SÀNG TIẾP TỤC";
                CurrentTimeText.Text = FormatTime(TimeSpan.FromSeconds(_pendingResumePositionSeconds));
                UpdateTrackActionStates();
                RefreshActiveTrackHighlights();
                UpdateTrayPlaybackStatus();
            }
            catch { }
        }

        private void OpenProfile_Click(object sender, RoutedEventArgs e)
        {
            if (App.CurrentUser == null)
            {
                ShowNotification("Hãy đăng nhập để xem hồ sơ tài khoản của bạn.", "info");
                return;
            }

            var profileWin = new AccountProfileWindow { Owner = this };
            profileWin.ShowDialog();
            UpdateUserUI();
            if (profileWin.ProfileUpdated)
            {
                RebuildEqPresetChips();
                RefreshLibraryList();
                RefreshLocalVault();
            }
        }

        private void AdminPanelBtn_Click(object sender, RoutedEventArgs e)
        {
            if (App.CurrentUser?.CanAccessManagement != true)
            {
                ShowNotification("Chỉ tài khoản Quản trị viên (Admin) hoặc Quản lý (Manager) mới có quyền truy cập mục này.", "warning");
                return;
            }

            var panel = new AdminPanelWindow { Owner = this };
            panel.ShowDialog();
            RefreshLibraryList();
            LoadHistory();
        }

        private void Logout_Click(object sender, RoutedEventArgs e)
        {
            PersistQueueForUser(App.CurrentUser?.Id ?? 0);
            SaveCurrentTrackSessionSnapshot();
            App.CurrentUser = null;
            DatabaseManager.ClearRememberedUser();
            _previousTracks.Clear();
            UpdateUserUI();
            ShowNotification("Đã đăng xuất — thư viện, hàng chờ và lịch sử đã chuyển về chế độ Khách.", "info");
        }

        // =====================================================================
        // WINDOW CHROME & NAVIGATION HELPERS
        // =====================================================================
        private void MinimizeWindow_Click(object sender, RoutedEventArgs e) => OpenFloatingMiniPlayer();

        private void MaximizeWindow_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }

        private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

        private void HomeNavBtn_Click(object sender, RoutedEventArgs e)
        {
            _searchCts?.Cancel();
            if (_isFocusMode) SetFocusMode(false);
            SwitchStageTab("discover");
            HomeChipAll.Tag = "active";
            HomeChipAiDj.Tag = null;
            AiSummaryBanner.Visibility = Visibility.Collapsed;
            MoodStudioSection.Visibility = Visibility.Visible;
            HomeListTitleText.Text = "Nghe gần đây";
            LoadHistory();
        }

        private void LibraryFilter_Click(object sender, RoutedEventArgs e)
        {
            FilterAllBtn.Tag = null;
            FilterPlaylistBtn.Tag = null;
            FilterFavBtn.Tag = null;

            if (ReferenceEquals(sender, FilterPlaylistBtn))
            {
                _libraryFilter = "playlist";
                FilterPlaylistBtn.Tag = "active";
            }
            else if (ReferenceEquals(sender, FilterFavBtn))
            {
                _libraryFilter = "favorites";
                FilterFavBtn.Tag = "active";
            }
            else
            {
                _libraryFilter = "all";
                FilterAllBtn.Tag = "active";
            }

            RefreshLibraryList();
        }

        private void YoutubeUrlTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (ClearSearchBtn != null)
            {
                ClearSearchBtn.Visibility = string.IsNullOrEmpty(YoutubeUrlTextBox.Text)
                    ? Visibility.Collapsed
                    : Visibility.Visible;
            }
            if (!string.IsNullOrEmpty(YoutubeUrlTextBox.Text) && SearchHistoryPopup != null)
                SearchHistoryPopup.IsOpen = false;
        }

        private void YoutubeUrlTextBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e) => ShowSearchHistoryIfEmpty();

        private void YoutubeUrlTextBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (YoutubeUrlTextBox.IsKeyboardFocusWithin)
                ShowSearchHistoryIfEmpty();
        }

        private void ShowSearchHistoryIfEmpty()
        {
            if (SearchHistoryPopup == null || SearchHistoryList == null) return;
            if (!string.IsNullOrWhiteSpace(YoutubeUrlTextBox.Text))
            {
                SearchHistoryPopup.IsOpen = false;
                return;
            }

            var recent = DatabaseManager.GetSearchHistory();
            if (recent.Count == 0)
            {
                SearchHistoryPopup.IsOpen = false;
                return;
            }

            SearchHistoryList.ItemsSource = recent;
            SearchHistoryPopup.IsOpen = true;
        }

        private void SearchHistoryItem_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not SearchHistoryItem item) return;
            SearchHistoryPopup.IsOpen = false;
            YoutubeUrlTextBox.Text = item.Query;
            if (item.IsAiMode != _isAiSearchMode)
            {
                _isAiSearchMode = item.IsAiMode;
                AiSearchToggleBtn.Tag = _isAiSearchMode ? "active" : "off";
                LoadAudioBtn.Content = _isAiSearchMode ? "Tìm AI" : "Tìm";
            }
            LoadYoutubeButton_Click(this, new RoutedEventArgs());
        }

        private void RemoveSearchHistoryItem_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is not SearchHistoryItem item) return;
            DatabaseManager.RemoveSearchHistory(item.Id);
            var remaining = DatabaseManager.GetSearchHistory();
            SearchHistoryList.ItemsSource = remaining;
            if (remaining.Count == 0) SearchHistoryPopup.IsOpen = false;
        }

        private void ClearSearchHistory_Click(object sender, RoutedEventArgs e)
        {
            DatabaseManager.ClearSearchHistory();
            SearchHistoryPopup.IsOpen = false;
            ShowNotification("Đã xóa lịch sử tìm kiếm gần đây.", "info");
        }

        private void ClearSearchBtn_Click(object sender, RoutedEventArgs e)
        {
            YoutubeUrlTextBox.Text = "";
            YoutubeUrlTextBox.Focus();
            ShowSearchHistoryIfEmpty();
        }

        private void YoutubeUrlTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                LoadYoutubeButton_Click(sender, new RoutedEventArgs());
            }
        }

        // =====================================================================
        // ZERO-FREEZE BACKGROUND AUDIO ENGINE (WASAPI + 10-BAND DSP + FFT)
        // =====================================================================
        private async Task<bool> OpenAndPlayAudioAsync(
            string url,
            long requestId,
            CancellationToken token,
            TimeSpan? seekToPosition = null,
            bool showError = true)
        {
            MediaFoundationReader? reader = null;
            try
            {
                // Khởi tạo và đệm MediaFoundationReader ở background thread — KHÔNG làm đơ giao diện!
                reader = await Task.Run(() => new MediaFoundationReader(url), token);
                if (token.IsCancellationRequested || (requestId > 0 && !IsCurrentPlayRequest(requestId, token)))
                {
                    reader.Dispose();
                    return false;
                }

                if (seekToPosition.HasValue && reader.CanSeek && seekToPosition.Value > TimeSpan.Zero && seekToPosition.Value < reader.TotalTime)
                    reader.CurrentTime = seekToPosition.Value;

                bool started = false;
                await Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested || (requestId > 0 && !IsCurrentPlayRequest(requestId, token)))
                    {
                        reader.Dispose();
                        return;
                    }

                    started = AttachAndStartReaderOnUiThread(reader, showError);
                    if (!started)
                        reader.Dispose();
                });

                return started;
            }
            catch (OperationCanceledException)
            {
                reader?.Dispose();
                return false;
            }
            catch (Exception ex)
            {
                reader?.Dispose();
                await Dispatcher.InvokeAsync(() =>
                {
                    if (requestId > 0 && !IsCurrentPlayRequest(requestId, token)) return;
                    if (showError)
                        ShowNotification($"Không thể phát nguồn âm thanh: {FormatFriendlyError(ex)}", "error");
                    _isPlaying = false;
                    PlayPauseBtn.Tag = "paused";
                    YoutubeStatusText.Text = "LỖI PHÁT NHẠC";
                    _seekTimer.Stop();
                    NotifyPlaybackStateChanged();
                });
                return false;
            }
        }

        private bool AttachAndStartReaderOnUiThread(MediaFoundationReader readyReader, bool showError)
        {
            try
            {
                StopAudio();
                _isManualStop = false;
                _mfReader = readyReader;
                _varispeedProvider = new VarispeedSampleProvider(_mfReader.ToSampleProvider(), _playbackSpeed);

                _dspPipeline = new AudioDspPipeline(
                    _varispeedProvider,
                    _eqGainsDb,
                    _eqEnabled,
                    _isAppMuted ? 0f : _appVolume,
                    _preAmpDb,
                    _stereoWidth,
                    _balance,
                    _loudnessNormEnabled,
                    _reverbMix,
                    _crossfeedEnabled);

                // Ưu tiên phát qua WasapiPlayer (zero-copy + MMCSS) đúng thiết bị loa/tai nghe đã chọn; tự fallback WaveOut nếu cần
                IWavePlayer? player = null;
                MMDevice? wasapiDev = null;
                try
                {
                    wasapiDev = _audioService?.ResolvePlaybackDevice();
                    if (wasapiDev != null)
                    {
                        var wasapi = new WasapiPlayerBuilder()
                            .WithDevice(wasapiDev)
                            .WithSharedMode()
                            .WithLatency(80)
                            .WithEventSync()
                            .Build();
                        wasapi.Init(_dspPipeline);
                        player = wasapi;
                        _activeWasapiDevice = wasapiDev;
                    }
                }
                catch
                {
                    wasapiDev?.Dispose();
                    player?.Dispose();
                    player = null;
                    _activeWasapiDevice = null;
                }

                if (player == null)
                {
                    var fallback = new WaveOut();
                    fallback.Init(_dspPipeline);
                    player = fallback;
                }

                _waveOut = player;
                _waveOut.PlaybackStopped += WaveOut_PlaybackStopped;
                _waveOut.Play();

                _isPlaying = true;
                PlayPauseBtn.Tag = "playing";
                YoutubeStatusText.Text = "ĐANG PHÁT";

                TimeSpan total = _mfReader.TotalTime;
                TimeSpan current = _mfReader.CurrentTime;
                SeekSlider.Maximum = Math.Max(1, total.TotalSeconds);
                SeekSlider.Value = Math.Min(current.TotalSeconds, SeekSlider.Maximum);
                SeekSlider.IsEnabled = total.TotalSeconds > 0;
                CurrentTimeText.Text = FormatTime(current);
                TotalTimeText.Text = FormatTime(total);

                UpdateSignalPathDisplay();
                _seekTimer.Start();
                NotifyPlaybackStateChanged();
                PlaybackPositionChanged?.Invoke(current, total);
                return true;
            }
            catch (Exception ex)
            {
                if (showError)
                    ShowNotification($"Không thể khởi tạo thiết bị phát: {ex.Message}", "error");
                _isPlaying = false;
                PlayPauseBtn.Tag = "paused";
                YoutubeStatusText.Text = "LỖI PHÁT NHẠC";
                _seekTimer.Stop();
                NotifyPlaybackStateChanged();
                return false;
            }
        }

        private void WaveOut_PlaybackStopped(object? s, StoppedEventArgs e)
        {
            if (s != _waveOut) return;
            if (_isManualStop) return;

            if (e.Exception != null)
            {
                SafeUiAsync(() =>
                {
                    ShowNotification($"Lỗi phát nhạc: {FormatFriendlyError(e.Exception)}", "error");
                    _isPlaying = false;
                    PlayPauseBtn.Tag = "paused";
                    YoutubeStatusText.Text = "LỖI PHÁT ÂM THANH";
                    _seekTimer.Stop();
                    NotifyPlaybackStateChanged();
                });
                return;
            }

            bool isPremature = false;
            TimeSpan droppedAt = TimeSpan.Zero;
            try
            {
                if (_mfReader != null && _mfReader.TotalTime.TotalSeconds > 0 &&
                    _mfReader.CurrentTime.TotalSeconds < _mfReader.TotalTime.TotalSeconds - 5)
                {
                    isPremature = true;
                    droppedAt = _mfReader.CurrentTime;
                }
            }
            catch { }

            if (isPremature)
            {
                SafeUiAsync(() =>
                {
                    // Tự động hồi phục luồng YouTube bị hết hạn / chập chờn giữa bài (tối đa 2 lần) mà không mất vị trí đang nghe!
                    if (!string.IsNullOrWhiteSpace(_currentYoutubeUrl) && _autoHealAttempts < 2)
                    {
                        _autoHealAttempts++;
                        string ytUrl = _currentYoutubeUrl;
                        string sTitle = _currentSongTitle;
                        string sArtist = _currentArtistName;
                        string sThumb = _currentThumbnailUrl ?? "";
                        ShowNotification($"Luồng mạng chập chờn — đang tự động kết nối lại tại {FormatTime(droppedAt)}...", "info");
                        _ = AutoHealDroppedYoutubeStreamAsync(ytUrl, sTitle, sArtist, sThumb, droppedAt);
                        return;
                    }

                    ShowNotification("Luồng nhạc bị gián đoạn do kết nối mạng không ổn định.", "warning");
                    _isPlaying = false;
                    PlayPauseBtn.Tag = "paused";
                    YoutubeStatusText.Text = "TẠM DỪNG (MẤT KẾT NỐI)";
                    _seekTimer.Stop();
                    NotifyPlaybackStateChanged();
                });
                return;
            }

            SafeUiAsync(() =>
            {
                if (_isManualStop) return;
                if (!_hasRecordedCompleteSignal && !string.IsNullOrWhiteSpace(_currentSourceUrl))
                {
                    _hasRecordedCompleteSignal = true;
                    string sTitle = _currentSongTitle;
                    string sArtist = _currentArtistName;
                    string sUrl = _currentSourceUrl;
                    int uid = _currentTrackSessionUid;
                    _ = Task.Run(() => DatabaseManager.RecordTasteSignal(sTitle, sArtist, sUrl, "complete", uid));
                }

                // Kiểm tra Hẹn giờ tắt sau khi hết bài hiện tại
                if (_sleepAfterCurrentTrack)
                {
                    _sleepAfterCurrentTrack = false;
                    SleepTimerBtn.Tag = null;
                    SleepTimerCountdownText.Visibility = Visibility.Collapsed;
                    SleepTimerLabStatusText.Text = "Đã tự động dừng sau khi phát xong bài hát.";
                    _isPlaying = false;
                    PlayPauseBtn.Tag = "paused";
                    YoutubeStatusText.Text = "ĐÃ PHÁT XONG";
                    _seekTimer.Stop();
                    NotifyPlaybackStateChanged();
                    ShowNotification("Hẹn giờ: Đã dừng nhạc sau khi phát xong bài hát.", "info");
                    return;
                }

                // Chế độ Lặp 1 bài
                if (_repeatMode == RepeatMode.One && _mfReader != null)
                {
                    try
                    {
                        _mfReader.Position = 0;
                        _waveOut?.Play();
                        _isPlaying = true;
                        PlayPauseBtn.Tag = "playing";
                        _seekTimer.Start();
                        NotifyPlaybackStateChanged();
                        return;
                    }
                    catch { }
                }

                // Chế độ Lặp toàn hàng chờ: đẩy bài vừa nghe xuống cuối hàng chờ
                if (_repeatMode == RepeatMode.All && !string.IsNullOrWhiteSpace(_currentSourceUrl))
                {
                    if (_queueItems.Count == 0 && _mfReader != null)
                    {
                        try
                        {
                            _mfReader.Position = 0;
                            _waveOut?.Play();
                            _isPlaying = true;
                            PlayPauseBtn.Tag = "playing";
                            _seekTimer.Start();
                            NotifyPlaybackStateChanged();
                            return;
                        }
                        catch { }
                    }
                    else
                    {
                        _queueItems.Add(new TrackItem
                        {
                            Title = _currentSongTitle,
                            ArtistName = _currentArtistName,
                            YoutubeUrl = _currentSourceUrl,
                            ThumbnailUrl = _currentThumbnailUrl ?? ""
                        });
                    }
                }

                if (_queueItems.Count > 0)
                {
                    PushCurrentToPreviousStack();
                    var nextTrack = _queueItems[0];
                    _queueItems.RemoveAt(0);
                    _ = PlayTrackAsync(nextTrack.YoutubeUrl, nextTrack.Title, nextTrack.ArtistName, nextTrack.ThumbnailUrl);
                }
                else
                {
                    _isPlaying = false;
                    PlayPauseBtn.Tag = "paused";
                    YoutubeStatusText.Text = "ĐÃ PHÁT XONG";
                    _seekTimer.Stop();
                    if (_mfReader != null)
                    {
                        SeekSlider.Value = SeekSlider.Maximum;
                        CurrentTimeText.Text = TotalTimeText.Text;
                    }
                    NotifyPlaybackStateChanged();
                }
            });
        }

        private void StopAudio()
        {
            _pauseFadeCts?.Cancel();
            _isManualStop = true;
            _seekTimer.Stop();

            if (_waveOut != null)
            {
                try { _waveOut.Stop(); } catch { }
                _waveOut.Dispose();
                _waveOut = null;
            }
            if (_activeWasapiDevice != null)
            {
                try { _activeWasapiDevice.Dispose(); } catch { }
                _activeWasapiDevice = null;
            }
            if (_mfReader != null)
            {
                try { _mfReader.Dispose(); } catch { }
                _mfReader = null;
            }
            _varispeedProvider = null;
            _dspPipeline = null;

            if (SeekSlider != null)
            {
                _isUpdatingSeekFromTimer = true;
                SeekSlider.Value = 0;
                SeekSlider.IsEnabled = false;
                _isUpdatingSeekFromTimer = false;
            }
            if (CurrentTimeText != null) CurrentTimeText.Text = "0:00";
            if (TotalTimeText != null) TotalTimeText.Text = "0:00";
        }

        private void SeekTimer_Tick(object? sender, EventArgs e)
        {
            TickSleepTimer();
            if (_mfReader == null || _waveOut == null || !_isPlaying) return;

            try
            {
                TimeSpan current = _mfReader.CurrentTime;
                TimeSpan total = _mfReader.TotalTime;

                if (total.TotalSeconds > 0)
                {
                    if (!_isDraggingSeek)
                    {
                        _isUpdatingSeekFromTimer = true;
                        SeekSlider.Maximum = total.TotalSeconds;
                        SeekSlider.Value = Math.Min(current.TotalSeconds, total.TotalSeconds);
                        SeekSlider.IsEnabled = true;
                        CurrentTimeText.Text = FormatTime(current);
                        TotalTimeText.Text = FormatTime(total);
                        _isUpdatingSeekFromTimer = false;
                    }
                    else
                    {
                        TotalTimeText.Text = FormatTime(total);
                    }

                    UpdateActiveLyricLine(current);
                    PlaybackPositionChanged?.Invoke(current, total);
                    if (AppTaskbarInfo != null)
                        AppTaskbarInfo.ProgressValue = Math.Clamp(current.TotalSeconds / total.TotalSeconds, 0.0, 1.0);

                    // Thực thi Lặp đoạn A-B êm ái (Anti-Click)
                    if (_abLoopStart.HasValue && _abLoopEnd.HasValue && current >= _abLoopEnd.Value)
                    {
                        CommitSeek(_abLoopStart.Value.TotalSeconds);
                        return;
                    }

                    // Tự động đệm trước luồng YouTube bài kế tiếp khi còn < 25s hoặc đã phát > 60% (chuyển bài gần như tức thì!)
                    if (total.TotalSeconds > 20 && (current.TotalSeconds >= total.TotalSeconds * 0.60 || total.TotalSeconds - current.TotalSeconds <= 25))
                    {
                        TryPrefetchNextQueuedTrack();
                    }

                    // Lưu mốc phát định kỳ mỗi ~10 giây để khôi phục ngay sau khi tắt mở lại app
                    if (++_seekTickSaveCounter >= 50)
                    {
                        _seekTickSaveCounter = 0;
                        SaveCurrentTrackSessionSnapshot();
                    }

                    if (!_hasRecordedCompleteSignal && total.TotalSeconds > 30 && current.TotalSeconds >= total.TotalSeconds * 0.60
                        && !string.IsNullOrWhiteSpace(_currentSourceUrl))
                    {
                        _hasRecordedCompleteSignal = true;
                        string sTitle = _currentSongTitle;
                        string sArtist = _currentArtistName;
                        string sUrl = _currentSourceUrl;
                        int uid = _currentTrackSessionUid;
                        _ = Task.Run(() => DatabaseManager.RecordTasteSignal(sTitle, sArtist, sUrl, "complete", uid));
                    }
                }
            }
            catch
            {
                _isUpdatingSeekFromTimer = false;
            }
        }

        private static bool IsClickOnThumb(object? originalSource)
        {
            var cur = originalSource as DependencyObject;
            while (cur != null)
            {
                if (cur is Thumb) return true;
                cur = cur is Visual || cur is System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(cur)
                    : null;
            }
            return false;
        }

        private void SeekSlider_DragStarted(object sender, DragStartedEventArgs e) => _isDraggingSeek = true;

        private void SeekSlider_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            CommitSeek(SeekSlider.Value);
            _isDraggingSeek = false;
        }

        private void SeekSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (IsClickOnThumb(e.OriginalSource)) return;
            Dispatcher.InvokeAsync(() =>
            {
                if (!_isDraggingSeek) CommitSeek(SeekSlider.Value);
            }, DispatcherPriority.Input);
        }

        private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingSeekFromTimer) return;
            if (_isDraggingSeek && CurrentTimeText != null)
                CurrentTimeText.Text = FormatTime(TimeSpan.FromSeconds(e.NewValue));
        }

        private void SeekSlider_MouseMove(object sender, MouseEventArgs e)
        {
            if (SeekSlider == null || !SeekSlider.IsEnabled || SeekSlider.ActualWidth <= 4 || SeekSlider.Maximum <= 1)
            {
                if (SeekHoverBubble != null) SeekHoverBubble.Visibility = Visibility.Collapsed;
                return;
            }

            Point pos = e.GetPosition(SeekSlider);
            double ratio = Math.Clamp(pos.X / SeekSlider.ActualWidth, 0.0, 1.0);
            double previewSec = ratio * SeekSlider.Maximum;
            SeekHoverTimeText.Text = FormatTime(TimeSpan.FromSeconds(previewSec));
            SeekHoverBubble.Visibility = Visibility.Visible;

            double bubbleW = SeekHoverBubble.ActualWidth > 10 ? SeekHoverBubble.ActualWidth : 44;
            double clampedX = Math.Clamp(pos.X - bubbleW * 0.5, 0, Math.Max(0, SeekSlider.ActualWidth - bubbleW));
            SeekHoverTransform.X = clampedX;
        }

        private void SeekSlider_MouseLeave(object sender, MouseEventArgs e)
        {
            if (SeekHoverBubble != null) SeekHoverBubble.Visibility = Visibility.Collapsed;
        }

        public void CommitSeek(double targetSeconds)
        {
            if (_mfReader == null || !_mfReader.CanSeek) return;
            try
            {
                double total = _mfReader.TotalTime.TotalSeconds;
                if (total <= 0) return;

                double clamped = Math.Clamp(targetSeconds, 0, Math.Max(0, total - 0.35));
                _varispeedProvider?.ResetBuffer();
                _dspPipeline?.TriggerAntiClickFadeIn();
                _mfReader.CurrentTime = TimeSpan.FromSeconds(clamped);
                CurrentTimeText.Text = FormatTime(_mfReader.CurrentTime);
                UpdateActiveLyricLine(_mfReader.CurrentTime);
                PlaybackPositionChanged?.Invoke(_mfReader.CurrentTime, _mfReader.TotalTime);
            }
            catch { }
        }

        public static string FormatTime(TimeSpan ts)
        {
            if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
            return ts.TotalHours >= 1 ? ts.ToString(@"h\:mm\:ss") : ts.ToString(@"m\:ss");
        }

        public void TogglePlayPause() => PlayButton_Click(this, new RoutedEventArgs());

        private void NotifyPlaybackStateChanged() => PlaybackStateChanged?.Invoke();

        private void PushCurrentToPreviousStack()
        {
            if (!string.IsNullOrWhiteSpace(_currentSourceUrl))
            {
                if (_previousTracks.Count == 0 ||
                    !string.Equals(_previousTracks.Peek().YoutubeUrl, _currentSourceUrl, StringComparison.OrdinalIgnoreCase))
                {
                    _previousTracks.Push(new TrackItem
                    {
                        Title = _currentSongTitle,
                        ArtistName = _currentArtistName,
                        YoutubeUrl = _currentSourceUrl,
                        ThumbnailUrl = _currentThumbnailUrl ?? ""
                    });
                }
            }
        }

        public void PlayNextTrack()
        {
            if (_queueItems.Count > 0)
            {
                RecordSkipIfEarly();
                PushCurrentToPreviousStack();
                var nextTrack = _queueItems[0];
                _queueItems.RemoveAt(0);
                _ = PlayTrackAsync(nextTrack.YoutubeUrl, nextTrack.Title, nextTrack.ArtistName, nextTrack.ThumbnailUrl);
            }
            else
            {
                ShowNotification("Hàng chờ đang trống. Bấm 'AI DJ theo gu' để thêm nhạc mới.", "info");
            }
        }

        public void PlayPreviousTrack()
        {
            if (_mfReader != null && CurrentPosition.TotalSeconds > 3.0)
            {
                CommitSeek(0);
                if (!_isPlaying) PlayButton_Click(this, new RoutedEventArgs());
                return;
            }

            if (_previousTracks.Count > 0)
            {
                if (!string.IsNullOrWhiteSpace(_currentSourceUrl))
                {
                    _queueItems.Insert(0, new TrackItem
                    {
                        Title = _currentSongTitle,
                        ArtistName = _currentArtistName,
                        YoutubeUrl = _currentSourceUrl,
                        ThumbnailUrl = _currentThumbnailUrl ?? ""
                    });
                }

                var prev = _previousTracks.Pop();
                _ = PlayTrackAsync(prev.YoutubeUrl, prev.Title, prev.ArtistName, prev.ThumbnailUrl);
                return;
            }

            var history = DatabaseManager.GetHistory();
            if (history != null && history.Count > 1)
                _ = PlayTrackAsync(history[1].Url, history[1].SongTitle, history[1].ArtistName, history[1].SafeThumbnailUrl);
            else if (_mfReader != null)
                CommitSeek(0);
        }

        private void PrevButton_Click(object sender, RoutedEventArgs e) => PlayPreviousTrack();
        private void NextButton_Click(object sender, RoutedEventArgs e) => PlayNextTrack();

        private void ShuffleBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_queueItems.Count < 2)
            {
                ShowNotification("Cần ít nhất 2 bài trong Hàng chờ để trộn bài.", "info");
                return;
            }

            var list = _queueItems.ToList();
            var rng = new Random();
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }

            _isRestoringQueue = true;
            try
            {
                _queueItems.Clear();
                foreach (var item in list) _queueItems.Add(item);
            }
            finally
            {
                _isRestoringQueue = false;
                UpdateQueueEmptyState();
                PersistQueueForUser();
            }

            ShowNotification($"Đã trộn ngẫu nhiên {list.Count} bài trong hàng chờ", "info");
        }

        private void RepeatBtn_Click(object sender, RoutedEventArgs e)
        {
            _repeatMode = _repeatMode switch
            {
                RepeatMode.Off => RepeatMode.All,
                RepeatMode.All => RepeatMode.One,
                _ => RepeatMode.Off
            };
            DatabaseManager.SetUserPref("repeat_mode", ((int)_repeatMode).ToString());
            UpdateRepeatButtonVisual();

            string msg = _repeatMode switch
            {
                RepeatMode.All => "Đã bật lặp toàn bộ hàng chờ",
                RepeatMode.One => "Đã bật lặp lại 1 bài hiện tại",
                _ => "Đã tắt chế độ lặp lại"
            };
            ShowNotification(msg, "info");
        }

        private void UpdateRepeatButtonVisual()
        {
            if (RepeatIconPath == null || RepeatOneBadge == null) return;
            if (_repeatMode == RepeatMode.Off)
            {
                RepeatIconPath.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextSecondaryBrush");
                RepeatOneBadge.Visibility = Visibility.Collapsed;
            }
            else if (_repeatMode == RepeatMode.All)
            {
                RepeatIconPath.Fill = (Brush)Application.Current.FindResource("StudioCyanBrush");
                RepeatOneBadge.Visibility = Visibility.Collapsed;
            }
            else
            {
                RepeatIconPath.Fill = (Brush)Application.Current.FindResource("StudioCyanBrush");
                RepeatOneBadge.Visibility = Visibility.Visible;
            }
        }

        // =====================================================================
        // AUDIO DEVICES (WASAPI LIVE SWITCHING) & DUAL VOLUME MIXER
        // =====================================================================
        private void InitAudioDevice()
        {
            _audioService = new AudioDeviceService();
            string savedDeviceId = DatabaseManager.GetUserPref("audio_device", "");
            if (!string.IsNullOrWhiteSpace(savedDeviceId))
                _audioService.SelectOutputDevice(savedDeviceId);

            _audioService.DeviceChanged += (deviceName) =>
            {
                SafeUiAsync(() =>
                {
                    DeviceNameText.Text = deviceName;
                    ConsoleDeviceShortText.Text = deviceName;
                    bool notFound = deviceName.Contains("Không tìm thấy");
                    DeviceTypeText.Text = notFound ? "Vui lòng kiểm tra tai nghe / loa" : "Âm lượng hệ thống Windows";
                    if (notFound)
                        ShowNotification("Không tìm thấy thiết bị âm thanh đầu ra.", "error");
                });
            };

            _audioService.VolumeChanged += (volume) =>
            {
                SafeUiAsync(() =>
                {
                    _isUpdatingSlider = true;
                    VolumeSlider.Value = volume;
                    VolumePercentText.Text = (int)(volume * 100) + "%";
                    _isUpdatingSlider = false;
                });
            };

            _audioService.DevicesTopologyChanged += (needsRecover, wasDeviceRemoved) =>
            {
                Dispatcher.InvokeAsync(async () =>
                {
                    PopulateOutputDevicesComboBox();
                    if (needsRecover && !string.IsNullOrEmpty(_soundFilePath) && _mfReader != null)
                    {
                        bool wasPlaying = _isPlaying;
                        TimeSpan resumePos = CurrentPosition;
                        bool shouldPauseAntiBlast = wasDeviceRemoved && _pauseOnDeviceUnplug;
                        await HotSwapAudioDeviceAsync(_soundFilePath, resumePos, keepPlaying: wasPlaying && !shouldPauseAntiBlast);
                        if (shouldPauseAntiBlast && wasPlaying)
                            ShowNotification("Đã rút tai nghe — tự động tạm dừng phát nhạc (Anti-Blast) để tránh phát ra loa ngoài!", "warning");
                        else
                            ShowNotification("Phát hiện thay đổi tai nghe/loa — đã tự động chuyển thiết bị phát mượt mà!", "info");
                    }
                });
            };

            PopulateOutputDevicesComboBox();
            _audioService.RefreshCurrentDevice();
        }

        private async Task HotSwapAudioDeviceAsync(string streamUrl, TimeSpan resumePos, bool keepPlaying)
        {
            _playCts?.Cancel();
            _playCts?.Dispose();
            _playCts = new CancellationTokenSource();
            var token = _playCts.Token;
            var requestId = Interlocked.Increment(ref _playRequestId);

            bool ok = await OpenAndPlayAudioAsync(streamUrl, requestId, token, seekToPosition: resumePos, showError: true);
            if (ok && !keepPlaying && IsCurrentPlayRequest(requestId, token))
            {
                _waveOut?.Pause();
                _isPlaying = false;
                PlayPauseBtn.Tag = "paused";
                YoutubeStatusText.Text = "TẠM DỪNG";
                _seekTimer.Stop();
                NotifyPlaybackStateChanged();
            }
        }

        private void PopulateOutputDevicesComboBox()
        {
            if (_audioService == null || OutputDeviceComboBox == null) return;
            _isPopulatingOutputDevices = true;
            try
            {
                var devices = _audioService.GetActiveOutputDevices();
                OutputDeviceComboBox.ItemsSource = devices;

                string? targetId = _audioService.SelectedDeviceId;
                var match = !string.IsNullOrWhiteSpace(targetId)
                    ? devices.FirstOrDefault(d => string.Equals(d.Id, targetId, StringComparison.OrdinalIgnoreCase))
                    : devices.FirstOrDefault(d => d.IsDefault);

                OutputDeviceComboBox.SelectedItem = match ?? devices.FirstOrDefault();
            }
            finally
            {
                _isPopulatingOutputDevices = false;
            }
        }

        private void RefreshOutputDevices_Click(object sender, RoutedEventArgs e)
        {
            PopulateOutputDevicesComboBox();
            _audioService?.RefreshCurrentDevice();
            ShowNotification("Đã làm mới danh sách thiết bị âm thanh Windows.", "info");
        }

        private async void OutputDeviceComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isPopulatingOutputDevices || _audioService == null) return;
            if (OutputDeviceComboBox.SelectedItem is not AudioOutputDeviceInfo dev) return;

            _audioService.SelectOutputDevice(dev.Id);
            DatabaseManager.SetUserPref("audio_device", dev.Id);

            // Chuyển nóng thiết bị phát không xung đột luồng mà vẫn giữ nguyên đúng giây đang nghe!
            if (!string.IsNullOrEmpty(_soundFilePath) && _mfReader != null)
            {
                bool wasPlaying = _isPlaying;
                TimeSpan resumePos = CurrentPosition;
                await HotSwapAudioDeviceAsync(_soundFilePath, resumePos, wasPlaying);
            }

            ShowNotification($"Đã chuyển âm thanh sang: {dev.Name}", "info");
        }

        private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingSlider) return;
            _audioService?.SetMasterVolumeAsync((float)e.NewValue);
            if (VolumePercentText != null) VolumePercentText.Text = (int)(e.NewValue * 100) + "%";
        }

        private void AppVolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingSlider || _isSyncingAppVolume) return;

            _isSyncingAppVolume = true;
            _appVolume = (float)e.NewValue;

            if (_appVolume > 0.001f)
            {
                _isAppMuted = false;
                _preMuteAppVolume = _appVolume;
                if (MuteBtn != null) MuteBtn.Tag = null;
            }
            else
            {
                _isAppMuted = true;
                if (MuteBtn != null) MuteBtn.Tag = "muted";
            }

            if (AppVolumeSlider != null && !ReferenceEquals(sender, AppVolumeSlider))
                AppVolumeSlider.Value = e.NewValue;
            if (AppVolumePopupSlider != null && !ReferenceEquals(sender, AppVolumePopupSlider))
                AppVolumePopupSlider.Value = e.NewValue;
            if (_dspPipeline != null)
                _dspPipeline.Volume = _isAppMuted ? 0f : _appVolume;

            string volText = (int)Math.Round(e.NewValue * 100) + "%";
            if (AppVolumePercentText != null) AppVolumePercentText.Text = volText;
            if (InlineVolumePercentText != null) InlineVolumePercentText.Text = volText;

            DatabaseManager.SetUserPref("volume", _appVolume.ToString("0.00", CultureInfo.InvariantCulture));
            _isSyncingAppVolume = false;
        }

        private void MuteBtn_Click(object sender, RoutedEventArgs e)
        {
            _isSyncingAppVolume = true;
            if (!_isAppMuted)
            {
                _preMuteAppVolume = _appVolume > 0.05f ? _appVolume : 0.7f;
                _isAppMuted = true;
                MuteBtn.Tag = "muted";
                if (_dspPipeline != null) _dspPipeline.Volume = 0f;
                if (AppVolumeSlider != null) AppVolumeSlider.Value = 0;
                if (AppVolumePopupSlider != null) AppVolumePopupSlider.Value = 0;
                if (AppVolumePercentText != null) AppVolumePercentText.Text = "0%";
                if (InlineVolumePercentText != null) InlineVolumePercentText.Text = "0%";
            }
            else
            {
                _isAppMuted = false;
                _appVolume = _preMuteAppVolume;
                MuteBtn.Tag = null;
                if (_dspPipeline != null) _dspPipeline.Volume = _appVolume;
                if (AppVolumeSlider != null) AppVolumeSlider.Value = _appVolume;
                if (AppVolumePopupSlider != null) AppVolumePopupSlider.Value = _appVolume;
                string volText = (int)Math.Round(_appVolume * 100) + "%";
                if (AppVolumePercentText != null) AppVolumePercentText.Text = volText;
                if (InlineVolumePercentText != null) InlineVolumePercentText.Text = volText;
            }
            DatabaseManager.SetUserPref("volume", (_isAppMuted ? 0f : _appVolume).ToString("0.00", CultureInfo.InvariantCulture));
            _isSyncingAppVolume = false;
        }

        private void VolumeArea_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            double delta = e.Delta > 0 ? 0.05 : -0.05;
            AppVolumeSlider.Value = Math.Clamp(AppVolumeSlider.Value + delta, 0.0, 1.0);
            e.Handled = true;
        }

        private void SetupTrayIcon()
        {
            var contextMenu = new Forms.ContextMenuStrip();
            _trayNowPlayingItem = new Forms.ToolStripMenuItem("♪ Chưa có bài hát đang phát") { Enabled = false };
            _trayPlayPauseItem = new Forms.ToolStripMenuItem("Phát / Tạm dừng");
            _trayPlayPauseItem.Click += (_, _) => SafeUiAsync(TogglePlayPause);
            var nextItem = new Forms.ToolStripMenuItem("Bài tiếp theo");
            nextItem.Click += (_, _) => SafeUiAsync(PlayNextTrack);
            var prevItem = new Forms.ToolStripMenuItem("Bài trước");
            prevItem.Click += (_, _) => SafeUiAsync(PlayPreviousTrack);
            _trayMuteItem = new Forms.ToolStripMenuItem("Tắt tiếng ứng dụng");
            _trayMuteItem.Click += (_, _) => SafeUiAsync(() => MuteBtn_Click(this, new RoutedEventArgs()));
            var miniItem = new Forms.ToolStripMenuItem("Mở khung nổi Mini Player");
            miniItem.Click += (_, _) => SafeUiAsync(OpenFloatingMiniPlayer);
            var openItem = new Forms.ToolStripMenuItem("Mở Sound Studio");
            openItem.Click += (_, _) => SafeUiAsync(RestoreMainWindowFromTray);
            var exitItem = new Forms.ToolStripMenuItem("Thoát ứng dụng");
            exitItem.Click += (_, _) => SafeUiAsync(() => Application.Current.Shutdown());

            contextMenu.Items.Add(_trayNowPlayingItem);
            contextMenu.Items.Add(new Forms.ToolStripSeparator());
            contextMenu.Items.Add(_trayPlayPauseItem);
            contextMenu.Items.Add(nextItem);
            contextMenu.Items.Add(prevItem);
            contextMenu.Items.Add(_trayMuteItem);
            contextMenu.Items.Add(new Forms.ToolStripSeparator());
            contextMenu.Items.Add(miniItem);
            contextMenu.Items.Add(openItem);
            contextMenu.Items.Add(new Forms.ToolStripSeparator());
            contextMenu.Items.Add(exitItem);

            System.Drawing.Icon trayIcon = System.Drawing.SystemIcons.Application;
            try
            {
                string icoPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "app_logo.ico");
                if (File.Exists(icoPath))
                {
                    _customTrayIcon = new System.Drawing.Icon(icoPath);
                    trayIcon = _customTrayIcon;
                }
            }
            catch { }

            _notifyIcon = new Forms.NotifyIcon
            {
                Icon = trayIcon,
                Visible = true,
                Text = "Sound Studio 3.0",
                ContextMenuStrip = contextMenu
            };
            _notifyIcon.DoubleClick += (_, _) => SafeUiAsync(RestoreMainWindowFromTray);
        }

        private void UpdateTrayPlaybackStatus()
        {
            if (_notifyIcon == null) return;
            try
            {
                string shortTitle = string.IsNullOrWhiteSpace(_currentSongTitle) || _currentSongTitle == "Chưa có bài hát đang phát"
                    ? "Sound Studio 3.0"
                    : $"{(_isPlaying ? "▶ " : "⏸ ")}{_currentSongTitle} — {_currentArtistName}";

                // Giới hạn WinForms NotifyIcon.Text tối đa 63 ký tự
                _notifyIcon.Text = shortTitle.Length > 62 ? shortTitle.Substring(0, 61) + "…" : shortTitle;
                if (_trayNowPlayingItem != null)
                    _trayNowPlayingItem.Text = shortTitle.Length > 48 ? shortTitle.Substring(0, 47) + "…" : shortTitle;
                if (_trayPlayPauseItem != null)
                    _trayPlayPauseItem.Text = _isPlaying ? "Tạm dừng" : "Phát tiếp";
                if (_trayMuteItem != null)
                    _trayMuteItem.Text = _isAppMuted ? "Bật tiếng ứng dụng" : "Tắt tiếng ứng dụng";
            }
            catch { }
        }

        private void RestoreMainWindowFromTray()
        {
            if (_miniPlayer != null)
            {
                _miniPlayer.Close();
                _miniPlayer = null;
            }
            Show();
            WindowState = WindowState.Normal;
            Activate();
        }

        // =====================================================================
        // HOME HISTORY, TRACK ROWS & FULL-POWER QUEUE MANAGEMENT
        // =====================================================================
        private void LoadHistory()
        {
            try
            {
                HomeListTitleText.Text = "Nghe gần đây";
                if (HomeChipAll != null) HomeChipAll.Tag = "active";
                if (HomeChipAiDj != null) HomeChipAiDj.Tag = null;
                if (AiSummaryBanner != null) AiSummaryBanner.Visibility = Visibility.Collapsed;
                if (MoodStudioSection != null) MoodStudioSection.Visibility = Visibility.Visible;

                var list = DatabaseManager.GetHistory() ?? new List<PlayHistory>();
                var favSet = DatabaseManager.GetFavoriteUrlSet();
                var rows = new List<DisplayTrackRow>();
                int idx = 1;
                foreach (var h in list)
                {
                    bool isPlayingRow = !string.IsNullOrEmpty(_currentSourceUrl) &&
                        string.Equals(h.Url, _currentSourceUrl, StringComparison.OrdinalIgnoreCase);

                    string sourceLabel = h.Url.Contains("youtube.com", StringComparison.OrdinalIgnoreCase) ||
                                         h.Url.Contains("youtu.be", StringComparison.OrdinalIgnoreCase)
                        ? "YouTube"
                        : (File.Exists(h.Url) ? Path.GetExtension(h.Url).TrimStart('.').ToUpperInvariant() : "Sound Studio");

                    string playedDateLabel = h.CreatedAt.Date == DateTime.Today
                        ? "Hôm nay"
                        : h.CreatedAt.ToString("dd/MM");

                    rows.Add(new DisplayTrackRow
                    {
                        Index = idx++,
                        LocalItemId = h.Id,
                        SongTitle = h.SongTitle,
                        ArtistName = h.ArtistName,
                        AlbumOrSource = sourceLabel,
                        DurationText = playedDateLabel,
                        UrlOrQuery = h.Url,
                        SafeThumbnailUrl = h.SafeThumbnailUrl,
                        IsCurrentlyPlaying = isPlayingRow,
                        IsFavorited = favSet.Contains(h.Url),
                        CanRemoveFromPlaylist = false
                    });
                }

                _allHomeRows = rows;
                HomeFilterBox.Text = "";
                HistoryList.ItemsSource = _allHomeRows;

                bool hasItems = rows.Count > 0;
                HistoryEmptyState.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
                ClearHistoryBtn.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
                HistoryCountText.Text = hasItems ? $"{rows.Count} bài" : "";
                UpdateHomeGreeting();
            }
            catch { }
        }

        private void UpdateQueueEmptyState()
        {
            if (QueueEmptyState == null || QueueCountText == null || ClearQueueBtn == null) return;
            int count = _queueItems.Count;
            QueueCountText.Text = count > 0 ? $"({count})" : "";
            QueueEmptyState.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ClearQueueBtn.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (SaveQueueAsPlaylistBtn != null) SaveQueueAsPlaylistBtn.IsEnabled = count > 0;

            if (NextUpPreviewText != null)
            {
                if (count > 0)
                {
                    bool warmed = !string.IsNullOrEmpty(_prefetchedNextUrl) &&
                                  string.Equals(_prefetchedNextUrl, _queueItems[0].YoutubeUrl, StringComparison.OrdinalIgnoreCase);
                    string warmTag = warmed ? "  ⚡ Đã đệm trước" : "";
                    NextUpPreviewText.Text = $"Tiếp theo ({count} bài): {_queueItems[0].Title} — {_queueItems[0].DisplayArtist}{warmTag}";
                }
                else
                {
                    NextUpPreviewText.Text = "Chưa có bài kế tiếp trong hàng chờ";
                }
            }
        }

        private void TrackRow_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is DisplayTrackRow row)
            {
                RecordSkipIfEarly();
                PushCurrentToPreviousStack();
                Dispatcher.InvokeAsync(() =>
                {
                    _ = PlayTrackAsync(row.UrlOrQuery, row.SongTitle, row.ArtistName, row.SafeThumbnailUrl);
                });
            }
        }

        private void AddRowToQueue_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is DisplayTrackRow row)
            {
                if (_queueItems.Any(q => string.Equals(q.YoutubeUrl, row.UrlOrQuery, StringComparison.OrdinalIgnoreCase)))
                {
                    ShowNotification($"'{row.SongTitle}' đã có sẵn trong Hàng chờ.", "info");
                    return;
                }

                _queueItems.Add(new TrackItem
                {
                    Title = row.SongTitle,
                    ArtistName = row.ArtistName,
                    YoutubeUrl = row.UrlOrQuery,
                    ThumbnailUrl = row.SafeThumbnailUrl ?? ""
                });
                ShowNotification($"Đã thêm '{row.SongTitle}' vào Hàng chờ", "info");
            }
        }

        private void AddRowToPlaylist_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is FrameworkElement fe && fe.DataContext is DisplayTrackRow row && !string.IsNullOrWhiteSpace(row.UrlOrQuery))
            {
                ShowAddTrackToPlaylistMenu(fe, row.SongTitle, row.ArtistName, row.UrlOrQuery, row.SafeThumbnailUrl ?? "");
            }
        }

        private void TrackRow_RightClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not DisplayTrackRow row || string.IsNullOrWhiteSpace(row.UrlOrQuery))
                return;

            e.Handled = true;
            var menu = new ContextMenu();

            var playNow = new MenuItem { Header = "Phát ngay" };
            playNow.Click += (_, _) =>
            {
                RecordSkipIfEarly();
                PushCurrentToPreviousStack();
                _ = PlayTrackAsync(row.UrlOrQuery, row.SongTitle, row.ArtistName, row.SafeThumbnailUrl);
            };
            menu.Items.Add(playNow);

            var playNext = new MenuItem { Header = "Phát tiếp theo (Đầu hàng chờ)" };
            playNext.Click += (_, _) =>
            {
                var existing = _queueItems.FirstOrDefault(q => string.Equals(q.YoutubeUrl, row.UrlOrQuery, StringComparison.OrdinalIgnoreCase));
                if (existing != null) _queueItems.Remove(existing);
                _queueItems.Insert(0, new TrackItem
                {
                    Title = row.SongTitle,
                    ArtistName = row.ArtistName,
                    YoutubeUrl = row.UrlOrQuery,
                    ThumbnailUrl = row.SafeThumbnailUrl ?? ""
                });
                ShowNotification($"Sẽ phát tiếp theo: '{row.SongTitle}'", "info");
            };
            menu.Items.Add(playNext);

            var addQueue = new MenuItem { Header = "Thêm vào cuối hàng chờ" };
            addQueue.Click += (_, _) => AddRowToQueue_Click(fe, new RoutedEventArgs());
            menu.Items.Add(addQueue);

            menu.Items.Add(new Separator());

            var aiRadio = new MenuItem { Header = "AI Radio tương tự bài này", Tag = "new" };
            aiRadio.Click += (_, _) =>
            {
                string prompt = $"nhạc tương tự bài {row.SongTitle} của {row.ArtistName} cùng phong cách và năng lượng";
                _ = SearchByAiMoodToTableAsync(prompt);
            };
            menu.Items.Add(aiRadio);

            if (!string.IsNullOrWhiteSpace(row.ArtistName) &&
                !string.Equals(row.ArtistName, "Sound Studio", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(row.ArtistName, "Nhạc trên máy", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(row.ArtistName, "Unknown Artist", StringComparison.OrdinalIgnoreCase))
            {
                var artistSearch = new MenuItem { Header = $"Tìm nhạc của {row.ArtistName}" };
                artistSearch.Click += (_, _) => SearchArtistTracks(row.ArtistName);
                menu.Items.Add(artistSearch);
            }

            var addPl = new MenuItem { Header = "Lưu vào Playlist..." };
            addPl.Click += (_, _) => ShowAddTrackToPlaylistMenu(fe, row.SongTitle, row.ArtistName, row.UrlOrQuery, row.SafeThumbnailUrl ?? "");
            menu.Items.Add(addPl);

            var favItem = new MenuItem { Header = row.IsFavorited ? "Bỏ khỏi Yêu thích ♥" : "Thêm vào Yêu thích ♥" };
            favItem.Click += (_, _) => ToggleRowFavorite_Click(fe, new RoutedEventArgs());
            menu.Items.Add(favItem);

            menu.Items.Add(new Separator());

            if (File.Exists(row.UrlOrQuery))
            {
                var openDir = new MenuItem { Header = "Mở thư mục chứa tệp" };
                openDir.Click += (_, _) =>
                {
                    try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{row.UrlOrQuery}\""); } catch { }
                };
                menu.Items.Add(openDir);
            }
            else
            {
                var copyUrl = new MenuItem { Header = "Sao chép liên kết bài hát" };
                copyUrl.Click += (_, _) =>
                {
                    try
                    {
                        Clipboard.SetText(row.UrlOrQuery);
                        ShowNotification("Đã sao chép liên kết bài hát vào bộ nhớ tạm.", "info");
                    }
                    catch { }
                };
                menu.Items.Add(copyUrl);
            }

            var infoMenu = new MenuItem { Header = "Thông tin kỹ thuật (Properties)" };
            infoMenu.Click += (_, _) => OpenTrackInfoInspector(row.SongTitle, row.ArtistName, row.UrlOrQuery, row.AlbumOrSource);
            menu.Items.Add(infoMenu);

            if (row.CanRemoveFromPlaylist)
            {
                menu.Items.Add(new Separator());
                var delItem = new MenuItem { Header = "Xóa khỏi danh sách này" };
                delItem.Click += (_, _) => RemoveTrackRow_Click(fe, new RoutedEventArgs());
                menu.Items.Add(delItem);
            }

            menu.PlacementTarget = fe;
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        private void AddQueueTrackToPlaylist_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is FrameworkElement fe && fe.DataContext is TrackItem track && !string.IsNullOrWhiteSpace(track.YoutubeUrl))
            {
                ShowAddTrackToPlaylistMenu(fe, track.Title, track.DisplayArtist, track.YoutubeUrl, track.ThumbnailUrl);
            }
        }

        private void RemoveTrackRow_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is DisplayTrackRow row && row.CanRemoveFromPlaylist)
            {
                if (_activeLibraryItem?.IsFavorites == true)
                {
                    DatabaseManager.RemoveFavoriteById(row.LocalItemId);
                    UpdateFavoriteButtonState();
                    RefreshLibraryList();
                    RefreshActiveLibraryDetail();
                    ShowNotification("Đã bỏ khỏi Bài hát đã thích", "info");
                }
                else
                {
                    DatabaseManager.RemovePlaylistItem(row.LocalItemId);
                    RefreshLibraryList();
                    RefreshActiveLibraryDetail();
                    ShowNotification("Đã xóa bài hát khỏi playlist", "info");
                }
            }
        }

        private void QueueRow_RightClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.DataContext is not TrackItem track || string.IsNullOrWhiteSpace(track.YoutubeUrl))
                return;

            e.Handled = true;
            var menu = new ContextMenu();

            var playNow = new MenuItem { Header = "Phát ngay" };
            playNow.Click += (_, _) => QueueItem_Click(fe, new RoutedEventArgs());
            menu.Items.Add(playNow);

            int idx = _queueItems.IndexOf(track);
            if (idx > 0)
            {
                var moveTop = new MenuItem { Header = "Đưa lên đầu hàng chờ (Phát kế tiếp)" };
                moveTop.Click += (_, _) =>
                {
                    int cur = _queueItems.IndexOf(track);
                    if (cur > 0) _queueItems.Move(cur, 0);
                    ShowNotification($"Sẽ phát kế tiếp: '{track.Title}'", "info");
                };
                menu.Items.Add(moveTop);
            }

            menu.Items.Add(new Separator());

            var savePl = new MenuItem { Header = "Lưu vào Playlist..." };
            savePl.Click += (_, _) => ShowAddTrackToPlaylistMenu(fe, track.Title, track.DisplayArtist, track.YoutubeUrl, track.ThumbnailUrl);
            menu.Items.Add(savePl);

            var infoItem = new MenuItem { Header = "Thông tin kỹ thuật (Properties)" };
            infoItem.Click += (_, _) => OpenTrackInfoInspector(track.Title, track.DisplayArtist, track.YoutubeUrl, "Hàng chờ");
            menu.Items.Add(infoItem);

            menu.Items.Add(new Separator());

            var remItem = new MenuItem { Header = "Xóa khỏi hàng chờ" };
            remItem.Click += (_, _) => _queueItems.Remove(track);
            menu.Items.Add(remItem);

            menu.PlacementTarget = fe;
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        private void QueueItem_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is TrackItem track)
            {
                PushCurrentToPreviousStack();
                Dispatcher.InvokeAsync(() =>
                {
                    _queueItems.Remove(track);
                    _ = PlayTrackAsync(track.YoutubeUrl, track.Title, track.ArtistName, track.ThumbnailUrl);
                });
            }
        }

        private void MoveQueueUp_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is TrackItem track)
            {
                int idx = _queueItems.IndexOf(track);
                if (idx > 0)
                    _queueItems.Move(idx, idx - 1);
            }
        }

        private void MoveQueueDown_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is TrackItem track)
            {
                int idx = _queueItems.IndexOf(track);
                if (idx >= 0 && idx < _queueItems.Count - 1)
                    _queueItems.Move(idx, idx + 1);
            }
        }

        private void RemoveQueueItem_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is TrackItem track)
                _queueItems.Remove(track);
        }

        private void SaveQueueAsPlaylist_Click(object sender, RoutedEventArgs e)
        {
            if (_queueItems.Count == 0)
            {
                ShowNotification("Hàng chờ đang trống.", "warning");
                return;
            }

            var dialog = new CreatePlaylistDialog { Owner = this };
            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.PlaylistName))
            {
                DatabaseManager.CreatePlaylist(dialog.PlaylistName);
                var created = DatabaseManager.GetPlaylists()
                    .FirstOrDefault(p => string.Equals(p.Name, dialog.PlaylistName, StringComparison.OrdinalIgnoreCase));
                if (created != null)
                {
                    int saved = 0;
                    foreach (var q in _queueItems)
                    {
                        if (DatabaseManager.AddTrackToPlaylist(created.Id, $"{q.Title}\n{q.DisplayArtist}", q.YoutubeUrl, q.ThumbnailUrl))
                            saved++;
                    }
                    RefreshLibraryList();
                    ShowNotification($"Đã lưu {saved} bài từ hàng chờ thành Playlist '{created.Name}'!", "info");
                }
            }
        }

        // =====================================================================
        // LOCAL MUSIC VAULT (ID3/FLAC/M4A METADATA + EMBEDDED COVER SCANNER)
        // =====================================================================
        private void RefreshLocalVault()
        {
            _localScanCts?.Cancel();
            _localScanCts?.Dispose();
            _localScanCts = new CancellationTokenSource();
            var token = _localScanCts.Token;

            var folders = DatabaseManager.GetLocalFolders();
            LocalFoldersList.ItemsSource = folders;

            if (folders.Count == 0)
            {
                _allLocalVaultRows = new List<DisplayTrackRow>();
                LocalFilterBox.Text = "";
                LocalTracksList.ItemsSource = _allLocalVaultRows;
                LocalVaultEmptyState.Visibility = Visibility.Visible;
                if (PlayAllLocalBtn != null) PlayAllLocalBtn.IsEnabled = false;
                if (ShuffleLocalBtn != null) ShuffleLocalBtn.IsEnabled = false;
                LocalVaultStatsText.Text = "Quản lý thư mục MP3 / FLAC / M4A / WAV cục bộ (lưu riêng theo từng tài khoản)";
                return;
            }

            LocalVaultStatsText.Text = $"Đang đọc thẻ ID3/FLAC & ảnh bìa từ {folders.Count} thư mục...";
            var favSet = DatabaseManager.GetFavoriteUrlSet();
            string? activeUrl = _currentSourceUrl;

            _ = Task.Run(() =>
            {
                var rows = new List<DisplayTrackRow>();
                int idx = 1;

                foreach (var folder in folders)
                {
                    if (token.IsCancellationRequested) return;
                    if (!Directory.Exists(folder.FolderPath)) continue;
                    try
                    {
                        var files = Directory.EnumerateFiles(folder.FolderPath, "*.*", SearchOption.AllDirectories)
                            .Where(f => SupportedMediaExtensions.Contains(Path.GetExtension(f)))
                            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase);

                        foreach (var file in files)
                        {
                            if (token.IsCancellationRequested) return;
                            var fi = new FileInfo(file);
                            var tag = LocalMetadataReader.ReadMetadata(file, includeDuration: true);
                            string ext = Path.GetExtension(file).TrimStart('.').ToUpperInvariant();
                            double mb = fi.Length / (1024.0 * 1024.0);
                            string albumOrFmt = !string.IsNullOrWhiteSpace(tag.Album)
                                ? $"{tag.Album} • {ext}"
                                : $"{ext} • {mb:0.0} MB";

                            rows.Add(new DisplayTrackRow
                            {
                                Index = idx++,
                                SongTitle = string.IsNullOrWhiteSpace(tag.Title) ? Path.GetFileNameWithoutExtension(file) : tag.Title,
                                ArtistName = string.IsNullOrWhiteSpace(tag.Artist) ? folder.FolderName : tag.Artist,
                                AlbumOrSource = albumOrFmt,
                                DurationText = tag.Duration.TotalSeconds > 1 ? FormatTime(tag.Duration) : ext,
                                UrlOrQuery = file,
                                SafeThumbnailUrl = LocalMetadataReader.BuildLocalArtUri(file),
                                IsCurrentlyPlaying = !string.IsNullOrEmpty(activeUrl) &&
                                    string.Equals(file, activeUrl, StringComparison.OrdinalIgnoreCase),
                                IsFavorited = favSet.Contains(file),
                                CanRemoveFromPlaylist = false
                            });
                            if (rows.Count >= 1500) break;
                        }
                    }
                    catch { }
                    if (rows.Count >= 1500) break;
                }

                if (token.IsCancellationRequested) return;
                Dispatcher.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested) return;
                    _allLocalVaultRows = rows;
                    LocalFilterBox.Text = "";
                    LocalTracksList.ItemsSource = _allLocalVaultRows;
                    LocalVaultEmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                    if (PlayAllLocalBtn != null) PlayAllLocalBtn.IsEnabled = rows.Count > 0;
                    if (ShuffleLocalBtn != null) ShuffleLocalBtn.IsEnabled = rows.Count > 0;
                    LocalVaultStatsText.Text = $"{folders.Count} thư mục đang theo dõi • {rows.Count} tệp âm thanh cục bộ (ID3/FLAC/M4A)";
                });
            }, token);
        }

        private void PlayAllLocalBtn_Click(object sender, RoutedEventArgs e) => PlayLocalVaultRows(shuffle: false);
        private void ShuffleLocalBtn_Click(object sender, RoutedEventArgs e) => PlayLocalVaultRows(shuffle: true);

        private void PlayLocalVaultRows(bool shuffle)
        {
            var rows = (LocalTracksList.ItemsSource as IEnumerable<DisplayTrackRow>)?.ToList() ?? _allLocalVaultRows.ToList();
            if (rows.Count == 0)
            {
                ShowNotification("Kho nhạc trên máy đang trống. Hãy thêm thư mục nhạc trước.", "warning");
                return;
            }

            if (shuffle)
                rows = rows.OrderBy(_ => Random.Shared.Next()).ToList();

            PushCurrentToPreviousStack();
            _queueItems.Clear();
            foreach (var r in rows.Skip(1))
            {
                _queueItems.Add(new TrackItem
                {
                    Title = r.SongTitle,
                    ArtistName = r.ArtistName,
                    YoutubeUrl = r.UrlOrQuery,
                    ThumbnailUrl = r.SafeThumbnailUrl ?? ""
                });
            }

            var first = rows[0];
            _ = PlayTrackAsync(first.UrlOrQuery, first.SongTitle, first.ArtistName, first.SafeThumbnailUrl);
            ShowNotification(
                shuffle ? $"Đang phát ngẫu nhiên {rows.Count} bài từ Kho nhạc trên máy!" : $"Đang phát toàn bộ {rows.Count} bài từ Kho nhạc trên máy!",
                "info");
        }

        private void AddLocalFolder_Click(object sender, RoutedEventArgs e)
        {
            using var dlg = new Forms.FolderBrowserDialog
            {
                Description = "Chọn thư mục chứa nhạc trên máy tính của bạn",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = false
            };

            if (dlg.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
            {
                bool added = DatabaseManager.AddLocalFolder(dlg.SelectedPath);
                RefreshLocalVault();
                ShowNotification(
                    added ? $"Đã thêm thư mục '{Path.GetFileName(dlg.SelectedPath)}' vào Kho nhạc máy." : "Thư mục này đã có sẵn trong danh sách.",
                    added ? "info" : "warning");
            }
        }

        private void RemoveLocalFolder_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is LocalMusicFolder folder)
            {
                DatabaseManager.RemoveLocalFolder(folder.Id);
                RefreshLocalVault();
                ShowNotification($"Đã bỏ theo dõi thư mục '{folder.FolderName}'.", "info");
            }
        }

        private void RescanLocalVault_Click(object sender, RoutedEventArgs e)
        {
            RefreshLocalVault();
            ShowNotification($"Đã quét xong {_allLocalVaultRows.Count} tệp nhạc trên máy.", "info");
        }

        // =====================================================================
        // PLAYTRACKASYNC — FAST PATH (ZERO REDUNDANT NETWORK CALLS) + AUTO-RETRY
        // =====================================================================
        private async Task PlayTrackAsync(
            string input,
            string? preferredTitle = null,
            string? preferredArtist = null,
            string? preferredThumbUrl = null)
        {
            if (string.IsNullOrWhiteSpace(input)) return;

            _playCts?.Cancel();
            _playCts?.Dispose();
            _playCts = new CancellationTokenSource();
            var token = _playCts.Token;
            var requestId = Interlocked.Increment(ref _playRequestId);

            SafeUiAsync(() =>
            {
                if (!IsCurrentPlayRequest(requestId, token)) return;
                ResetAbLoop();
                _prefetchedNextUrl = null;
                _autoHealAttempts = 0;
                LoadAudioBtn.IsEnabled = false;
                YoutubeStatusText.Text = "ĐANG XỬ LÝ...";
            });

            try
            {
                string targetUrl = input.Trim();
                bool isLocalFile = TryGetLocalPath(targetUrl, out var localFilePath);
                if (isLocalFile) targetUrl = localFilePath;
                bool isUrl = TryGetHttpUri(targetUrl, out var uriResult);

                if (!isLocalFile && !isUrl)
                {
                    SafeUiAsync(() =>
                    {
                        if (IsCurrentPlayRequest(requestId, token))
                            YoutubeStatusText.Text = $"ĐANG TÌM '{preferredTitle ?? input.Trim()}'...";
                    });

                    string? localMatch = string.IsNullOrWhiteSpace(preferredTitle)
                        ? DatabaseManager.SearchLocalTrack(input)
                        : null;

                    if (!string.IsNullOrEmpty(localMatch))
                    {
                        targetUrl = localMatch;
                    }
                    else
                    {
                        var searchResult = await _youtube.Search.GetVideosAsync(input).FirstOrDefaultAsync(token);
                        if (searchResult == null)
                        {
                            SafeUiAsync(() =>
                            {
                                if (IsCurrentPlayRequest(requestId, token))
                                {
                                    YoutubeStatusText.Text = "KHÔNG TÌM THẤY";
                                    ShowNotification("Không tìm thấy luồng phát phù hợp cho bài hát này.", "warning");
                                }
                            });
                            return;
                        }
                        token.ThrowIfCancellationRequested();
                        targetUrl = searchResult.Url;
                    }

                    isLocalFile = TryGetLocalPath(targetUrl, out localFilePath);
                    if (isLocalFile) targetUrl = localFilePath;
                    isUrl = TryGetHttpUri(targetUrl, out uriResult);
                }

                SafeUiAsync(() =>
                {
                    if (IsCurrentPlayRequest(requestId, token))
                        YoutubeStatusText.Text = "ĐANG TẢI LUỒNG...";
                });

                bool isYouTubeSource = isUrl && uriResult != null && IsYouTubeUrl(uriResult);
                if (isUrl && uriResult != null && IsSpotifyUrl(uriResult))
                {
                    SafeUiAsync(() =>
                    {
                        if (IsCurrentPlayRequest(requestId, token))
                            ShowNotification("Liên kết Spotify không hỗ trợ phát trực tiếp; hãy gõ tên bài hát vào thanh tìm kiếm.", "warning");
                    });
                    return;
                }
                if (isUrl && uriResult != null && IsSoundCloudPageUrl(uriResult))
                {
                    SafeUiAsync(() =>
                    {
                        if (IsCurrentPlayRequest(requestId, token))
                            ShowNotification("Liên kết SoundCloud chưa hỗ trợ trực tiếp; hãy nhập tên bài hát để tìm kiếm.", "warning");
                    });
                    return;
                }

                string streamUrl = "";
                string title = "";
                string author = "";
                string thumbUrl = "";
                string codecLabel = "AAC";
                bool usedCachedStream = false;
                VideoId? resolvedVideoId = null;

                async Task<(string? Url, string Codec)> FetchFreshYoutubeStreamAsync(VideoId vid)
                {
                    var manifest = await _youtube.Videos.Streams.GetManifestAsync(vid, token);
                    IStreamInfo? streamInfo = manifest.GetAudioOnlyStreams()
                        .Where(s => s.Container.Name == "mp4" || s.Container.Name == "m4a")
                        .OrderByDescending(s => s.Bitrate)
                        .FirstOrDefault();

                    if (streamInfo == null)
                    {
                        streamInfo = manifest.GetMuxedStreams()
                            .Where(s => s.Container.Name == "mp4")
                            .OrderByDescending(s => s.Bitrate)
                            .FirstOrDefault();
                    }

                    token.ThrowIfCancellationRequested();
                    string cLabel = streamInfo != null
                        ? $"AAC {(int)Math.Round(streamInfo.Bitrate.KiloBitsPerSecond)}k"
                        : "AAC";
                    return (streamInfo?.Url, cLabel);
                }

                if (isYouTubeSource)
                {
                    streamUrl = DatabaseManager.GetValidStreamUrl(targetUrl) ?? "";
                    usedCachedStream = !string.IsNullOrEmpty(streamUrl);
                    resolvedVideoId = VideoId.TryParse(targetUrl);

                    // TỐI ƯU TỐC ĐỘ: Chỉ gọi mạng Videos.GetAsync khi chưa có sẵn metadata (VD: dán link thô)!
                    if (string.IsNullOrWhiteSpace(preferredTitle) || !resolvedVideoId.HasValue)
                    {
                        var video = await _youtube.Videos.GetAsync(targetUrl, token);
                        token.ThrowIfCancellationRequested();
                        resolvedVideoId = video.Id;
                        title = video.Title;
                        author = video.Author.ChannelTitle;
                        thumbUrl = video.Thumbnails
                            .Where(t => !t.Url.Contains(".webp", StringComparison.OrdinalIgnoreCase)
                                     && !t.Url.Contains("/vi_webp/", StringComparison.OrdinalIgnoreCase))
                            .OrderByDescending(t => t.Resolution.Area)
                            .FirstOrDefault()?.Url
                            ?? $"https://i.ytimg.com/vi/{video.Id}/hqdefault.jpg";
                    }
                    else
                    {
                        title = preferredTitle;
                        author = preferredArtist ?? "Sound Studio";
                        thumbUrl = !string.IsNullOrWhiteSpace(preferredThumbUrl)
                            ? preferredThumbUrl
                            : $"https://i.ytimg.com/vi/{resolvedVideoId.Value}/hqdefault.jpg";
                    }

                    if (string.IsNullOrEmpty(streamUrl) && resolvedVideoId.HasValue)
                    {
                        var fresh = await FetchFreshYoutubeStreamAsync(resolvedVideoId.Value);
                        streamUrl = fresh.Url ?? "";
                        codecLabel = fresh.Codec;
                        if (string.IsNullOrEmpty(streamUrl))
                        {
                            SafeUiAsync(() =>
                            {
                                if (IsCurrentPlayRequest(requestId, token))
                                    ShowNotification("Bài hát này không có định dạng phát tương thích.", "error");
                            });
                            return;
                        }
                        DatabaseManager.SaveStreamUrl(targetUrl, streamUrl);
                    }
                    else
                    {
                        codecLabel = "AAC 128k";
                    }
                }
                else if (isLocalFile)
                {
                    streamUrl = targetUrl;
                    var localTag = await Task.Run(() => LocalMetadataReader.ReadMetadata(targetUrl, includeDuration: false), token);
                    title = !string.IsNullOrWhiteSpace(localTag.Title) ? localTag.Title : Path.GetFileNameWithoutExtension(targetUrl);
                    if (string.IsNullOrWhiteSpace(title)) title = Path.GetFileName(targetUrl);
                    author = !string.IsNullOrWhiteSpace(localTag.Artist) ? localTag.Artist : "Nhạc trên máy";
                    thumbUrl = LocalMetadataReader.BuildLocalArtUri(targetUrl);
                    codecLabel = Path.GetExtension(targetUrl).TrimStart('.').ToUpperInvariant();
                }
                else if (isUrl)
                {
                    streamUrl = targetUrl;
                    title = GetDirectMediaTitle(uriResult!);
                    author = uriResult!.Host;
                    codecLabel = "STREAM";
                }
                else
                {
                    SafeUiAsync(() =>
                    {
                        if (IsCurrentPlayRequest(requestId, token))
                            ShowNotification("Nguồn âm thanh chưa được hỗ trợ.", "warning");
                    });
                    return;
                }

                token.ThrowIfCancellationRequested();

                string finalThumb = ArtworkLoader.NormalizeUrl(!string.IsNullOrWhiteSpace(preferredThumbUrl) ? preferredThumbUrl : thumbUrl) ?? "";
                await Dispatcher.InvokeAsync(() =>
                {
                    if (!IsCurrentPlayRequest(requestId, token)) return;
                    _soundFilePath = streamUrl;
                    _currentCodecLabel = codecLabel;
                    _currentThumbnailUrl = finalThumb;
                    SetNowPlayingArtwork(finalThumb);

                    if (!string.IsNullOrWhiteSpace(preferredTitle))
                    {
                        SetNowPlayingMetadata(preferredTitle, preferredArtist ?? "Sound Studio");
                    }
                    else
                    {
                        var parsed = DatabaseManager.ParseMetadata(title);
                        string resolvedArtist = parsed.Artist != "Unknown Artist"
                            ? parsed.Artist
                            : (!string.IsNullOrWhiteSpace(author) ? author : "Sound Studio");
                        SetNowPlayingMetadata(title, resolvedArtist);
                    }
                });

                // Mở luồng trên Background Thread — KHÔNG ĐƠ GIAO DIỆN!
                bool started = await OpenAndPlayAudioAsync(streamUrl, requestId, token, showError: !usedCachedStream);

                // Tự động xóa cache cũ và lấy lại luồng mới nếu link cache YouTube bị thu hồi (403)
                if (!started && usedCachedStream && isYouTubeSource && resolvedVideoId.HasValue && IsCurrentPlayRequest(requestId, token))
                {
                    DatabaseManager.RemoveStreamCache(targetUrl);
                    var fresh = await FetchFreshYoutubeStreamAsync(resolvedVideoId.Value);
                    if (!string.IsNullOrWhiteSpace(fresh.Url) && IsCurrentPlayRequest(requestId, token))
                    {
                        streamUrl = fresh.Url;
                        _currentCodecLabel = fresh.Codec;
                        DatabaseManager.SaveStreamUrl(targetUrl, streamUrl);
                        _soundFilePath = streamUrl;
                        started = await OpenAndPlayAudioAsync(streamUrl, requestId, token, showError: true);
                    }
                }

                SafeUiAsync(() =>
                {
                    if (!IsCurrentPlayRequest(requestId, token)) return;

                    if (!started)
                    {
                        _soundFilePath = null;
                        _currentThumbnailUrl = null;
                        _currentYoutubeUrl = null;
                        _currentSourceUrl = null;
                        SetNowPlayingArtwork(null);
                        UpdateTrackActionStates();
                        return;
                    }

                    _currentThumbnailUrl = finalThumb;
                    _currentYoutubeUrl = isYouTubeSource ? targetUrl : null;
                    _currentSourceUrl = targetUrl;
                    _hasRecordedCompleteSignal = false;
                    _currentTrackSessionUid = App.CurrentUser?.Id ?? 0;
                    UpdateTrackActionStates();
                    RefreshActiveTrackHighlights();
                    NotifyPlaybackStateChanged();

                    // Tự động tải Lời bài hát đồng bộ ở nền
                    LoadLyricsForCurrentTrack();

                    string songToSave = _currentSongTitle;
                    string artistToSave = _currentArtistName;
                    int capturedSessionUid = _currentTrackSessionUid;
                    bool isAutoRecommend = AutoRecommendCheckBox.IsChecked == true;
                    Task.Run(async () =>
                    {
                        try
                        {
                            if (!IsCurrentPlayRequest(requestId, token)) return;
                            DatabaseManager.AddHistory(songToSave, artistToSave, targetUrl, finalThumb, capturedSessionUid);
                            DatabaseManager.RecordTasteSignal(songToSave, artistToSave, targetUrl, "play", capturedSessionUid);
                            SafeUiAsync(() =>
                            {
                                if (IsCurrentPlayRequest(requestId, token) && (App.CurrentUser?.Id ?? 0) == capturedSessionUid)
                                {
                                    if (_activeStageTab == "discover" && HomeListTitleText.Text == "Nghe gần đây")
                                        LoadHistory();
                                    else if (_activeLibraryItem != null && _activeStageTab == "library")
                                        RefreshActiveLibraryDetail();
                                    else
                                        RefreshActiveTrackHighlights();
                                }
                            });

                            if (isAutoRecommend)
                            {
                                var recommendations = await RecommendationService.GetRecommendationsAsync(
                                    songToSave,
                                    artistToSave == "Nhạc trên máy" ? "" : artistToSave,
                                    capturedSessionUid,
                                    token);

                                if (!IsCurrentPlayRequest(requestId, token)) return;

                                _ = Dispatcher.InvokeAsync(() =>
                                {
                                    if (!IsCurrentPlayRequest(requestId, token)) return;
                                    if ((App.CurrentUser?.Id ?? 0) != capturedSessionUid) return;
                                    if (_queueItems.Count < 5)
                                    {
                                        foreach (var track in recommendations)
                                        {
                                            if (!_queueItems.Any(q => q.YoutubeUrl == track.YoutubeUrl))
                                                _queueItems.Add(track);
                                        }
                                    }
                                });
                            }
                        }
                        catch { }
                    });
                });
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                SafeUiAsync(() =>
                {
                    if (IsCurrentPlayRequest(requestId, token))
                        ShowNotification($"Lỗi tải nguồn âm thanh: {FormatFriendlyError(ex)}", "error");
                });
            }
            finally
            {
                SafeUiAsync(() =>
                {
                    if (!IsCurrentPlayRequest(requestId, token)) return;
                    LoadAudioBtn.IsEnabled = true;
                    if (YoutubeStatusText.Text.StartsWith("ĐANG TẢI") ||
                        YoutubeStatusText.Text.StartsWith("ĐANG XỬ LÝ") ||
                        YoutubeStatusText.Text.StartsWith("ĐANG TÌM"))
                        YoutubeStatusText.Text = _isPlaying ? "ĐANG PHÁT" : "SẴN SÀNG PHÁT";
                });
            }
        }

        private async Task AutoHealDroppedYoutubeStreamAsync(string ytUrl, string title, string artist, string thumbUrl, TimeSpan resumeAt)
        {
            try
            {
                DatabaseManager.RemoveStreamCache(ytUrl);
                var vid = VideoId.TryParse(ytUrl);
                if (!vid.HasValue) return;

                _playCts?.Cancel();
                _playCts?.Dispose();
                _playCts = new CancellationTokenSource();
                var token = _playCts.Token;
                var requestId = Interlocked.Increment(ref _playRequestId);

                var manifest = await _youtube.Videos.Streams.GetManifestAsync(vid.Value, token);
                IStreamInfo? info = (IStreamInfo?)manifest.GetAudioOnlyStreams()
                    .Where(s => s.Container.Name == "mp4" || s.Container.Name == "m4a")
                    .OrderByDescending(s => s.Bitrate)
                    .FirstOrDefault()
                    ?? manifest.GetMuxedStreams()
                        .Where(s => s.Container.Name == "mp4")
                        .OrderByDescending(s => s.Bitrate)
                        .FirstOrDefault();

                if (info == null || string.IsNullOrWhiteSpace(info.Url) || !IsCurrentPlayRequest(requestId, token))
                    return;

                DatabaseManager.SaveStreamUrl(ytUrl, info.Url);
                _soundFilePath = info.Url;
                bool ok = await OpenAndPlayAudioAsync(info.Url, requestId, token, seekToPosition: resumeAt, showError: true);
                if (ok)
                {
                    SafeUiAsync(() => ShowNotification($"Đã khôi phục luồng '{title}' mượt mà tại {FormatTime(resumeAt)}!", "info"));
                }
            }
            catch { }
        }

        private bool IsCurrentPlayRequest(long requestId, CancellationToken token) =>
            Interlocked.Read(ref _playRequestId) == requestId && !token.IsCancellationRequested;

        private static bool TryGetLocalPath(string input, out string localPath)
        {
            localPath = "";
            if (string.IsNullOrWhiteSpace(input)) return false;
            try
            {
                if (Uri.TryCreate(input, UriKind.Absolute, out var fileUri) && fileUri.IsFile)
                {
                    localPath = fileUri.LocalPath;
                    return File.Exists(localPath);
                }
                if (!File.Exists(input)) return false;
                localPath = Path.GetFullPath(input);
                return true;
            }
            catch { localPath = ""; return false; }
        }

        private static bool TryGetHttpUri(string input, out Uri? uri)
        {
            if (Uri.TryCreate(input, UriKind.Absolute, out uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                return true;
            uri = null;
            return false;
        }

        private static bool IsYouTubeUrl(Uri uri)
        {
            string host = uri.DnsSafeHost.TrimEnd('.').ToLowerInvariant();
            return host == "youtu.be" || host == "youtube.com" || host.EndsWith(".youtube.com", StringComparison.Ordinal)
                || host == "youtube-nocookie.com" || host.EndsWith(".youtube-nocookie.com", StringComparison.Ordinal);
        }

        private static bool IsSpotifyUrl(Uri uri)
        {
            string host = uri.DnsSafeHost.TrimEnd('.').ToLowerInvariant();
            return host == "spotify.com" || host.EndsWith(".spotify.com", StringComparison.Ordinal) || host == "spotify.link";
        }

        private static bool IsSoundCloudPageUrl(Uri uri)
        {
            string host = uri.DnsSafeHost.TrimEnd('.').ToLowerInvariant();
            return host == "soundcloud.com" || host.EndsWith(".soundcloud.com", StringComparison.Ordinal) || host == "snd.sc";
        }

        private static string GetDirectMediaTitle(Uri uri)
        {
            string fileName = Path.GetFileNameWithoutExtension(uri.AbsolutePath);
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                try { return Uri.UnescapeDataString(fileName); }
                catch (UriFormatException) { return fileName; }
            }
            return uri.Host;
        }

        private void ClearHistoryBtn_Click(object sender, RoutedEventArgs e)
        {
            if (!_confirmingClearHistory)
            {
                _confirmingClearHistory = true;
                ClearHistoryBtn.Content = "Xác nhận xóa?";
                ShowNotification("Bấm 'Xác nhận xóa?' lần nữa để xóa toàn bộ lịch sử nghe.", "warning");

                _confirmCts?.Cancel();
                _confirmCts = new CancellationTokenSource();
                var token = _confirmCts.Token;
                _ = Task.Delay(3500, token).ContinueWith(t =>
                {
                    if (!t.IsCanceled)
                    {
                        SafeUiAsync(() =>
                        {
                            _confirmingClearHistory = false;
                            ClearHistoryBtn.Content = "Xóa lịch sử";
                        });
                    }
                }, TaskScheduler.Default);
                return;
            }

            _confirmCts?.Cancel();
            _confirmingClearHistory = false;
            ClearHistoryBtn.Content = "Xóa lịch sử";
            DatabaseManager.ClearHistory();
            LoadHistory();
            ShowNotification("Đã xóa lịch sử nghe nhạc", "info");
        }

        private void ClearQueueBtn_Click(object sender, RoutedEventArgs e) => _queueItems.Clear();

        private void SignUp_Click(object sender, RoutedEventArgs e)
        {
            new SignUpWindow().Show();
            Hide();
        }

        private void Login_Click(object sender, RoutedEventArgs e)
        {
            new LoginWindow().Show();
            Hide();
        }

        // =====================================================================
        // DISCOVER & STANDALONE LIBRARY (PLAYLISTS + FAVORITES + RENAME)
        // =====================================================================
        private async void DiscoverButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isDiscoverLoading) return;

            try
            {
                string seedTitle = "";
                string seedArtist = "";

                if (!string.IsNullOrEmpty(_currentSourceUrl) && _currentSongTitle != "Chưa có bài hát đang phát")
                {
                    seedTitle = _currentSongTitle;
                    seedArtist = _currentArtistName == "Nhạc trên máy" || _currentArtistName == "Sound Studio" ? "" : _currentArtistName;
                }
                else
                {
                    var history = DatabaseManager.GetHistory();
                    if (history != null && history.Count > 0)
                    {
                        seedTitle = history[0].SongTitle;
                        seedArtist = history[0].ArtistName == "Nghệ sĩ chưa rõ" ? "" : history[0].ArtistName;
                    }
                }

                if (string.IsNullOrEmpty(seedTitle))
                {
                    var profile = DatabaseManager.BuildUserTasteProfile();
                    if (!profile.HasData)
                    {
                        ShowNotification("Hãy nghe hoặc thả tim ít nhất 1 bài hát để AI học gu nhạc và gợi ý.", "warning");
                        return;
                    }
                }

                _isDiscoverLoading = true;
                DiscoverNavBtn.IsEnabled = false;
                ShowNotification(
                    OllamaAiService.IsEnabled
                        ? $"AI ({OllamaAiService.ModelName}) đang phân tích gu nhạc của bạn..."
                        : "Đang tạo danh sách gợi ý theo gu của bạn...",
                    "info");

                int uid = App.CurrentUser?.Id ?? 0;
                var recResult = await RecommendationService.GetPersonalRecommendationsAsync(seedTitle, seedArtist, uid);

                if (recResult.Tracks.Count > 0)
                {
                    _queueItems.Clear();
                    foreach (var track in recResult.Tracks) _queueItems.Add(track);
                    SwitchStageTab("queue");
                    string sourceTag = recResult.UsedOllamaAi ? $"AI {recResult.ModelName}" : "Học gu nội bộ";
                    ShowNotification($"[{sourceTag}] Đã thêm {recResult.Tracks.Count} bài hợp gu vào Hàng chờ.", "info");
                }
                else
                {
                    ShowNotification("Không tìm thấy bài hát gợi ý phù hợp.", "warning");
                }
            }
            catch
            {
                ShowNotification("Không thể tải gợi ý lúc này. Vui lòng kiểm tra kết nối mạng.", "error");
            }
            finally
            {
                _isDiscoverLoading = false;
                DiscoverNavBtn.IsEnabled = true;
            }
        }

        private void RefreshLibraryList()
        {
            try
            {
                var combined = new List<LibraryItem>();

                if (_libraryFilter == "all" || _libraryFilter == "favorites")
                {
                    var favs = DatabaseManager.GetFavorites();
                    combined.Add(new LibraryItem
                    {
                        Id = "__favorites__",
                        Name = "Bài hát đã thích",
                        Subtitle = $"Yêu thích • {favs.Count} bài hát",
                        TrackCount = favs.Count,
                        IsFavorites = true
                    });
                }

                if (_libraryFilter == "all" || _libraryFilter == "playlist")
                {
                    var localPls = DatabaseManager.GetPlaylistsWithSummary();
                    foreach (var pl in localPls)
                    {
                        combined.Add(new LibraryItem
                        {
                            Id = $"local_{pl.Id}",
                            LocalPlaylistId = pl.Id,
                            Name = pl.Name,
                            Subtitle = $"Playlist • {pl.TrackCount} bài hát",
                            CoverUrl = ArtworkLoader.NormalizeUrl(pl.CoverUrl),
                            TrackCount = pl.TrackCount,
                            IsFavorites = false
                        });
                    }
                }

                LibraryList.ItemsSource = combined;
                PlaylistEmptyState.Visibility = combined.Count == 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;

                if (_activeLibraryItem != null)
                {
                    var match = combined.FirstOrDefault(i => i.Id == _activeLibraryItem.Id);
                    if (match != null)
                        _activeLibraryItem = match;
                }
            }
            catch { }
        }

        private void LibraryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LibraryList.SelectedItem is LibraryItem item)
            {
                _activeLibraryItem = item;
                if (_activeStageTab != "library") SwitchStageTab("library");
                RefreshActiveLibraryDetail();
            }
        }

        private void RefreshActiveLibraryDetail()
        {
            if (_activeLibraryItem == null) return;

            var item = _activeLibraryItem;
            SelectedPlaylistTitleText.Text = item.Name;
            PlaylistEyebrowText.Text = item.IsFavorites ? "BỘ SƯU TẬP YÊU THÍCH" : "DANH SÁCH PHÁT";
            PlaylistHeroBg.Background = (Brush)Application.Current.FindResource(
                item.IsFavorites ? "HomeAmbientGradient" : "PlaylistTealGradient");
            RenamePlaylistBtn.Visibility = item.IsFavorites ? Visibility.Collapsed : Visibility.Visible;
            if (DedupePlaylistBtn != null)
                DedupePlaylistBtn.Visibility = item.IsFavorites ? Visibility.Collapsed : Visibility.Visible;

            PlaylistHeroImage.Source = null;
            if (item.IsFavorites)
            {
                PlaylistHeroCoverBox.Background = (Brush)Application.Current.FindResource("LikedSongsGradient");
                PlaylistHeroFallbackIcon.Data = (Geometry)Application.Current.FindResource("IconHeart");
                PlaylistHeroFallbackIcon.Opacity = 1.0;
            }
            else
            {
                PlaylistHeroCoverBox.Background = (Brush)Application.Current.FindResource("CoverPlaceholderGradient");
                PlaylistHeroFallbackIcon.Data = (Geometry)Application.Current.FindResource("IconPlaylist");
                PlaylistHeroFallbackIcon.Opacity = 0.65;

                if (!string.IsNullOrWhiteSpace(item.CoverUrl))
                    _ = LoadPlaylistHeroArtworkAsync(item.CoverUrl, item.Id);
            }

            var dbItems = item.IsFavorites
                ? DatabaseManager.GetFavorites()
                : DatabaseManager.GetPlaylistItems(item.LocalPlaylistId);

            var favSet = item.IsFavorites ? null : DatabaseManager.GetFavoriteUrlSet();
            var rows = new List<DisplayTrackRow>();
            int idx = 1;
            foreach (var db in dbItems)
            {
                rows.Add(new DisplayTrackRow
                {
                    Index = idx++,
                    LocalItemId = db.Id,
                    SongTitle = db.SongTitle,
                    ArtistName = db.ArtistName,
                    AlbumOrSource = item.IsFavorites ? "Yêu thích" : "Sound Studio",
                    DurationText = "",
                    UrlOrQuery = db.Url,
                    SafeThumbnailUrl = db.SafeThumbnailUrl,
                    IsCurrentlyPlaying = !string.IsNullOrEmpty(_currentSourceUrl) &&
                        string.Equals(db.Url, _currentSourceUrl, StringComparison.OrdinalIgnoreCase),
                    IsFavorited = item.IsFavorites || (favSet?.Contains(db.Url) ?? false),
                    CanRemoveFromPlaylist = true
                });
            }
            _activePlaylistRows = rows;
            PlaylistFilterBox.Text = "";
            ApplyPlaylistFilterAndSort();

            int count = _activePlaylistRows.Count;
            string ownerLabel = App.CurrentUser != null ? App.CurrentUser.DisplayName : "Khách";
            SelectedPlaylistCountText.Text = $"{ownerLabel} • {count} bài hát";

            if (item.IsFavorites)
            {
                PlaylistEmptyTitleText.Text = "Chưa có bài hát yêu thích nào";
                PlaylistEmptySubText.Text = "Bấm biểu tượng trái tim ♥ trên bài hát hoặc Bàn phát bên trái để lưu vào đây";
            }
            else
            {
                PlaylistEmptyTitleText.Text = "Playlist này chưa có bài hát nào";
                PlaylistEmptySubText.Text = "Bấm biểu tượng '+ Playlist' trên bất kỳ bài hát nào hoặc ở Bàn phát bên trái để lưu vào đây";
            }

            PlaylistDetailEmptyState.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
            PlayAllPlaylistBtn.IsEnabled = count > 0;
            if (ShufflePlaylistBtn != null) ShufflePlaylistBtn.IsEnabled = count > 0;
            QueueAllPlaylistBtn.IsEnabled = count > 0;
        }

        private async Task LoadPlaylistHeroArtworkAsync(string url, string expectedItemId)
        {
            var bmp = await ArtworkLoader.LoadAsync(url, decodePixelWidth: 360);
            if (bmp == null) return;

            await Dispatcher.InvokeAsync(() =>
            {
                if (_activeLibraryItem?.Id == expectedItemId)
                    PlaylistHeroImage.Source = bmp;
            });
        }

        private void RenamePlaylistBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_activeLibraryItem == null || _activeLibraryItem.IsFavorites) return;
            var dlg = new CreatePlaylistDialog(_activeLibraryItem.Name) { Owner = this };
            if (dlg.ShowDialog() == true && !string.IsNullOrWhiteSpace(dlg.PlaylistName))
            {
                var (ok, msg) = DatabaseManager.RenamePlaylist(_activeLibraryItem.LocalPlaylistId, dlg.PlaylistName);
                if (ok)
                {
                    _activeLibraryItem.Name = dlg.PlaylistName;
                    RefreshLibraryList();
                    RefreshActiveLibraryDetail();
                }
                ShowNotification(msg, ok ? "info" : "warning");
            }
        }

        private void DedupePlaylistBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_activeLibraryItem == null || _activeLibraryItem.IsFavorites) return;
            int removed = DatabaseManager.RemoveDuplicateTracksFromPlaylist(_activeLibraryItem.LocalPlaylistId);
            if (removed > 0)
            {
                RefreshLibraryList();
                RefreshActiveLibraryDetail();
                ShowNotification($"Đã lọc sạch {removed} bài hát trùng lặp khỏi '{_activeLibraryItem.Name}'!", "info");
            }
            else
            {
                ShowNotification($"Playlist '{_activeLibraryItem.Name}' sạch đẹp — không có bài nào bị trùng!", "info");
            }
        }

        private void ExportPlaylistBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_activeLibraryItem == null || _activePlaylistRows.Count == 0)
            {
                ShowNotification("Danh sách hiện đang trống, không có bài hát để xuất.", "warning");
                return;
            }

            string safeName = string.Join("_", _activeLibraryItem.Name.Split(Path.GetInvalidFileNameChars()));
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Xuất danh sách phát chuẩn M3U8",
                Filter = "Danh sách phát M3U8 (*.m3u8)|*.m3u8|Danh sách phát M3U (*.m3u)|*.m3u",
                FileName = safeName + ".m3u8"
            };

            if (dlg.ShowDialog() == true)
            {
                try
                {
                    PlaylistSerializer.ExportToM3U8(dlg.FileName, _activeLibraryItem.Name, _activePlaylistRows);
                    ShowNotification($"Đã xuất {_activePlaylistRows.Count} bài hát ra tệp '{Path.GetFileName(dlg.FileName)}'!", "info");
                }
                catch (Exception ex)
                {
                    ShowNotification($"Lỗi xuất playlist: {ex.Message}", "error");
                }
            }
        }

        private void ImportPlaylistBtn_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Nhập danh sách phát (.m3u8 / .m3u)",
                Filter = "Danh sách phát (*.m3u8;*.m3u)|*.m3u8;*.m3u|Tất cả tệp (*.*)|*.*"
            };

            if (dlg.ShowDialog() == true)
            {
                try
                {
                    var (suggestedName, tracks) = PlaylistSerializer.ImportFromM3U8(dlg.FileName);
                    if (tracks.Count == 0)
                    {
                        ShowNotification("Không tìm thấy bài hát hợp lệ trong tệp danh sách phát này.", "warning");
                        return;
                    }

                    string finalName = suggestedName;
                    int suffix = 2;
                    while (DatabaseManager.PlaylistExists(finalName))
                        finalName = $"{suggestedName} ({suffix++})";

                    DatabaseManager.CreatePlaylist(finalName);
                    var created = DatabaseManager.GetPlaylists()
                        .FirstOrDefault(p => string.Equals(p.Name, finalName, StringComparison.OrdinalIgnoreCase));

                    if (created != null)
                    {
                        int added = 0;
                        foreach (var t in tracks)
                        {
                            if (DatabaseManager.AddTrackToPlaylist(created.Id, $"{t.SongTitle}\n{t.ArtistName}", t.UrlOrPath, t.ThumbnailUrl))
                                added++;
                        }
                        RefreshLibraryList();
                        ShowNotification($"Đã nhập thành công {added} bài hát vào Playlist '{created.Name}'!", "info");
                    }
                }
                catch (Exception ex)
                {
                    ShowNotification($"Lỗi nhập playlist: {ex.Message}", "error");
                }
            }
        }

        private void PlayAllPlaylistBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_activeLibraryItem == null || _activePlaylistRows.Count == 0)
            {
                ShowNotification("Danh sách này đang trống.", "warning");
                return;
            }

            PushCurrentToPreviousStack();
            _queueItems.Clear();
            foreach (var row in _activePlaylistRows.Skip(1))
            {
                _queueItems.Add(new TrackItem
                {
                    Title = row.SongTitle,
                    ArtistName = row.ArtistName,
                    YoutubeUrl = row.UrlOrQuery,
                    ThumbnailUrl = row.SafeThumbnailUrl ?? ""
                });
            }

            var first = _activePlaylistRows[0];
            _ = PlayTrackAsync(first.UrlOrQuery, first.SongTitle, first.ArtistName, first.SafeThumbnailUrl);
            ShowNotification($"Đang phát '{_activeLibraryItem.Name}' ({_activePlaylistRows.Count} bài)", "info");
        }

        private void ShufflePlaylistBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_activeLibraryItem == null || _activePlaylistRows.Count == 0)
            {
                ShowNotification("Danh sách này đang trống.", "warning");
                return;
            }

            var shuffled = _activePlaylistRows.OrderBy(_ => Random.Shared.Next()).ToList();
            PushCurrentToPreviousStack();
            _queueItems.Clear();
            foreach (var row in shuffled.Skip(1))
            {
                _queueItems.Add(new TrackItem
                {
                    Title = row.SongTitle,
                    ArtistName = row.ArtistName,
                    YoutubeUrl = row.UrlOrQuery,
                    ThumbnailUrl = row.SafeThumbnailUrl ?? ""
                });
            }

            var first = shuffled[0];
            _ = PlayTrackAsync(first.UrlOrQuery, first.SongTitle, first.ArtistName, first.SafeThumbnailUrl);
            ShowNotification($"Đang trộn phát '{_activeLibraryItem.Name}' ({shuffled.Count} bài)", "info");
        }

        private void QueueAllPlaylistBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_activeLibraryItem == null || _activePlaylistRows.Count == 0) return;

            int added = 0;
            foreach (var row in _activePlaylistRows)
            {
                if (!_queueItems.Any(q => string.Equals(q.YoutubeUrl, row.UrlOrQuery, StringComparison.OrdinalIgnoreCase)))
                {
                    _queueItems.Add(new TrackItem
                    {
                        Title = row.SongTitle,
                        ArtistName = row.ArtistName,
                        YoutubeUrl = row.UrlOrQuery,
                        ThumbnailUrl = row.SafeThumbnailUrl ?? ""
                    });
                    added++;
                }
            }

            ShowNotification($"Đã thêm {added} bài từ '{_activeLibraryItem.Name}' vào hàng chờ.", "info");
        }

        private void DeletePlaylist_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if ((sender as FrameworkElement)?.DataContext is LibraryItem item && !item.IsFavorites)
            {
                if (_confirmingDeletePlaylistId != item.LocalPlaylistId)
                {
                    _confirmingDeletePlaylistId = item.LocalPlaylistId;
                    ShowNotification($"Bấm biểu tượng xóa ở '{item.Name}' lần nữa để xác nhận xóa vĩnh viễn.", "warning");
                    _confirmCts?.Cancel();
                    _confirmCts = new CancellationTokenSource();
                    var token = _confirmCts.Token;
                    _ = Task.Delay(3500, token).ContinueWith(t =>
                    {
                        if (!t.IsCanceled)
                            SafeUiAsync(() => _confirmingDeletePlaylistId = null);
                    }, TaskScheduler.Default);
                    return;
                }

                _confirmCts?.Cancel();
                _confirmingDeletePlaylistId = null;
                DatabaseManager.DeletePlaylist(item.LocalPlaylistId);
                if (_activeLibraryItem?.LocalPlaylistId == item.LocalPlaylistId)
                {
                    _activeLibraryItem = null;
                    if (LibraryList.Items.Count > 0) LibraryList.SelectedIndex = 0;
                }

                RefreshLibraryList();
                ShowNotification($"Đã xóa playlist '{item.Name}'", "info");
            }
        }

        private void CreatePlaylistBtn_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new CreatePlaylistDialog { Owner = this };
            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.PlaylistName))
            {
                DatabaseManager.CreatePlaylist(dialog.PlaylistName);
                RefreshLibraryList();
                ShowNotification($"Đã tạo playlist '{dialog.PlaylistName}'", "info");
            }
        }

        private void AddToPlaylistBtn_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_currentSourceUrl))
            {
                ShowNotification("Hãy phát một bài hát trước khi lưu vào Playlist.", "warning");
                return;
            }

            if (sender is FrameworkElement button)
            {
                ShowAddTrackToPlaylistMenu(button, _currentSongTitle, _currentArtistName, _currentSourceUrl, _currentThumbnailUrl ?? "");
            }
        }

        private void ShowAddTrackToPlaylistMenu(FrameworkElement anchor, string songTitle, string artistName, string sourceUrl, string thumbnailUrl)
        {
            string recordTitle = $"{songTitle}\n{artistName}";
            var contextMenu = new ContextMenu();

            var createNewItem = new MenuItem { Header = "Tạo Playlist mới...", Tag = "new" };
            createNewItem.Click += (_, _) =>
            {
                var dialog = new CreatePlaylistDialog { Owner = this };
                if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.PlaylistName))
                {
                    DatabaseManager.CreatePlaylist(dialog.PlaylistName);
                    var created = DatabaseManager.GetPlaylists()
                        .FirstOrDefault(p => string.Equals(p.Name, dialog.PlaylistName, StringComparison.OrdinalIgnoreCase));
                    if (created != null)
                    {
                        DatabaseManager.AddTrackToPlaylist(created.Id, recordTitle, sourceUrl, thumbnailUrl);
                        RefreshLibraryList();
                        if (_activeLibraryItem?.LocalPlaylistId == created.Id)
                            RefreshActiveLibraryDetail();
                        ShowNotification($"Đã tạo và lưu '{songTitle}' vào '{created.Name}'", "info");
                    }
                }
            };
            contextMenu.Items.Add(createNewItem);

            var playlists = DatabaseManager.GetPlaylists();
            if (playlists != null && playlists.Count > 0)
            {
                contextMenu.Items.Add(new Separator());
                foreach (var pl in playlists)
                {
                    var menuItem = new MenuItem { Header = pl.Name };
                    menuItem.Click += (_, _) =>
                    {
                        bool added = DatabaseManager.AddTrackToPlaylist(pl.Id, recordTitle, sourceUrl, thumbnailUrl);
                        RefreshLibraryList();
                        if (_activeLibraryItem?.LocalPlaylistId == pl.Id)
                            RefreshActiveLibraryDetail();
                        ShowNotification(
                            added ? $"Đã lưu '{songTitle}' vào playlist '{pl.Name}'" : $"Bài hát này đã có sẵn trong playlist '{pl.Name}'",
                            added ? "info" : "warning");
                    };
                    contextMenu.Items.Add(menuItem);
                }
            }

            contextMenu.PlacementTarget = anchor;
            contextMenu.Placement = PlacementMode.Bottom;
            contextMenu.IsOpen = true;
        }

        // =====================================================================
        // MINI PLAYER, TOAST, PLAYBACK, KEYBOARD SHORTCUTS & REAL MP3 DOWNLOAD
        // =====================================================================
        private void MiniPlayerBtn_Click(object sender, RoutedEventArgs e) => OpenFloatingMiniPlayer();

        private void OpenFloatingMiniPlayer()
        {
            if (_isOpeningMiniPlayer) return;
            _isOpeningMiniPlayer = true;
            try
            {
                if (_miniPlayer == null || !_miniPlayer.IsLoaded)
                {
                    _miniPlayer = new MiniPlayerWindow(this, _currentSongTitle, _currentThumbnailUrl ?? "");
                    _miniPlayer.Closed += (_, _) => _miniPlayer = null;
                }

                if (WindowState == WindowState.Minimized)
                    WindowState = WindowState.Normal;

                Hide();
                _miniPlayer.Show();
                _miniPlayer.Activate();
            }
            finally
            {
                _isOpeningMiniPlayer = false;
            }
        }

        private void ShowNotification(string msg, string type = "info")
        {
            _toastCts?.Cancel();
            _toastCts?.Dispose();
            _toastCts = new CancellationTokenSource();
            var token = _toastCts.Token;

            ToastMessage.Text = msg;

            if (type == "error")
            {
                ToastIconPath.Data = (Geometry)Application.Current.FindResource("IconErrorCircle");
                var brush = (Brush)Application.Current.FindResource("DangerBrush");
                ToastIconPath.Fill = brush;
                ToastNotification.BorderBrush = brush;
            }
            else if (type == "warning")
            {
                ToastIconPath.Data = (Geometry)Application.Current.FindResource("IconWarning");
                var brush = (Brush)Application.Current.FindResource("WarningBrush");
                ToastIconPath.Fill = brush;
                ToastNotification.BorderBrush = brush;
            }
            else
            {
                ToastIconPath.Data = (Geometry)Application.Current.FindResource("IconCheckCircle");
                var brush = (Brush)Application.Current.FindResource("StudioCyanBrush");
                ToastIconPath.Fill = brush;
                ToastNotification.BorderBrush = (Brush)Application.Current.FindResource("BrandAccentBrush");
            }

            ToastNotification.Visibility = Visibility.Visible;

            _ = Task.Delay(3500, token).ContinueWith(t =>
            {
                if (!t.IsCanceled)
                    SafeUiAsync(() => ToastNotification.Visibility = Visibility.Collapsed);
            }, TaskScheduler.Default);
        }

        private async void PlayButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_soundFilePath))
            {
                // Nếu vừa mở app và đã khôi phục bài nghe gần nhất -> phát tiếp từ đúng mốc giây đã lưu!
                if (!string.IsNullOrWhiteSpace(_currentSourceUrl))
                {
                    double resumeAt = _pendingResumePositionSeconds;
                    _pendingResumePositionSeconds = 0;
                    await PlayTrackAsync(_currentSourceUrl, _currentSongTitle, _currentArtistName, _currentThumbnailUrl);
                    if (resumeAt > 2.0 && _mfReader != null && _mfReader.CanSeek && resumeAt < _mfReader.TotalTime.TotalSeconds - 3)
                        CommitSeek(resumeAt);
                    return;
                }

                if (!string.IsNullOrWhiteSpace(YoutubeUrlTextBox.Text))
                {
                    LoadYoutubeButton_Click(sender, e);
                    return;
                }
                ShowNotification("Chưa có bài hát nào được chọn. Hãy tìm bài hát hoặc mở tệp nhạc trên máy.", "warning");
                return;
            }

            if (_isPlaying)
            {
                _isPlaying = false;
                PlayPauseBtn.Tag = "paused";
                YoutubeStatusText.Text = "TẠM DỪNG";
                _seekTimer.Stop();
                SaveCurrentTrackSessionSnapshot();
                NotifyPlaybackStateChanged();

                // Click-free Soft Pause Micro-Fade: làm mượt biên độ về 0 (-60dB) trong 70ms trước khi dừng WASAPI
                _pauseFadeCts?.Cancel();
                _pauseFadeCts?.Dispose();
                _pauseFadeCts = new CancellationTokenSource();
                var pauseToken = _pauseFadeCts.Token;
                var targetOut = _waveOut;

                if (_dspPipeline != null && targetOut != null)
                {
                    _dspPipeline.FadeMultiplier = 0.0f;
                    try
                    {
                        await Task.Delay(70, pauseToken);
                        if (!pauseToken.IsCancellationRequested && !_isPlaying && ReferenceEquals(_waveOut, targetOut))
                            targetOut.Pause();
                    }
                    catch (OperationCanceledException) { }
                }
                else
                {
                    targetOut?.Pause();
                }
            }
            else
            {
                _pauseFadeCts?.Cancel();

                if (_waveOut == null || _mfReader == null)
                {
                    await HotSwapAudioDeviceAsync(_soundFilePath, TimeSpan.Zero, keepPlaying: true);
                    return;
                }
                try
                {
                    if (_mfReader.Position >= _mfReader.Length)
                        _mfReader.Position = 0;
                }
                catch { }

                if (_dspPipeline != null)
                {
                    if (!_isSleepFadingOut) _dspPipeline.FadeMultiplier = 1.0f;
                    _dspPipeline.TriggerAntiClickFadeIn();
                }

                _waveOut.Play();
                _isPlaying = true;
                PlayPauseBtn.Tag = "playing";
                YoutubeStatusText.Text = "ĐANG PHÁT";
                _seekTimer.Start();
                NotifyPlaybackStateChanged();
            }
        }

        private static readonly HashSet<string> SupportedMediaExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".mp3", ".mp4", ".wav", ".m4a", ".flac", ".aac", ".wma", ".ogg"
        };

        private void InspectCurrentTrack_Click(object sender, MouseButtonEventArgs e)
        {
            if (!HasCurrentTrack)
            {
                ShowNotification("Hãy phát một bài hát để xem thông số kỹ thuật chi tiết.", "info");
                return;
            }
            OpenTrackInfoInspector(_currentSongTitle, _currentArtistName, _currentSourceUrl!, _currentCodecLabel);
        }

        private void OpenTrackInfoInspector(string title, string artist, string sourceUrlOrPath, string hintLabel)
        {
            _inspectedTrackSource = sourceUrlOrPath ?? "";
            TrackInfoTitleText.Text = string.IsNullOrWhiteSpace(title) ? "Chưa có tiêu đề" : title;
            TrackInfoArtistText.Text = string.IsNullOrWhiteSpace(artist) ? "Sound Studio" : artist;

            bool isLocal = !string.IsNullOrWhiteSpace(_inspectedTrackSource) && File.Exists(_inspectedTrackSource);
            var sb = new System.Text.StringBuilder();

            if (isLocal)
            {
                var fi = new FileInfo(_inspectedTrackSource);
                var tag = LocalMetadataReader.ReadMetadata(_inspectedTrackSource, includeDuration: true);
                double mb = fi.Length / (1024.0 * 1024.0);
                TrackInfoSubtitleText.Text = "TỆP ÂM THANH CỤC BỘ (LOCAL VAULT)";
                sb.AppendLine($"Định dạng   : {Path.GetExtension(_inspectedTrackSource).TrimStart('.').ToUpperInvariant()} ({mb:0.00} MB)");
                if (!string.IsNullOrWhiteSpace(tag.Album))
                    sb.AppendLine($"Album       : {tag.Album}");
                if (tag.Duration.TotalSeconds > 1)
                    sb.AppendLine($"Thời lượng  : {FormatTime(tag.Duration)}");
                sb.AppendLine($"Đường dẫn   : {_inspectedTrackSource}");
                TrackInfoOpenActionBtn.Content = "Mở thư mục chứa tệp";
            }
            else
            {
                bool isYt = TryGetHttpUri(_inspectedTrackSource, out var u) && u != null && IsYouTubeUrl(u);
                bool cached = isYt && !string.IsNullOrEmpty(DatabaseManager.GetValidStreamUrl(_inspectedTrackSource));
                TrackInfoSubtitleText.Text = isYt ? "LUỒNG TRỰC TUYẾN YOUTUBE (AAC STREAM)" : "LUỒNG ÂM THANH TRỰC TUYẾN";
                sb.AppendLine($"Nguồn       : {(isYt ? "YouTube Audio Stream" : hintLabel)}");
                sb.AppendLine($"StreamCache : {(cached ? "⚡ Đã lưu đệm sẵn sàng phát tức thì" : "Chưa lưu đệm")}");
                sb.AppendLine($"Liên kết    : {_inspectedTrackSource}");
                TrackInfoOpenActionBtn.Content = "Sao chép liên kết";
            }

            if (string.Equals(_inspectedTrackSource, _currentSourceUrl, StringComparison.OrdinalIgnoreCase))
            {
                sb.AppendLine($"Signal Path : {SignalPathDetailText?.Text ?? _currentCodecLabel}");
                sb.AppendLine($"Thiết bị    : {ConsoleDeviceShortText?.Text ?? "WASAPI"}");
            }

            TrackInfoTechGridText.Text = sb.ToString().TrimEnd();
            TrackInfoOverlay.Visibility = Visibility.Visible;
        }

        private void CloseTrackInfoOverlay_Click(object sender, RoutedEventArgs e) => TrackInfoOverlay.Visibility = Visibility.Collapsed;
        private void TrackInfoOverlay_BackdropClick(object sender, MouseButtonEventArgs e) => TrackInfoOverlay.Visibility = Visibility.Collapsed;

        private void TrackInfoAction_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_inspectedTrackSource)) return;
            try
            {
                if (File.Exists(_inspectedTrackSource))
                {
                    System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{_inspectedTrackSource}\"");
                }
                else
                {
                    Clipboard.SetText(_inspectedTrackSource);
                    ShowNotification("Đã sao chép liên kết nguồn bài hát vào bộ nhớ tạm.", "info");
                }
            }
            catch { }
        }

        private void ToggleShortcutsOverlay_Click(object sender, RoutedEventArgs e)
        {
            ShortcutsOverlay.Visibility = ShortcutsOverlay.Visibility == Visibility.Visible
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void ShortcutsOverlay_BackdropClick(object sender, MouseButtonEventArgs e)
        {
            ShortcutsOverlay.Visibility = Visibility.Collapsed;
        }

        private void ShortcutsCard_EatClick(object sender, MouseButtonEventArgs e) => e.Handled = true;

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool isTyping = Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is PasswordBox;

            if (e.Key == Key.F1)
            {
                ToggleShortcutsOverlay_Click(this, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape)
            {
                if (TrackInfoOverlay != null && TrackInfoOverlay.Visibility == Visibility.Visible)
                {
                    TrackInfoOverlay.Visibility = Visibility.Collapsed;
                    e.Handled = true;
                    return;
                }
                if (ShortcutsOverlay.Visibility == Visibility.Visible)
                {
                    ShortcutsOverlay.Visibility = Visibility.Collapsed;
                    e.Handled = true;
                    return;
                }
                if (SearchHistoryPopup != null && SearchHistoryPopup.IsOpen)
                {
                    SearchHistoryPopup.IsOpen = false;
                    e.Handled = true;
                    return;
                }
                if (SleepTimerPopup.IsOpen)
                {
                    SleepTimerPopup.IsOpen = false;
                    e.Handled = true;
                    return;
                }
                if (_isFocusMode)
                {
                    SetFocusMode(false);
                    e.Handled = true;
                    return;
                }
                if (isTyping)
                {
                    Keyboard.ClearFocus();
                    e.Handled = true;
                    return;
                }
            }

            if (Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (e.Key == Key.F || e.Key == Key.K)
                {
                    YoutubeUrlTextBox.Focus();
                    YoutubeUrlTextBox.SelectAll();
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.O)
                {
                    BrowseButton_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.M && !isTyping)
                {
                    MuteBtn_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Right && !isTyping)
                {
                    PlayNextTrack();
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Left && !isTyping)
                {
                    PlayPreviousTrack();
                    e.Handled = true;
                    return;
                }
            }

            if (isTyping) return;

            if (e.Key == Key.Space)
            {
                TogglePlayPause();
                e.Handled = true;
            }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.None)
            {
                SetFocusMode(!_isFocusMode);
                e.Handled = true;
            }
            else if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.None)
            {
                SwitchStageTab("lyrics");
                e.Handled = true;
            }
            else if (e.Key == Key.E && Keyboard.Modifiers == ModifierKeys.None)
            {
                if (_isFocusMode) SetFocusMode(false);
                SwitchStageTab("audiolab");
                e.Handled = true;
            }
            else if (e.Key == Key.Right && Keyboard.Modifiers == ModifierKeys.None && _mfReader != null)
            {
                CommitSeek(CurrentPosition.TotalSeconds + 5.0);
                e.Handled = true;
            }
            else if (e.Key == Key.Left && Keyboard.Modifiers == ModifierKeys.None && _mfReader != null)
            {
                CommitSeek(CurrentPosition.TotalSeconds - 5.0);
                e.Handled = true;
            }
            else if (e.Key == Key.Up && Keyboard.Modifiers == ModifierKeys.None)
            {
                AdjustAppVolume(0.05);
                e.Handled = true;
            }
            else if (e.Key == Key.Down && Keyboard.Modifiers == ModifierKeys.None)
            {
                AdjustAppVolume(-0.05);
                e.Handled = true;
            }
            else if (e.Key == Key.M && Keyboard.Modifiers == ModifierKeys.None)
            {
                MuteBtn_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.H && Keyboard.Modifiers == ModifierKeys.None)
            {
                ToggleCurrentFavorite();
                e.Handled = true;
            }
            else if (e.Key == Key.R && Keyboard.Modifiers == ModifierKeys.None)
            {
                RepeatBtn_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.None)
            {
                ShuffleBtn_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.OemOpenBrackets && Keyboard.Modifiers == ModifierKeys.None)
            {
                SetPointA_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.OemCloseBrackets && Keyboard.Modifiers == ModifierKeys.None)
            {
                SetPointB_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                e.Effects = DragDropEffects.Copy;
                if (DropFileOverlay != null) DropFileOverlay.Visibility = Visibility.Visible;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void Window_DragLeave(object sender, DragEventArgs e)
        {
            if (DropFileOverlay != null) DropFileOverlay.Visibility = Visibility.Collapsed;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (DropFileOverlay != null) DropFileOverlay.Visibility = Visibility.Collapsed;
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
                LoadDroppedAudioFiles(files);
        }

        /// <summary>
        /// Mở rộng danh sách đường dẫn kéo-thả gồm cả tệp lẻ và thư mục (quét đệ quy có giới hạn an toàn).
        /// </summary>
        public static List<string> ExpandDroppedAudioPaths(IEnumerable<string> paths, out List<string> droppedFolders, int maxFiles = 300)
        {
            var result = new List<string>();
            droppedFolders = new List<string>();
            if (paths == null) return result;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var enumOpts = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true
            };

            foreach (string raw in paths)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                if (File.Exists(raw))
                {
                    if (SupportedMediaExtensions.Contains(Path.GetExtension(raw)) && seen.Add(raw))
                    {
                        result.Add(raw);
                        if (result.Count >= maxFiles) break;
                    }
                }
                else if (Directory.Exists(raw))
                {
                    droppedFolders.Add(raw);
                    try
                    {
                        foreach (string f in Directory.EnumerateFiles(raw, "*.*", enumOpts).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                        {
                            if (SupportedMediaExtensions.Contains(Path.GetExtension(f)) && seen.Add(f))
                            {
                                result.Add(f);
                                if (result.Count >= maxFiles) break;
                            }
                        }
                    }
                    catch { }
                    if (result.Count >= maxFiles) break;
                }
            }

            return result;
        }

        public void LoadDroppedAudioFiles(string[] files)
        {
            if (files == null || files.Length == 0) return;

            var validFiles = ExpandDroppedAudioPaths(files, out var droppedFolders);

            // Nếu thả thư mục khi đang mở tab Nhạc máy, tự động ghi nhận vào Kho nhạc trên máy
            int addedFolders = 0;
            if (droppedFolders.Count > 0 && string.Equals(_activeStageTab, "local", StringComparison.OrdinalIgnoreCase))
            {
                foreach (string folder in droppedFolders)
                {
                    if (DatabaseManager.AddLocalFolder(folder))
                        addedFolders++;
                }
                if (addedFolders > 0)
                    RefreshLocalVault();
            }

            if (validFiles.Count == 0)
            {
                ShowNotification(
                    addedFolders > 0
                        ? $"Đã thêm {addedFolders} thư mục vào Kho nhạc máy (chưa tìm thấy tệp âm thanh hợp lệ)."
                        : "Không có tệp âm thanh hợp lệ (.mp3, .flac, .wav, .m4a, .mp4, .aac, .ogg).",
                    "warning");
                return;
            }

            string firstFile = validFiles[0];
            int queuedCount = 0;

            PushCurrentToPreviousStack();

            var firstFileInQueue = _queueItems.FirstOrDefault(track =>
                string.Equals(track.YoutubeUrl, firstFile, StringComparison.OrdinalIgnoreCase));
            if (firstFileInQueue != null)
                _queueItems.Remove(firstFileInQueue);

            foreach (string file in validFiles.Skip(1))
            {
                if (_queueItems.Any(track => string.Equals(track.YoutubeUrl, file, StringComparison.OrdinalIgnoreCase)))
                    continue;

                var tag = LocalMetadataReader.ReadMetadata(file, includeDuration: false);
                string fallbackName = Path.GetFileNameWithoutExtension(file);
                var fallbackMeta = DatabaseManager.ParseMetadata(fallbackName);
                string title = !string.IsNullOrWhiteSpace(tag.Title) ? tag.Title : fallbackMeta.SongTitle;
                string artist = !string.IsNullOrWhiteSpace(tag.Artist)
                    ? tag.Artist
                    : (fallbackMeta.Artist == "Unknown Artist" ? "Nhạc trên máy" : fallbackMeta.Artist);

                _queueItems.Add(new TrackItem
                {
                    Title = title,
                    ArtistName = artist,
                    YoutubeUrl = file,
                    ThumbnailUrl = LocalMetadataReader.BuildLocalArtUri(file)
                });
                queuedCount++;
            }

            _ = PlayTrackAsync(firstFile);

            if (addedFolders > 0)
                ShowNotification($"Đã thêm {addedFolders} thư mục vào Kho nhạc máy — đang phát 1 bài & xếp {queuedCount} bài vào hàng chờ!", "info");
            else if (validFiles.Count > 1)
                ShowNotification($"Đang phát 1 bài và đã thêm {queuedCount} bài (kèm tag/ảnh bìa) vào hàng chờ.", "info");
        }

        private void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Chọn tệp nhạc từ máy tính",
                Filter = "Tệp âm thanh & Video (*.mp3;*.flac;*.wav;*.m4a;*.mp4;*.aac;*.ogg)|*.mp3;*.flac;*.wav;*.m4a;*.mp4;*.aac;*.ogg|Tất cả tệp (*.*)|*.*",
                Multiselect = true
            };

            if (dialog.ShowDialog() == true)
                LoadDroppedAudioFiles(dialog.FileNames);
        }

        private async void DownloadButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_currentYoutubeUrl))
            {
                ShowNotification("Tính năng tải âm thanh chỉ áp dụng cho bài hát đang phát từ YouTube.", "warning");
                return;
            }

            string safeFileName = string.Join("_", _currentSongTitle.Split(Path.GetInvalidFileNameChars()));
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "Lưu tệp âm thanh chất lượng cao",
                Filter = "Tệp âm thanh M4A gốc (*.m4a)|*.m4a|Tệp âm thanh MP3 chuẩn (*.mp3)|*.mp3",
                FileName = safeFileName + ".m4a"
            };

            if (dialog.ShowDialog() == true)
            {
                string savePath = dialog.FileName;
                bool wantsMp3 = string.Equals(Path.GetExtension(savePath), ".mp3", StringComparison.OrdinalIgnoreCase);
                string urlToDownload = _currentYoutubeUrl;

                _downloadCts?.Cancel();
                _downloadCts?.Dispose();
                _downloadCts = new CancellationTokenSource();
                var token = _downloadCts.Token;

                DownloadProgressGrid.Visibility = Visibility.Visible;
                HeroDownloadBtn.IsEnabled = false;
                DownloadProgressBar.Value = 0;
                DownloadProgressText.Text = "0%";

                string? tempM4aPath = null;
                try
                {
                    var videoId = VideoId.TryParse(urlToDownload) ?? (await _youtube.Videos.GetAsync(urlToDownload, token)).Id;
                    var manifest = await _youtube.Videos.Streams.GetManifestAsync(videoId, token);
                    IStreamInfo? streamInfo = manifest.GetAudioOnlyStreams()
                        .Where(s => s.Container.Name == "mp4" || s.Container.Name == "m4a")
                        .OrderByDescending(s => s.Bitrate)
                        .FirstOrDefault();

                    if (streamInfo == null)
                    {
                        streamInfo = manifest.GetMuxedStreams()
                            .Where(s => s.Container.Name == "mp4")
                            .OrderByDescending(s => s.Bitrate)
                            .FirstOrDefault();
                    }

                    if (streamInfo == null)
                    {
                        ShowNotification("Không tìm thấy luồng tải xuống tương thích cho bài hát này.", "error");
                        return;
                    }

                    string downloadDest = wantsMp3
                        ? (tempM4aPath = Path.Combine(Path.GetTempPath(), $"soundstudio_{Guid.NewGuid():N}.m4a"))
                        : savePath;

                    var progress = new Progress<double>(p =>
                    {
                        SafeUiAsync(() =>
                        {
                            double pct = wantsMp3 ? p * 85.0 : p * 100.0;
                            DownloadProgressBar.Value = pct;
                            DownloadProgressText.Text = $"{(int)pct}%";
                        });
                    });

                    await _youtube.Videos.Streams.DownloadAsync(streamInfo, downloadDest, progress, token);

                    if (wantsMp3 && tempM4aPath != null)
                    {
                        SafeUiAsync(() => DownloadProgressText.Text = "MP3...");
                        await Task.Run(() =>
                        {
                            using var reader = new MediaFoundationReader(tempM4aPath);
                            MediaFoundationEncoder.EncodeToMp3(reader, savePath, desiredBitRate: 192000);
                        }, token);
                        SafeUiAsync(() =>
                        {
                            DownloadProgressBar.Value = 100;
                            DownloadProgressText.Text = "100%";
                        });
                        ShowNotification("Đã tải và mã hóa tệp MP3 192kbps chuẩn thành công!", "info");
                    }
                    else
                    {
                        ShowNotification("Đã tải tệp âm thanh M4A gốc thành công!", "info");
                    }
                }
                catch (OperationCanceledException)
                {
                    if (!wantsMp3 && File.Exists(savePath))
                    {
                        try { File.Delete(savePath); } catch { }
                    }
                    ShowNotification("Đã hủy tải xuống tệp âm thanh.", "warning");
                }
                catch (Exception ex)
                {
                    ShowNotification($"Lỗi tải xuống: {FormatFriendlyError(ex)}", "error");
                }
                finally
                {
                    if (tempM4aPath != null)
                    {
                        try { if (File.Exists(tempM4aPath)) File.Delete(tempM4aPath); } catch { }
                    }
                    DownloadProgressGrid.Visibility = Visibility.Collapsed;
                    UpdateTrackActionStates();
                }
            }
        }

        private void CancelDownloadBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                _downloadCts?.Cancel();
            }
            catch { }
        }

        private void LoadYoutubeButton_Click(object sender, RoutedEventArgs e)
        {
            if (SearchHistoryPopup != null) SearchHistoryPopup.IsOpen = false;
            string query = YoutubeUrlTextBox.Text?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(query))
            {
                YoutubeUrlTextBox.Focus();
                ShowNotification("Hãy nhập tên bài hát, nghệ sĩ hoặc dán đường dẫn âm thanh.", "warning");
                return;
            }

            if (TryGetHttpUri(query, out var parsedUri) && parsedUri != null && IsYouTubeUrl(parsedUri))
            {
                // Dán link YouTube Playlist thuần (youtube.com/playlist?list=...) -> nhập cả danh sách!
                var plId = PlaylistId.TryParse(query);
                if (plId.HasValue && !VideoId.TryParse(query).HasValue)
                {
                    _ = ImportYouTubePlaylistToTableAsync(plId.Value);
                    return;
                }
            }

            if (TryGetLocalPath(query, out _) || TryGetHttpUri(query, out _))
            {
                RecordSkipIfEarly();
                PushCurrentToPreviousStack();
                _ = PlayTrackAsync(query);
                return;
            }

            if (_isAiSearchMode)
            {
                _ = SearchByAiMoodToTableAsync(query);
                return;
            }

            _ = SearchTracksToTableAsync(query);
        }

        private static string FormatFriendlyError(Exception ex)
        {
            string msg = ex.Message ?? "";
            if (ex is System.Net.Http.HttpRequestException || msg.Contains("No such host", StringComparison.OrdinalIgnoreCase) || msg.Contains("NameResolutionFailure", StringComparison.OrdinalIgnoreCase))
                return "Không có kết nối Internet hoặc máy chủ tạm thời không phản hồi.";
            if (msg.Contains("403", StringComparison.OrdinalIgnoreCase) || msg.Contains("Forbidden", StringComparison.OrdinalIgnoreCase))
                return "Luồng phát tạm thời bị từ chối (403). Hãy bấm phát lại để làm mới liên kết.";
            if (msg.Contains("VideoUnavailable", StringComparison.OrdinalIgnoreCase) || msg.Contains("unavailable", StringComparison.OrdinalIgnoreCase))
                return "Video/Bài hát này đã bị ẩn, giới hạn vùng hoặc không còn khả dụng.";
            if (msg.Contains("429", StringComparison.OrdinalIgnoreCase) || msg.Contains("Too Many Requests", StringComparison.OrdinalIgnoreCase))
                return "Bạn đang thao tác quá nhanh, vui lòng đợi vài giây rồi thử lại.";
            return msg;
        }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (WindowState == WindowState.Minimized && !_isOpeningMiniPlayer)
                Dispatcher.InvokeAsync(OpenFloatingMiniPlayer);
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            try { Microsoft.Win32.SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged; } catch { }
            SaveWindowGeometry();
            SaveCurrentTrackSessionSnapshot();
            PersistQueueForUser();
            _visualizerTimer.Stop();
            _seekTimer.Stop();
            _playCts?.Cancel();
            _searchCts?.Cancel();
            _lyricsCts?.Cancel();
            _toastCts?.Cancel();
            _confirmCts?.Cancel();
            _downloadCts?.Cancel();
            _pauseFadeCts?.Cancel();
            _localScanCts?.Cancel();
            StopAudio();
            _mediaKeyService?.Dispose();
            _audioService?.Dispose();
            _notifyIcon.Dispose();
            _customTrayIcon?.Dispose();
            Application.Current.Shutdown();
        }
    }
}
