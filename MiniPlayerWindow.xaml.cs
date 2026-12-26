using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace soundapp
{
    public partial class MiniPlayerWindow : Window
    {
        private readonly MainWindow _parentWindow;
        private string _loadedThumbUrl = "";
        private bool _isDraggingMiniSeek = false;
        private bool _isUpdatingFromParent = false;
        private bool _returnToMainOnClose = true;
        private readonly DispatcherTimer _volumeOsdTimer = new() { Interval = TimeSpan.FromMilliseconds(1100) };

        public MiniPlayerWindow(MainWindow parent, string title, string thumbnailUrl)
        {
            InitializeComponent();
            _parentWindow = parent;

            PositionBottomRight();
            _volumeOsdTimer.Tick += (_, _) =>
            {
                _volumeOsdTimer.Stop();
                if (MiniVolumeOsd != null) MiniVolumeOsd.Visibility = Visibility.Collapsed;
            };

            _parentWindow.PlaybackStateChanged += OnParentStateChanged;
            _parentWindow.PlaybackPositionChanged += OnParentPositionChanged;
            _parentWindow.ActiveLyricLineChanged += OnActiveLyricLineChanged;
            _parentWindow.AudioPulseChanged += OnAudioPulseChanged;

            SyncFromParent();
            OnActiveLyricLineChanged(_parentWindow.CurrentActiveLyricText);
            Loaded += (_, _) =>
            {
                PositionBottomRight();
                StartMarquee();
            };
        }

        private void OnActiveLyricLineChanged(string lyricText)
        {
            Dispatcher.InvokeAsync(() =>
            {
                if (MiniLyricTicker == null || MiniLyricText == null) return;
                if (string.IsNullOrWhiteSpace(lyricText))
                {
                    MiniLyricTicker.Visibility = Visibility.Collapsed;
                    MiniLyricText.Text = "";
                }
                else
                {
                    MiniLyricText.Text = lyricText;
                    MiniLyricTicker.Visibility = Visibility.Visible;
                }
            });
        }

        private void OnAudioPulseChanged(float[] bars5)
        {
            if (bars5 == null || bars5.Length < 5) return;
            Dispatcher.InvokeAsync(() =>
            {
                if (PulseBar0 == null) return;
                PulseBar0.Height = Math.Clamp(3.0 + bars5[0] * 9.0, 3.0, 12.0);
                PulseBar1.Height = Math.Clamp(3.0 + bars5[1] * 9.0, 3.0, 12.0);
                PulseBar2.Height = Math.Clamp(3.0 + bars5[2] * 9.0, 3.0, 12.0);
                PulseBar3.Height = Math.Clamp(3.0 + bars5[3] * 9.0, 3.0, 12.0);
                PulseBar4.Height = Math.Clamp(3.0 + bars5[4] * 9.0, 3.0, 12.0);
            });
        }

        private void PositionBottomRight()
        {
            var workArea = SystemParameters.WorkArea;
            Left = Math.Max(workArea.Left + 12, workArea.Right - Width - 16);
            Top = Math.Max(workArea.Top + 12, workArea.Bottom - Height - 16);
        }

        private void OnParentStateChanged()
        {
            Dispatcher.InvokeAsync(() =>
            {
                SyncFromParent();
                StartMarquee();
            });
        }

        private void OnParentPositionChanged(TimeSpan current, TimeSpan total)
        {
            if (_isDraggingMiniSeek) return;

            Dispatcher.InvokeAsync(() =>
            {
                if (_isDraggingMiniSeek) return;
                _isUpdatingFromParent = true;
                if (total.TotalSeconds > 0)
                {
                    MiniSeekSlider.Maximum = total.TotalSeconds;
                    MiniSeekSlider.Value = Math.Min(current.TotalSeconds, total.TotalSeconds);
                    MiniSeekSlider.IsEnabled = true;
                    MiniTimeText.Text = $"{MainWindow.FormatTime(current)} / {MainWindow.FormatTime(total)}";
                }
                else
                {
                    MiniSeekSlider.Value = 0;
                    MiniSeekSlider.IsEnabled = false;
                    MiniTimeText.Text = "0:00 / 0:00";
                }
                _isUpdatingFromParent = false;
            });
        }

        private void SyncFromParent()
        {
            TitleText.Text = _parentWindow.CurrentTrackTitle;
            ArtistText.Text = _parentWindow.CurrentArtist;
            MiniPlayPauseBtn.Tag = _parentWindow.IsPlaying ? "playing" : "paused";

            MiniFavoriteBtn.IsEnabled = _parentWindow.HasCurrentTrack;
            MiniFavoriteBtn.Tag = _parentWindow.IsCurrentTrackFavorited ? "liked" : "unliked";

            TimeSpan pos = _parentWindow.CurrentPosition;
            TimeSpan total = _parentWindow.TotalDuration;
            _isUpdatingFromParent = true;
            if (total.TotalSeconds > 0)
            {
                MiniSeekSlider.Maximum = total.TotalSeconds;
                MiniSeekSlider.Value = Math.Min(pos.TotalSeconds, total.TotalSeconds);
                MiniSeekSlider.IsEnabled = true;
                MiniTimeText.Text = $"{MainWindow.FormatTime(pos)} / {MainWindow.FormatTime(total)}";
            }
            else
            {
                MiniSeekSlider.Value = 0;
                MiniSeekSlider.IsEnabled = false;
                MiniTimeText.Text = "0:00 / 0:00";
            }
            _isUpdatingFromParent = false;

            if (!_parentWindow.IsPlaying && PulseBar0 != null)
            {
                PulseBar0.Height = PulseBar1.Height = PulseBar2.Height = PulseBar3.Height = PulseBar4.Height = 3.0;
            }

            string thumb = ArtworkLoader.NormalizeUrl(_parentWindow.CurrentThumbnailUrl) ?? "";
            if (!string.Equals(_loadedThumbUrl, thumb, StringComparison.Ordinal))
            {
                _loadedThumbUrl = thumb;
                ThumbnailImageBrush.ImageSource = null;

                if (!string.IsNullOrWhiteSpace(thumb))
                    _ = LoadMiniArtworkAsync(thumb);
            }
        }

        private async System.Threading.Tasks.Task LoadMiniArtworkAsync(string url)
        {
            var bmp = await ArtworkLoader.LoadAsync(url, decodePixelWidth: 420);
            if (bmp == null) return;

            await Dispatcher.InvokeAsync(() =>
            {
                if (string.Equals(_loadedThumbUrl, url, StringComparison.Ordinal))
                {
                    ThumbnailImageBrush.ImageSource = bmp;
                    var palette = AmbientColorExtractor.Extract(bmp);
                    MiniAmbientShadow.Color = palette.PrimaryAccent;
                    CardRoot.BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, palette.PrimaryAccent.R, palette.PrimaryAccent.G, palette.PrimaryAccent.B));
                }
            });
        }

        private void StartMarquee()
        {
            MarqueeTransform.BeginAnimation(TranslateTransform.XProperty, null);

            TitleText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double textWidth = TitleText.DesiredSize.Width;
            double containerWidth = MarqueeHost.ActualWidth > 20 ? MarqueeHost.ActualWidth : 210;

            if (textWidth <= containerWidth)
            {
                MarqueeTransform.X = 0;
                return;
            }

            double overflow = textWidth - containerWidth + 16;
            double scrollSecs = Math.Max(3.0, overflow / 36.0);

            var animation = new DoubleAnimationUsingKeyFrames
            {
                RepeatBehavior = RepeatBehavior.Forever
            };
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.5))));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.5 + scrollSecs))));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.8 + scrollSecs))));
            animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.0 + scrollSecs))));

            MarqueeTransform.BeginAnimation(TranslateTransform.XProperty, animation);
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                e.Handled = true;
                _returnToMainOnClose = true;
                Close();
            }
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject dep)
            {
                var current = dep;
                while (current != null)
                {
                    if (current is Button || current is Slider || current is Thumb)
                        return;
                    current = (current is Visual || current is System.Windows.Media.Media3D.Visual3D)
                        ? VisualTreeHelper.GetParent(current)
                        : LogicalTreeHelper.GetParent(current);
                }
            }

            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        }

        private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            _parentWindow.AdjustAppVolume(e.Delta > 0 ? 0.05 : -0.05);
            if (MiniVolumeOsd != null && MiniVolumeOsdText != null)
            {
                int pct = _parentWindow.CurrentAppVolumePercent;
                MiniVolumeOsdText.Text = pct == 0 ? "Tắt tiếng (0%)" : $"Âm lượng {pct}%";
                MiniVolumeOsd.Visibility = Visibility.Visible;
                _volumeOsdTimer.Stop();
                _volumeOsdTimer.Start();
            }
            e.Handled = true;
        }

        private void MiniPlayPause_Click(object sender, RoutedEventArgs e) => _parentWindow.TogglePlayPause();
        private void MiniPrev_Click(object sender, RoutedEventArgs e) => _parentWindow.PlayPreviousTrack();
        private void MiniNext_Click(object sender, RoutedEventArgs e) => _parentWindow.PlayNextTrack();

        private void MiniFavorite_Click(object sender, RoutedEventArgs e)
        {
            _parentWindow.ToggleCurrentFavorite();
            MiniFavoriteBtn.Tag = _parentWindow.IsCurrentTrackFavorited ? "liked" : "unliked";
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

        private void MiniSeekSlider_DragStarted(object sender, DragStartedEventArgs e) => _isDraggingMiniSeek = true;

        private void MiniSeekSlider_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            if (!_isUpdatingFromParent)
                _parentWindow.CommitSeek(MiniSeekSlider.Value);
            _isDraggingMiniSeek = false;
        }

        private void MiniSeekSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (IsClickOnThumb(e.OriginalSource))
                return;

            Dispatcher.InvokeAsync(() =>
            {
                if (!_isDraggingMiniSeek && !_isUpdatingFromParent)
                    _parentWindow.CommitSeek(MiniSeekSlider.Value);
            }, DispatcherPriority.Input);
        }

        private void MiniSeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingFromParent || !_isDraggingMiniSeek) return;
            if (MiniTimeText != null)
            {
                var preview = TimeSpan.FromSeconds(Math.Max(0, e.NewValue));
                MiniTimeText.Text = $"{MainWindow.FormatTime(preview)} / {MainWindow.FormatTime(_parentWindow.TotalDuration)}";
            }
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                _returnToMainOnClose = true;
                Close();
            }
            else if (e.Key == Key.Space)
            {
                e.Handled = true;
                _parentWindow.TogglePlayPause();
            }
            else if (e.Key == Key.Right && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                _parentWindow.PlayNextTrack();
            }
            else if (e.Key == Key.Left && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                _parentWindow.PlayPreviousTrack();
            }
        }

        private void Window_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Window_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
                _parentWindow.LoadDroppedAudioFiles(files);
        }

        private void RestoreButton_Click(object sender, RoutedEventArgs e)
        {
            _returnToMainOnClose = true;
            Close();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            // Ẩn khung nổi xuống khay hệ thống (nhạc vẫn phát dưới nền)
            _returnToMainOnClose = false;
            Close();
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            _volumeOsdTimer.Stop();
            _parentWindow.PlaybackStateChanged -= OnParentStateChanged;
            _parentWindow.PlaybackPositionChanged -= OnParentPositionChanged;
            _parentWindow.ActiveLyricLineChanged -= OnActiveLyricLineChanged;
            _parentWindow.AudioPulseChanged -= OnAudioPulseChanged;

            if (_returnToMainOnClose)
            {
                if (_parentWindow.IsLoaded && !_parentWindow.IsVisible)
                {
                    _parentWindow.Show();
                    if (_parentWindow.WindowState == WindowState.Minimized)
                        _parentWindow.WindowState = WindowState.Normal;
                    _parentWindow.Activate();
                }
            }
            else
            {
                _parentWindow.NotifyTrayMinimized();
            }
        }
    }
}
